// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;

namespace System.Runtime.CompilerServices
{
    public static partial class AsyncHelpers
    {
        private sealed class ValueTaskSourceContinuation : Continuation
        {
            internal object? Source;
            internal short Token;
            internal unsafe delegate*<object, Action<object?>, object?, short, ValueTaskSourceOnCompletedFlags, void> OnCompletedValueTaskSource;
            private unsafe delegate*<object, short, ref byte, void> _getResult;

            public ValueTaskSourceContinuation()
            {
                // SAFETY: To be audited
                unsafe
                {
                    ResumeInfo = (ResumeInfo*)Unsafe.AsPointer(in ValueTaskSourceContinuationResume.ResumeInfo);
                }
            }

            [StackTraceHidden]
            public void GetResult(ref byte returnValue)
            {
                Debug.Assert(Source != null);

                // Avoid retaining source. The call below may throw.
                object source = Source;
                Source = null;

                // SAFETY: To be audited
                unsafe
                {
                    _getResult(source, Token, ref returnValue);
                }
            }

            public void Initialize(IValueTaskSource source, short token)
            {
                Source = source;
                Token = token;
                // SAFETY: To be audited
                unsafe
                {
                    OnCompletedValueTaskSource = &OnCompleted;
                    _getResult = &GetResult;
                }
            }

            public void Initialize<T>(IValueTaskSource<T> source, short token)
            {
                Source = source;
                Token = token;
                // SAFETY: To be audited
                unsafe
                {
                    OnCompletedValueTaskSource = &OnCompleted<T>;
                    _getResult = &GetResult<T>;
                }
            }

            private static void OnCompleted(object source, Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
            {
                Debug.Assert(source is IValueTaskSource);
                IValueTaskSource typedSource = Unsafe.As<object, IValueTaskSource>(ref source);
                typedSource.OnCompleted(continuation, state, token, flags);
            }

            [StackTraceHidden]
            private static void GetResult(object source, short token, ref byte result)
            {
                Debug.Assert(source is IValueTaskSource);
                IValueTaskSource typedSource = Unsafe.As<object, IValueTaskSource>(ref source);
                typedSource.GetResult(token);
            }

            private static void OnCompleted<T>(object source, Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
            {
                Debug.Assert(source is IValueTaskSource<T>);
                IValueTaskSource<T> typedSource = Unsafe.As<object, IValueTaskSource<T>>(ref source);
                typedSource.OnCompleted(continuation, state, token, flags);
            }

            [StackTraceHidden]
            private static void GetResult<T>(object source, short token, ref byte result)
            {
                Debug.Assert(source is IValueTaskSource<T>);
                IValueTaskSource<T> typedSource = Unsafe.As<object, IValueTaskSource<T>>(ref source);
                Unsafe.As<byte, T>(ref result) = typedSource.GetResult(token);
            }

            private static class ValueTaskSourceContinuationResume
            {
                [FixedAddressValueType]
                public static readonly ResumeInfo ResumeInfo = /* SAFETY: To be audited */ unsafe(new ResumeInfo
                {
                    DiagnosticIP = null,
                    Resume = &ResumeValueTaskSourceContinuation,
                });

                [StackTraceHidden]
                private static Continuation? ResumeValueTaskSourceContinuation(Continuation cont, ref byte result)
                {
                    var vtsCont = (ValueTaskSourceContinuation)cont;
                    vtsCont.Next = null;

                    Debug.Assert((vtsCont.Flags & ContinuationFlags.AllContinuationFlags) == 0);

                    t_runtimeAsyncAwaitState.CachedValueTaskSourceContinuation = vtsCont;

                    vtsCont.GetResult(ref result);
                    return null;
                }
            }
        }
    }
}
