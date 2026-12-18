// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

using Internal.Reflection.Augments;
using Internal.Reflection.Core.Execution;

namespace System
{
    internal static class PreallocatedOutOfMemoryException
    {
        public static OutOfMemoryException Instance { get; private set; }

        // Eagerly preallocate instance of out of memory exception to avoid infinite recursion once we run out of memory
        internal static void Initialize()
        {
            Instance = new OutOfMemoryException(message: null);  // Cannot call the nullary constructor as that triggers non-trivial resource manager logic.
        }
    }

    internal static class RuntimeExceptionHelpers
    {
        //------------------------------------------------------------------------------------------------------------
        // @TODO: this function is related to throwing exceptions out of Rtm. If we did not have to throw
        // out of Rtm, then we would note have to have the code below to get a classlib exception object given
        // an exception id, or the special functions to back up the MDIL THROW_* instructions, or the allocation
        // failure helper. If we could move to a world where we never throw out of Rtm, perhaps by moving parts
        // of Rtm that do need to throw out to Bartok- or Binder-generated functions, then we could remove all of this.
        //------------------------------------------------------------------------------------------------------------

        [ThreadStatic]
        private static bool t_allocatingOutOfMemoryException;

        // This is the classlib-provided "get exception" function that will be invoked whenever the runtime
        // needs to throw an exception back to a method in a non-runtime module. The classlib is expected
        // to convert every code in the ExceptionIDs enum to an exception object.
        [RuntimeExport("GetRuntimeException")]
        public static Exception? GetRuntimeException(ExceptionIDs id)
        {
            if (!SafeToPerformRichExceptionSupport)
                return null;

            // This method is called by the runtime's EH dispatch code and is not allowed to leak exceptions
            // back into the dispatcher.
            try
            {
                // @TODO: this function should return pre-allocated exception objects, either frozen in the image
                // or preallocated during DllMain(). In particular, this function will be called when out of memory,
                // and failure to create an exception will result in infinite recursion and therefore a stack overflow.
                switch (id)
                {
                    case ExceptionIDs.OutOfMemory:
                        Exception outOfMemoryException = PreallocatedOutOfMemoryException.Instance;

                        // If possible, try to allocate proper out-of-memory exception with error message and stack trace
                        if (!t_allocatingOutOfMemoryException)
                        {
                            t_allocatingOutOfMemoryException = true;
                            try
                            {
                                outOfMemoryException = new OutOfMemoryException();
                            }
                            catch
                            {
                            }
                            t_allocatingOutOfMemoryException = false;
                        }

                        return outOfMemoryException;

                    case ExceptionIDs.ArrayTypeMismatch:
                        return new ArrayTypeMismatchException();

                    case ExceptionIDs.DivideByZero:
                        return new DivideByZeroException();

                    case ExceptionIDs.IndexOutOfRange:
                        return new IndexOutOfRangeException();

                    case ExceptionIDs.InvalidCast:
                        return new InvalidCastException();

                    case ExceptionIDs.Overflow:
                        return new OverflowException();

                    case ExceptionIDs.NullReference:
                        return new NullReferenceException();

#if !TARGET_WASMARCH
                    case ExceptionIDs.AccessViolation:
                        // SAFETY: To be audited
                        unsafe
                        {
                            FailFast("Access Violation: Attempted to read or write protected memory. This is often an indication that other memory is corrupt. The application will be terminated since this platform does not support throwing an AccessViolationException.");
                        }
                        return null;

                    case ExceptionIDs.IllegalInstruction:
                        // SAFETY: To be audited
                        unsafe
                        {
                            FailFast("Illegal instruction: Attempted to execute an instruction code not defined by the processor.");
                        }
                        return null;

                    case ExceptionIDs.PrivilegedInstruction:
                        // SAFETY: To be audited
                        unsafe
                        {
                            FailFast("Privileged instruction: Attempted to execute an instruction code that cannot be executed in user mode.");
                        }
                        return null;

                    case ExceptionIDs.InPageError:
                        // SAFETY: To be audited
                        unsafe
                        {
                            FailFast("In page error: Attempted to access a memory page that is not present, and the system is unable to load the page. For example, this exception might occur if a network connection is lost while running a program over a network.");
                        }
                        return null;

                    case ExceptionIDs.DataMisaligned:
                        return new DataMisalignedException();
#endif

                    case ExceptionIDs.EntrypointNotFound:
                        return new EntryPointNotFoundException();

                    case ExceptionIDs.AmbiguousImplementation:
                        return new AmbiguousImplementationException();

                    default:
                        // SAFETY: To be audited
                        unsafe
                        {
                            FailFast("The runtime requires an exception for a case that this class library does not understand.");
                        }
                        return null;
                }
            }
            catch
            {
                return null; // returning null will cause the runtime to FailFast via the class library.
            }
        }

        private static string GetStringForFailFastReason(RhFailFastReason reason) => reason switch
            {
                RhFailFastReason.InternalError => "Runtime internal error",
                RhFailFastReason.UnhandledException => "Unhandled exception: a managed exception was not handled before reaching unmanaged code",
                RhFailFastReason.UnhandledExceptionFromPInvoke => "Unhandled exception: an unmanaged exception was thrown out of a managed-to-native transition",
                RhFailFastReason.EnvironmentFailFast => "Environment.FailFast was called",
                RhFailFastReason.AssertionFailure => "Assertion failure",
                _ => "Unknown reason."
            };

        // Used to report exceptions that *logically* go unhandled in the Fx code.  For example, an
        // exception that escapes from a ThreadPool workitem, or from a void-returning async method.
        public static void ReportUnhandledException(Exception exception)
        {
            // SAFETY: To be audited
            unsafe
            {
                FailFast(exception: exception, reason: RhFailFastReason.UnhandledException);
            }
        }

        // This is the classlib-provided fail-fast function that will be invoked whenever the runtime
        // needs to cause the process to exit. It is the classlib's opportunity to customize the
        // termination behavior in whatever way necessary.
        [RuntimeExport("RuntimeFailFast")]
        internal static void RuntimeFailFast(RhFailFastReason reason, Exception? exception, IntPtr pExAddress, IntPtr pExContext)
        {
            if (!SafeToPerformRichExceptionSupport)
                return;

            // This method is called by the runtime's EH dispatch code and is not allowed to leak exceptions
            // back into the dispatcher.
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    FailFast(exception: exception, reason: reason, pExAddress: pExAddress, pExContext: pExContext);
                }
            }
            catch
            {
                // Returning from this callback will cause the runtime to FailFast without involving the class library.
            }
        }

        internal const uint EXCEPTION_NONCONTINUABLE = 0x1;
        internal const uint FAIL_FAST_GENERATE_EXCEPTION_ADDRESS = 0x1;
        internal const uint STATUS_STACK_BUFFER_OVERRUN = 0xC0000409;
        internal const uint FAST_FAIL_EXCEPTION_DOTNET_AOT = 0x48;

        [StructLayout(LayoutKind.Sequential)]
        internal struct EXCEPTION_RECORD
        {
            internal uint ExceptionCode;
            internal uint ExceptionFlags;
            internal IntPtr ExceptionRecord;
            internal IntPtr ExceptionAddress;
            internal uint NumberParameters;
            internal ExceptionInformationArray ExceptionInformation;

            [InlineArray(15)]
            public struct ExceptionInformationArray
            {
                internal nuint _value;
            }
        }

        private static ulong s_crashingThreadId;
        private static IntPtr s_triageBufferAddress;
        private static int s_triageBufferSize;
        private static volatile int s_crashInfoPresent;

        internal static void SerializeCrashInfo(RhFailFastReason reason, string? message, Exception? exception)
        {
            if (!CrashInfo.IsSupported)
            {
                return;
            }

            int previousState = Interlocked.CompareExchange(ref s_crashInfoPresent, -1, 0);
            if (previousState == 0)
            {
                try
                {
                    CrashInfo crashInfo = new();

                    crashInfo.Open(reason, Thread.CurrentOSThreadId, message ?? GetStringForFailFastReason(reason));
                    if (exception != null)
                    {
                        crashInfo.WriteException(exception);
                    }
                    crashInfo.Close();
                    s_triageBufferAddress = crashInfo.TriageBufferAddress;
                    s_triageBufferSize = crashInfo.TriageBufferSize;
                }
                catch
                {
                    // If crash info serialization fails (for example, due to OOM), proceed without it.
                }

                s_crashInfoPresent = 1;
            }
            else
            {
                while (s_crashInfoPresent != 1)
                {
                    // Some other thread is generating the crash info
                    Thread.Sleep(1);
                }
            }
        }

        [DoesNotReturn]
        internal static unsafe void FailFast(string? message = null, Exception? exception = null, string? errorSource = null,
            RhFailFastReason reason = RhFailFastReason.EnvironmentFailFast,
            IntPtr pExAddress = 0, IntPtr pExContext = 0)
        {
            int errorCode = 0;

            ulong currentThreadId = Thread.CurrentOSThreadId;
            ulong previousThreadId = Interlocked.CompareExchange(ref s_crashingThreadId, currentThreadId, 0);
            if (previousThreadId == 0)
            {
                bool minimalFailFast = exception == PreallocatedOutOfMemoryException.Instance;
                if (minimalFailFast)
                {
                    // Minimal OOM fail-fast path: avoid heap allocations as much as possible, but still
                    // report that OOM is the reason for the crash.
                    try
                    {
                        // Try to print the same short message CoreCLR prints.
                        Internal.Console.Error.Write("Out of memory.");
                        Internal.Console.Error.WriteLine();
                    }
                    catch { }
                }
                else
                {
                    Internal.Console.Error.Write(((exception == null) || (reason is RhFailFastReason.EnvironmentFailFast or RhFailFastReason.AssertionFailure)) ?
                        "Process terminated. " : "Unhandled exception. ");

                    if (errorSource != null)
                    {
                        Internal.Console.Error.Write(errorSource);
                        Internal.Console.Error.WriteLine();
                    }

                    if (message != null)
                    {
                        Internal.Console.Error.Write(message);
                        Internal.Console.Error.WriteLine();
                    }

                    if (errorSource == null && message == null && (exception == null || reason is RhFailFastReason.EnvironmentFailFast))
                    {
                        Internal.Console.Error.Write(GetStringForFailFastReason(reason));
                        Internal.Console.Error.WriteLine();
                    }

                    if (reason is RhFailFastReason.EnvironmentFailFast)
                    {
                        Internal.Console.Error.Write(new StackTrace().ToString());
                    }

                    if ((exception != null) && (reason is not RhFailFastReason.AssertionFailure))
                    {
                        try
                        {
                            Internal.Console.Error.Write(exception.ToString());
                            Internal.Console.Error.WriteLine();
                        }
                        catch
                        {
                            // If ToString() fails (for example, due to OOM), fall back to a simpler message.
                            try
                            {
                                // Use an allocation-free MethodTable comparison.
                                // SAFETY: To be audited
                                unsafe
                                {
                                    Internal.Console.Error.Write(exception.GetMethodTable() == Internal.Runtime.MethodTable.Of<OutOfMemoryException>() ? "Out of memory." : exception.GetType().FullName);
                                }
                                Internal.Console.Error.WriteLine();
                            }
                            catch { }
                        }
                    }

#if TARGET_WINDOWS
                    if (EventReporter.ShouldLogInEventLog)
                    {
                        var reporter = new EventReporter(reason);
                        if (exception != null && reason is not RhFailFastReason.AssertionFailure)
                        {
                            reporter.AddDescription($"{exception.GetType()}: {exception.Message}");
                            reporter.AddStackTrace(exception.StackTrace);
                        }
                        else
                        {
                            if (message != null)
                                reporter.AddDescription(message);
                            reporter.BeginStackTrace();
                            reporter.AddStackTrace(new StackTrace().ToString());
                        }

                        reporter.Report();
                    }
#endif
                } // !minimalFailFast

                SerializeCrashInfo(reason, message, minimalFailFast ? null : exception);

                // Try to map the failure into a HRESULT that makes sense
                errorCode = exception != null ? exception.HResult : reason switch
                {
                    RhFailFastReason.EnvironmentFailFast => HResults.COR_E_FAILFAST,
                    RhFailFastReason.InternalError => HResults.COR_E_EXECUTIONENGINE,
                    // Error code for unhandled exceptions is expected to come from the exception object above
                    // RhFailFastReason.UnhandledException or
                    // RhFailFastReason.UnhandledExceptionFromPInvoke
                    _ => HResults.E_FAIL
                };
            }
            else
            {
                if (previousThreadId == currentThreadId)
                {
                    // Fatal error while processing another FailFast (recursive call)
                    errorCode = HResults.COR_E_EXECUTIONENGINE;
                }
                else
                {
                    // The first thread generates the crash info and any other threads are blocked
                    Thread.Sleep(int.MaxValue);
                }
            }

            EXCEPTION_RECORD exceptionRecord;
            // STATUS_STACK_BUFFER_OVERRUN is a "transport" exception code required by Watson to trigger the proper analyzer/provider for bucketing
            exceptionRecord.ExceptionCode = STATUS_STACK_BUFFER_OVERRUN;
            exceptionRecord.ExceptionFlags = EXCEPTION_NONCONTINUABLE;
            exceptionRecord.ExceptionRecord = IntPtr.Zero;
            exceptionRecord.ExceptionAddress = pExAddress;
            exceptionRecord.NumberParameters = 4;
            exceptionRecord.ExceptionInformation[0] = FAST_FAIL_EXCEPTION_DOTNET_AOT;
            exceptionRecord.ExceptionInformation[1] = (uint)errorCode;
            exceptionRecord.ExceptionInformation[2] = (nuint)s_triageBufferAddress;
            exceptionRecord.ExceptionInformation[3] = (uint)s_triageBufferSize;

#if TARGET_WINDOWS
            // SAFETY: To be audited
            unsafe
            {
                Interop.Kernel32.RaiseFailFastException(new IntPtr(&exceptionRecord), pExContext, pExAddress == IntPtr.Zero ? FAIL_FAST_GENERATE_EXCEPTION_ADDRESS : 0);
            }
#else
            // SAFETY: To be audited
            unsafe
            {
                CreateCrashDumpIfEnabled(new IntPtr(&exceptionRecord));
            }
            Interop.Sys.Abort();
#endif
        }

#if !TARGET_WINDOWS
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe void CreateCrashDumpIfEnabled(IntPtr pExceptionRecord);
#endif

        // This returns "true" once enough of the framework has been initialized to safely perform operations
        // such as filling in the stack frame and generating diagnostic support.
        public static bool SafeToPerformRichExceptionSupport
        {
            get
            {
                // Reflection needs to work as the exception code calls GetType() and GetType().ToString()
                return ReflectionCoreExecution.ExecutionEnvironment != null;
            }
        }
    }
}
