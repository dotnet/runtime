// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if UNSAFE_MIGRATION
using System.Threading.Tasks;
using Xunit;

namespace ILLink.RoslynAnalyzer.Tests
{
    public partial class UnsafeContextCodeFixTests
    {
        [Fact]
        public Task NestedOperandInExpressionBody_ConvertsToBlock()
        {
            return VerifyAsync("""
                class C
                {
                    static unsafe int Read(int* p) => 0;

                    [System.Obsolete]
                    int M(int* p, int? cached, bool fast) => cached ?? (fast ? 0 : {|CS9362:Read(p)|} + 1);
                }
                """, """
                class C
                {
                    static unsafe int Read(int* p) => 0;

                    [System.Obsolete]
                    int M(int* p, int? cached, bool fast)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            return cached ?? (fast ? 0 : Read(p) + 1);
                        }
                    }
                }
                """);
        }

        [Fact]
        public Task PropertyExpressionBody_UnsafeGetter_ConvertsToGetAccessor()
        {
            // The getter of a wrapped property access is still checked outside `unsafe(...)`, so no wrapper is valid.
            return VerifyAsync("""
                class Base
                {
                    public virtual bool IsCollectible => false;
                }

                class Other
                {
                    public unsafe bool IsCollectible => true;
                }

                class C : Base
                {
                    Other ReflectedType => new Other();

                    public override bool IsCollectible => {|CS9362:ReflectedType.IsCollectible|};
                }
                """, """
                class Base
                {
                    public virtual bool IsCollectible => false;
                }

                class Other
                {
                    public unsafe bool IsCollectible => true;
                }

                class C : Base
                {
                    Other ReflectedType => new Other();

                    public override bool IsCollectible
                    {
                        get
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                return ReflectedType.IsCollectible;
                            }
                        }
                    }
                }
                """);
        }

        [Fact]
        public Task DeeplyParenthesizedPropertyExpressionBody_ConvertsToGetAccessor()
        {
            return VerifyAsync("""
                class Base
                {
                    public virtual bool IsCollectible => false;
                }

                class Other
                {
                    public unsafe bool IsCollectible => true;
                }

                class C : Base
                {
                    Other ReflectedType => new Other();

                    public override bool IsCollectible => (((((((((((((({|CS9362:ReflectedType.IsCollectible|}))))))))))))));
                }
                """, """
                class Base
                {
                    public virtual bool IsCollectible => false;
                }

                class Other
                {
                    public unsafe bool IsCollectible => true;
                }

                class C : Base
                {
                    Other ReflectedType => new Other();

                    public override bool IsCollectible
                    {
                        get
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                return ((((((((((((((ReflectedType.IsCollectible))))))))))))));
                            }
                        }
                    }
                }
                """);
        }

        [Fact]
        public Task SwitchCaseGuards_WrapsWholeSwitch()
        {
            return VerifyAsync("""
                class C
                {
                    static unsafe bool Check(object o) => true;

                    static void Use() { }

                    int M(object o)
                    {
                        switch (o)
                        {
                            case string s when {|CS9362:Check(s)|}:
                                Use();
                                return 1;
                            case { } when {|CS9362:Check(o)|}:
                                Use();
                                return 2;
                            default:
                                Use();
                                return 0;
                        }
                    }
                }
                """, """
                class C
                {
                    static unsafe bool Check(object o) => true;

                    static void Use() { }

                    int M(object o)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            switch (o)
                            {
                                case string s when Check(s):
                                    Use();
                                    return 1;
                                case { } when Check(o):
                                    Use();
                                    return 2;
                                default:
                                    Use();
                                    return 0;
                            }
                        }
                    }
                }
                """);
        }

        [Fact]
        public Task SingleLineBody_IsExpanded()
        {
            return VerifyAsync("""
                class C
                {
                    static unsafe void Write(int id, string message) { }

                    public void Log(string message) { {|CS9362:Write(1, message)|}; }
                }
                """, """
                class C
                {
                    static unsafe void Write(int id, string message) { }

                    public void Log(string message)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            Write(1, message);
                        }
                    }
                }
                """);
        }

        [Fact]
        public Task FixedInSingleLineAccessor_ExpandsProperty()
        {
            // StackFrameIterator.RegisterSet: the initializer of a fixed statement takes no unsafe(...) wrapper.
            return VerifyAsync("""
                using System.Runtime.InteropServices;

                [StructLayout(LayoutKind.Explicit)]
                struct S
                {
                    [FieldOffset(0)]
                    private unsafe long _value;

                    internal unsafe void* Address { get { fixed (void* p = &{|CS9362:_value|}) { return p; } } }
                }
                """, """
                using System.Runtime.InteropServices;

                [StructLayout(LayoutKind.Explicit)]
                struct S
                {
                    [FieldOffset(0)]
                    private unsafe long _value;

                    internal unsafe void* Address
                    {
                        get
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                fixed (void* p = &_value) { return p; }
                            }
                        }
                    }
                }
                """);
        }

        [Fact]
        public Task ConditionalExpressionBodies_KeepDirectives()
        {
            // StartupCodeHelpers.ReadFixup: a block body would drop the `#if` arm before the active `=>`.
            return VerifyAsync("""
                class C
                {
                    static void* Read(void* address)
                #if NEVER_DEFINED
                        => *(void**)address;
                #else
                        => (byte*)address + {|CS9360:*|}(int*)address;
                #endif
                }
                """, """
                class C
                {
                    static void* Read(void* address)
                #if NEVER_DEFINED
                        => *(void**)address;
                #else
                        => (byte*)address + /* SAFETY: To be audited */ unsafe(*(int*)address);
                #endif
                }
                """);
        }

        [Fact]
        public Task LambdaBindingCascade_IsFixed()
        {
            // AsyncHelpers.HandleAsyncEntryPoint: the error in the body rules out ContinueWith(Action<Task<int>>), so `t`
            // binds as Task and `Result` is missing until the call gets its context.
            return VerifyAsync("""
                using System.Threading.Tasks;

                class C
                {
                    static unsafe void Resolve(int exitCode) { }

                    static void M(Task<int> task)
                    {
                        task.ContinueWith(t =>
                        {
                            {|CS9362:Resolve(t.{|CS1061:Result|})|};
                        });
                    }
                }
                """, """
                using System.Threading.Tasks;

                class C
                {
                    static unsafe void Resolve(int exitCode) { }

                    static void M(Task<int> task)
                    {
                        task.ContinueWith(t =>
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                Resolve(t.Result);
                            }
                        });
                    }
                }
                """);
        }

        [Fact]
        public Task FixedInSingleLineAccessor_KeepsCommentAfterName()
        {
            return VerifyAsync("""
                using System.Runtime.InteropServices;

                [StructLayout(LayoutKind.Explicit)]
                struct S
                {
                    [FieldOffset(0)]
                    private unsafe long _value;

                    internal unsafe void* Address /* raw */ { get { fixed (void* p = &{|CS9362:_value|}) { return p; } } }
                }
                """, """
                using System.Runtime.InteropServices;

                [StructLayout(LayoutKind.Explicit)]
                struct S
                {
                    [FieldOffset(0)]
                    private unsafe long _value;

                    internal unsafe void* Address /* raw */
                    {
                        get
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                fixed (void* p = &_value) { return p; }
                            }
                        }
                    }
                }
                """);
        }

        [Fact]
        public Task LambdaBindingCascade_WithSameErrorOutsideLambda_IsFixed()
        {
            // The same error outside the lambda stays; only the one inside it cascades from the unsafe-context error.
            return VerifyAsync("""
                using System.Threading.Tasks;

                class C
                {
                    static unsafe void Resolve(int exitCode) { }

                    static void M(Task<int> task, Task other)
                    {
                        _ = other.{|CS1061:Result|};
                        task.ContinueWith(t =>
                        {
                            {|CS9362:Resolve(t.{|CS1061:Result|})|};
                        });
                    }
                }
                """, """
                using System.Threading.Tasks;

                class C
                {
                    static unsafe void Resolve(int exitCode) { }

                    static void M(Task<int> task, Task other)
                    {
                        _ = other.{|CS1061:Result|};
                        task.ContinueWith(t =>
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                Resolve(t.Result);
                            }
                        });
                    }
                }
                """);
        }
        [Fact]
        public Task StatementFollowedByEmptyStatement_IsWrapped()
        {
            // System.Runtime.InteropServices.JavaScript (JSMarshalerArgument.DateTime.cs): a stray ';' after the statement.
            return VerifyAsync("""
                class C
                {
                    static unsafe void Stop() { }

                    void M()
                    {
                        {|CS9362:Stop()|}; ;
                    }
                }
                """, """
                class C
                {
                    static unsafe void Stop() { }

                    void M()
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            Stop(); ;
                        }
                    }
                }
                """);
        }
        [Fact]
        public Task SingleLineLambdaBody_IsExpanded()
        {
            // ConsolePal.Unix and DispatchProxy tests: an expression statement takes no unsafe(...) wrapper.
            return VerifyAsync("""
                using System;

                class C
                {
                    static unsafe void Stop() { }

                    static void Run(Action action) { }

                    void M()
                    {
                        AppDomain.CurrentDomain.UnhandledException += (_, _) => { {|CS9362:Stop()|}; };
                        Run(() => { {|CS9362:Stop()|}; });
                    }
                }
                """, """
                using System;

                class C
                {
                    static unsafe void Stop() { }

                    static void Run(Action action) { }

                    void M()
                    {
                        AppDomain.CurrentDomain.UnhandledException += (_, _) =>
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                Stop();
                            }
                        };
                        Run(() =>
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                Stop();
                            }
                        });
                    }
                }
                """);
        }

        [Fact]
        public Task SingleLineIfBodyWithMoreStatements_IsExpanded()
        {
            // ReverseEndiannessUnitTests: a block around the call alone can't be laid out on that line.
            return VerifyAsync("""
                class C
                {
                    static unsafe void Stop() { }

                    static void M(int x)
                    {
                        if (x == 0) { {|CS9362:Stop()|}; return; }
                        M(x - 1);
                    }
                }
                """, """
                class C
                {
                    static unsafe void Stop() { }

                    static void M(int x)
                    {
                        if (x == 0)
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                Stop();
                                return;
                            }
                        }
                        M(x - 1);
                    }
                }
                """);
        }
        [Fact]
        public Task HeaderOnlyIf_MergesWithAdjacentStatement()
        {
            // RuntimeHelpers.GetObjectValue: the `if` alone would get a block covering its body anyway.
            return VerifyAsync("""
                class C
                {
                    static unsafe nint Get(object o) => 0;

                    static unsafe bool IsValueType(nint mt) => false;

                    object M(object obj)
                    {
                        if (obj == null)
                            return null;

                        nint mt = {|CS9362:Get(obj)|};
                        if ({|CS9362:IsValueType(mt)|})
                            return obj;

                        return obj.ToString();
                    }
                }
                """, """
                class C
                {
                    static unsafe nint Get(object o) => 0;

                    static unsafe bool IsValueType(nint mt) => false;

                    object M(object obj)
                    {
                        if (obj == null)
                            return null;

                        // SAFETY: To be audited
                        unsafe
                        {
                            nint mt = Get(obj);
                            if (IsValueType(mt))
                                return obj;
                        }

                        return obj.ToString();
                    }
                }
                """);
        }
    }
}
#endif
