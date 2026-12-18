// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// The Debugger class is a part of the System.Diagnostics package
// and is used for communicating with a debugger.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.Diagnostics
{
    public static partial class Debugger
    {
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "DebugDebugger_Break")]
        private static unsafe partial void BreakInternal();

        // Break causes a breakpoint to be signalled to an attached debugger.  If no debugger
        // is attached, the user is asked if they want to attach a debugger. If yes, then the
        // debugger is launched.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Break()
        {
            // SAFETY: To be audited
            unsafe
            {
                BreakInternal();
            }
        }

        // Launch launches & attaches a debugger to the process. If a debugger is already attached,
        // nothing happens.
        //
        public static bool Launch()
        {
            // SAFETY: To be audited
            unsafe
            {
                return IsAttached || LaunchInternal();
            }
        }

        // This class implements code:ICustomDebuggerNotification and provides a type to be used to notify
        // the debugger that execution is about to enter a path that involves a cross-thread dependency.
        // See code:NotifyOfCrossThreadDependency for more details.
        private sealed class CrossThreadDependencyNotification : ICustomDebuggerNotification { }

        // Sends a notification to the debugger to indicate that execution is about to enter a path
        // involving a cross thread dependency. A debugger that has opted into this type of notification
        // can take appropriate action on receipt. For example, performing a funceval normally requires
        // freezing all threads but the one performing the funceval. If the funceval requires execution on
        // more than one thread, as might occur in remoting scenarios, the funceval will block. This
        // notification will apprise the debugger that it will need  to slip a thread or abort the funceval
        // in such a situation. The notification is subject to collection after this function returns.
        //
        public static void NotifyOfCrossThreadDependency()
        {
            if (IsAttached)
            {
                NotifyOfCrossThreadDependencySlow();
            }

            // Do not inline the slow path
            [MethodImpl(MethodImplOptions.NoInlining)]
            static void NotifyOfCrossThreadDependencySlow()
            {
                var notify = new CrossThreadDependencyNotification();
                // SAFETY: To be audited
                unsafe
                {
                    CustomNotification(ObjectHandleOnStack.Create(ref notify));
                }
            }
        }

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "DebugDebugger_Launch")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool LaunchInternal();

        // Returns whether or not a managed debugger is attached to the process.
        public static bool IsAttached
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return IsSupported && IsManagedDebuggerAttached() != 0;
                }
            }
        }

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "DebugDebugger_IsManagedDebuggerAttached")]
        [SuppressGCTransition]
        private static unsafe partial int IsManagedDebuggerAttached();

        // Posts a message for the attached debugger.  If there is no
        // debugger attached, has no effect.  The debugger may or may not
        // report the message depending on its settings.
        public static void Log(int level, string? category, string? message)
        {
            // SAFETY: To be audited
            unsafe
            {
                LogInternal(level, category, message);
            }
        }

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "DebugDebugger_Log", StringMarshalling = StringMarshalling.Utf16)]
        private static unsafe partial void LogInternal(int level, string? category, string? message);

        // Checks to see if an attached debugger has logging enabled
        public static bool IsLogging()
        {
            // SAFETY: To be audited
            unsafe
            {
                return IsLoggingInternal() != 0;
            }
        }

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "DebugDebugger_IsLoggingHelper")]
        [SuppressGCTransition]
        private static unsafe partial int IsLoggingInternal();

        // Posts a custom notification for the attached debugger.  If there is no
        // debugger attached, has no effect.  The debugger may or may not
        // report the notification depending on its settings.
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "DebugDebugger_CustomNotification")]
        private static unsafe partial void CustomNotification(ObjectHandleOnStack data);

        // implementation of CORINFO_HELP_USER_BREAKPOINT
        [StackTraceHidden]
        [DebuggerStepThrough]
        [DebuggerHidden]
        internal static void UserBreakpoint() => Break();

        [UnmanagedCallersOnly]
        [StackTraceHidden]
        [DebuggerHidden]
        internal static void InvokeFunction(IntPtr context)
        {
            // Exceptions must reach the native catcher without a managed catch site.
            if (!IsSupported)
            {
                throw new NotSupportedException();
            }
            // SAFETY: To be audited
            unsafe
            {
                FunctionEvaluation.Run((FunctionEvaluation.Context*)context);
            }
        }
    }
}
