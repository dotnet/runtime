// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;

namespace System
{
    public static partial class Environment
    {
        public static int CurrentManagedThreadId
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Threading.ManagedThreadId.Current;
        }

        // Terminates this process with the given exit code.
        // SAFETY: Terminates the process.
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Environment_Exit")]
        [DoesNotReturn]
        private static safe partial void ExitInternal(int exitCode);

        [DoesNotReturn]
        public static void Exit(int exitCode) => ExitInternal(exitCode);

        // SAFETY: Reads/writes global variable; any value is valid.
        public static extern safe int ExitCode
        {
            [MethodImpl(MethodImplOptions.InternalCall)]
            get;
            [MethodImpl(MethodImplOptions.InternalCall)]
            set;
        }

        [DoesNotReturn]
        [DynamicSecurityMethod] // Methods containing StackCrawlMark local var has to be marked DynamicSecurityMethod
        public static void FailFast(string? message)
        {
            // Note: The CLR's Watson bucketization code looks at the our caller
            // to assign blame for crashes.
            StackCrawlMark mark = StackCrawlMark.LookForMyCaller;
            FailFast(ref mark, message, exception: null, errorMessage: null);
        }

        // This overload of FailFast will allow you to specify the exception object
        // whose bucket details *could* be used when undergoing the failfast process.
        // To be specific:
        //
        // 1) When invoked from within a managed EH clause (fault/finally/catch),
        //    if the exception object is preallocated, the runtime will try to find its buckets
        //    and use them. If the exception object is not preallocated, it will use the bucket
        //    details contained in the object (if any).
        //
        // 2) When invoked from outside the managed EH clauses (fault/finally/catch),
        //    if the exception object is preallocated, the runtime will use the callsite's
        //    IP for bucketing. If the exception object is not preallocated, it will use the bucket
        //    details contained in the object (if any).
        [DoesNotReturn]
        [DynamicSecurityMethod] // Methods containing StackCrawlMark local var has to be marked DynamicSecurityMethod
        public static void FailFast(string? message, Exception? exception)
        {
            // Note: The CLR's Watson bucketization code looks at the our caller
            // to assign blame for crashes.
            StackCrawlMark mark = StackCrawlMark.LookForMyCaller;
            FailFast(ref mark, message, exception, errorMessage: null);
        }

        [DoesNotReturn]
        [DynamicSecurityMethod] // Methods containing StackCrawlMark local var has to be marked DynamicSecurityMethod
        internal static void FailFast(string? message, Exception? exception, string? errorMessage)
        {
            // Note: The CLR's Watson bucketization code looks at the our caller
            // to assign blame for crashes.
            StackCrawlMark mark = StackCrawlMark.LookForMyCaller;
            FailFast(ref mark, message, exception, errorMessage);
        }

        [DoesNotReturn]
        private static void FailFast(ref StackCrawlMark mark, string? message, Exception? exception, string? errorMessage)
        {
            FailFast(new StackCrawlMarkHandle(ref mark), message, ObjectHandleOnStack.Create(ref exception), errorMessage);
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Environment_FailFast", StringMarshalling = StringMarshalling.Utf16)]
        [DoesNotReturn]
        private static partial void FailFast(StackCrawlMarkHandle mark, string? message, ObjectHandleOnStack exception, string? errorMessage);

        private static unsafe string[] InitializeCommandLineArgs(char* exePath, int argc, char** argv) // invoked from VM
        {
            string[] commandLineArgs = new string[argc + 1];
            string[] mainMethodArgs = new string[argc];

            commandLineArgs[0] = new string(exePath);

            for (int i = 0; i < mainMethodArgs.Length; i++)
            {
                commandLineArgs[i + 1] = mainMethodArgs[i] = new string(argv[i]);
            }

            s_commandLineArgs = commandLineArgs;
            return mainMethodArgs;
        }

        [UnmanagedCallersOnly]
        private static unsafe void InitializeCommandLineArgs(char* exePath, int argc, char** argv, string[]* pResult, Exception* pException)
        {
            try
            {
                *pResult = InitializeCommandLineArgs(exePath, argc, argv);
            }
            catch (Exception ex)
            {
                *pException = ex;
            }
        }

        // SAFETY: Reads configuration set during runtime initialization.
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Environment_GetProcessorCount")]
        internal static safe partial int GetProcessorCount();

        [UnmanagedCallersOnly]
        private static unsafe void GetResourceString(char* pKey, string* pResult, Exception* pException)
        {
            try
            {
                *pResult = SR.GetResourceString(new string(pKey));
            }
            catch (Exception ex)
            {
                *pException = ex;
            }
        }

        [UnmanagedCallersOnly]
        [StackTraceHidden]
        [DebuggerHidden]
        internal static unsafe void CallEntryPoint(IntPtr entryPoint, string[]* pArgument, int* pReturnValue, bool captureException, Exception* pException)
        {
            try
            {
#if TARGET_BROWSER && FEATURE_MULTITHREADING
                if (BrowserMainSynchronizationContext.IsCurrentThread && SynchronizationContext.Current is null)
                {
                    SynchronizationContext.SetSynchronizationContext(new BrowserMainSynchronizationContext());
                }
#endif
                if (pArgument is not null)
                {
                    string[]? argument = *pArgument;

                    if (pReturnValue is not null)
                    {
                        *pReturnValue = ((delegate*<string[]?, int>)entryPoint)(argument);
                    }
                    else
                    {
                        ((delegate*<string[]?, void>)entryPoint)(argument);
                    }
                }
                else
                {
                    if (pReturnValue is not null)
                    {
                        *pReturnValue = ((delegate*<int>)entryPoint)();
                    }
                    else
                    {
                        ((delegate*<void>)entryPoint)();
                    }
                }
            }
            catch (Exception ex) when (captureException)
            {
                *pException = ex;
            }
        }

#if TARGET_BROWSER && FEATURE_MULTITHREADING
        internal sealed partial class BrowserMainSynchronizationContext : SynchronizationContext
        {
            [ThreadStatic]
            private static bool t_postingYield;

            internal static void PostYield(SynchronizationContext context, SendOrPostCallback d, object? state)
            {
                // Preserve the yield when an application context forwards Post to this context.
                bool postingYield = t_postingYield;
                t_postingYield = true;
                try
                {
                    context.Post(d, state);
                }
                finally
                {
                    t_postingYield = postingYield;
                }
            }

            public override unsafe void Post(SendOrPostCallback d, object? state)
            {
                GCHandle handle = GCHandle.Alloc((d, state));
                if (SystemJS_PostMainThread(&Invoke, GCHandle.ToIntPtr(handle), t_postingYield ? 1 : 0) == 0)
                {
                    handle.Free();
                    throw new ThreadStateException(SR.ThreadState_Dead_State);
                }
            }

            public override void Send(SendOrPostCallback d, object? state)
            {
                if (!IsCurrentThread)
                {
                    throw new PlatformNotSupportedException();
                }
                d(state);
            }

            [UnmanagedCallersOnly]
            private static void Invoke(nint arg)
            {
                GCHandle handle = GCHandle.FromIntPtr(arg);
                var (callback, state) = ((SendOrPostCallback, object?))handle.Target!;
                handle.Free();
                callback(state);
            }

            internal static bool IsCurrentThread => SystemJS_IsMainThread() != 0;

            [LibraryImport(RuntimeHelpers.QCall)]
            private static partial int SystemJS_IsMainThread();

            [LibraryImport(RuntimeHelpers.QCall)]
            private static unsafe partial int SystemJS_PostMainThread(delegate* unmanaged<nint, void> callback, nint arg, int afterYield);
        }
#endif

        [UnmanagedCallersOnly]
        [StackTraceHidden]
        internal static unsafe int ExecuteInDefaultAppDomain(IntPtr entryPoint, char* pArgument, Exception* pException)
        {
            try
            {
                return ((delegate*<string?, int>)entryPoint)(pArgument is not null ? new string(pArgument) : null);
            }
            catch (Exception ex)
            {
                *pException = ex;
                return default;
            }
        }
    }
}
