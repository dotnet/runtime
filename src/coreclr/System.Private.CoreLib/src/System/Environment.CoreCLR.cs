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
            // SAFETY: To be audited
            unsafe
            {
                FailFast(new StackCrawlMarkHandle(ref mark), message, ObjectHandleOnStack.Create(ref exception), errorMessage);
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Environment_FailFast", StringMarshalling = StringMarshalling.Utf16)]
        [DoesNotReturn]
        private static unsafe partial void FailFast(StackCrawlMarkHandle mark, string? message, ObjectHandleOnStack exception, string? errorMessage);

        private static unsafe string[] InitializeCommandLineArgs(char* exePath, int argc, char** argv) // invoked from VM
        {
            string[] commandLineArgs = new string[argc + 1];
            string[] mainMethodArgs = new string[argc];

            // SAFETY: To be audited
            unsafe
            {
                commandLineArgs[0] = new string(exePath);
            }

            for (int i = 0; i < mainMethodArgs.Length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    commandLineArgs[i + 1] = mainMethodArgs[i] = new string(argv[i]);
                }
            }

            s_commandLineArgs = commandLineArgs;
            return mainMethodArgs;
        }

        [UnmanagedCallersOnly]
        private static unsafe void InitializeCommandLineArgs(char* exePath, int argc, char** argv, string[]* pResult, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pResult = InitializeCommandLineArgs(exePath, argc, argv);
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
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
                // SAFETY: To be audited
                unsafe
                {
                    *pResult = SR.GetResourceString(new string(pKey));
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
            }
        }

        [UnmanagedCallersOnly]
        [StackTraceHidden]
        [DebuggerHidden]
        internal static unsafe void CallEntryPoint(IntPtr entryPoint, string[]* pArgument, int* pReturnValue, bool captureException, Exception* pException)
        {
            try
            {
                if (pArgument is not null)
                {
                    string[]? argument;
                    // SAFETY: To be audited
                    unsafe
                    {
                        argument = *pArgument;
                    }

                    if (pReturnValue is not null)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            *pReturnValue = ((delegate*<string[]?, int>)entryPoint)(argument);
                        }
                    }
                    else
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            ((delegate*<string[]?, void>)entryPoint)(argument);
                        }
                    }
                }
                else
                {
                    if (pReturnValue is not null)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            *pReturnValue = ((delegate*<int>)entryPoint)();
                        }
                    }
                    else
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            ((delegate*<void>)entryPoint)();
                        }
                    }
                }
            }
            catch (Exception ex) when (captureException)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
            }
        }

        [UnmanagedCallersOnly]
        [StackTraceHidden]
        internal static unsafe int ExecuteInDefaultAppDomain(IntPtr entryPoint, char* pArgument, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ((delegate*<string?, int>)entryPoint)(pArgument is not null ? new string(pArgument) : null);
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
                return default;
            }
        }
    }
}
