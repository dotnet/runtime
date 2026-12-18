// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Contracts;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Threading;

namespace System
{
    public static partial class Environment
    {
        public static int CurrentManagedThreadId => ManagedThreadId.Current;

        private static int s_latchedExitCode;

        public static int ExitCode
        {
            get => s_latchedExitCode;
            set => s_latchedExitCode = value;
        }

        [DoesNotReturn]
        public static void Exit(int exitCode)
        {
            s_latchedExitCode = exitCode;
            ShutdownCore();
            ExitRaw();
        }

        // Note: The CLR's Watson bucketization code looks at the caller of the FCALL method
        // to assign blame for crashes.  Don't mess with this, such as by making it call
        // another managed helper method, unless you consult with some CLR Watson experts.
        [DoesNotReturn]
        public static void FailFast(string? message)
        {
            // SAFETY: To be audited
            unsafe
            {
                RuntimeExceptionHelpers.FailFast(message);
            }
        }

        [DoesNotReturn]
        public static void FailFast(string? message, Exception? exception)
        {
            // SAFETY: To be audited
            unsafe
            {
                RuntimeExceptionHelpers.FailFast(message, exception);
            }
        }

        // Used by System.Diagnostics.Debug.Assert/Fail
        internal static void FailFast(string? message, Exception? exception, string errorSource)
        {
            // SAFETY: To be audited
            unsafe
            {
                RuntimeExceptionHelpers.FailFast(message, exception, errorSource: errorSource, reason: RhFailFastReason.AssertionFailure);
            }
        }

        // SAFETY: Reads configuration set during runtime initialization.
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern safe int GetProcessorCount();

        internal static void ShutdownCore()
        {
#if !TARGET_BROWSER // WASMTODO Be careful what happens here as if the code has called emscripten_set_main_loop then the main loop method will normally be called repeatedly after this method
            AppContext.OnProcessExit();
#endif
        }
    }
}
