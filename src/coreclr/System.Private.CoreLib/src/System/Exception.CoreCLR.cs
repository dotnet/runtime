// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

namespace System
{
    public partial class Exception : ISerializable
    {
        partial void RestoreRemoteStackTrace(SerializationInfo info, StreamingContext context)
        {
            // Get the WatsonBuckets that were serialized - this is particularly
            // done to support exceptions going across AD transitions.
            //
            // We use the no throw version since we could be deserializing a pre-V4
            // exception object that may not have this entry. In such a case, we would
            // get null.
            _watsonBuckets = (byte[]?)info.GetValueNoThrow("WatsonBuckets", typeof(byte[])); // Do not rename (binary serialization)

            // If we are constructing a new exception after a cross-appdomain call...
#pragma warning disable SYSLIB0050 // StreamingContextStates is obsolete
            if (context.State == StreamingContextStates.CrossAppDomain)
#pragma warning restore SYSLIB0050
            {
                // ...this new exception may get thrown.  It is logically a re-throw, but
                //  physically a brand-new exception.  Since the stack trace is cleared
                //  on a new exception, the "_remoteStackTraceString" is provided to
                //  effectively import a stack trace from a "remote" exception.  So,
                //  move the _stackTraceString into the _remoteStackTraceString.  Note
                //  that if there is an existing _remoteStackTraceString, it will be
                //  preserved at the head of the new string, so everything works as
                //  expected.
                // Even if this exception is NOT thrown, things will still work as expected
                //  because the StackTrace property returns the concatenation of the
                //  _remoteStackTraceString and the _stackTraceString.
                _remoteStackTraceString += _stackTraceString;
                _stackTraceString = null;
            }
        }

        private IDictionary CreateDataContainer()
        {
            // SAFETY: To be audited
            unsafe
            {
                if (IsImmutableException(this))
                    return new EmptyReadOnlyDictionaryInternal();
                else
                    return new ListDictionaryInternal();
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe bool IsImmutableException(Exception e);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ExceptionNative_GetMethodFromStackTrace")]
        private static unsafe partial void GetMethodFromStackTrace(ObjectHandleOnStack stackTrace, ObjectHandleOnStack method);

        private MethodBase? GetExceptionMethodFromStackTrace()
        {
            object? stackTraceLocal = _stackTrace;
            if (stackTraceLocal == null)
            {
                return null;
            }

            IRuntimeMethodInfo? methodInfo = null;
            // SAFETY: To be audited
            unsafe
            {
                GetMethodFromStackTrace(ObjectHandleOnStack.Create(ref stackTraceLocal), ObjectHandleOnStack.Create(ref methodInfo));
            }
            Debug.Assert(methodInfo != null);

            return RuntimeType.GetMethodBase(methodInfo);
        }

        public MethodBase? TargetSite
        {
            [RequiresUnreferencedCode("Metadata for the method might be incomplete or removed")]
            get => _exceptionMethod ??= GetExceptionMethodFromStackTrace();
        }

        // This method will clear the _stackTrace of the exception object upon deserialization
        // to ensure that references from another AD/Process dont get accidentally used.
        [OnDeserialized]
        private void OnDeserialized(StreamingContext context)
        {
            _stackTrace = null;

            // We wont serialize or deserialize the IP for Watson bucketing since
            // we dont know where the deserialized object will be used in.
            // Using it across process or an AppDomain could be invalid and result
            // in AV in the runtime.
            //
            // Hence, we set it to zero when deserialization takes place.
            _ipForWatsonBuckets = UIntPtr.Zero;
        }

        // This is used by the runtime when re-throwing a managed exception.  It will
        //  copy the stack trace to _remoteStackTraceString.
        internal void InternalPreserveStackTrace()
        {
            // Make sure that the _source field is initialized if Source is not overridden.
            // We want it to contain the original faulting point.
            _ = Source;

            string? tmpStackTraceString = StackTrace;

            if (!string.IsNullOrEmpty(tmpStackTraceString))
            {
                _remoteStackTraceString = tmpStackTraceString + Environment.NewLineConst;
            }

            _stackTrace = null;
            _stackTraceString = null;
        }

        [UnmanagedCallersOnly]
        private static unsafe void InternalPreserveStackTrace(Exception* pException, Exception* pOutException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    pException->InternalPreserveStackTrace();
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pOutException = ex;
                }
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe void PrepareForForeignExceptionRaise();

        // SAFETY: Reads a global counter.
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern safe uint GetExceptionCount();

        // This is invoked by ExceptionDispatchInfo.Throw to restore the exception stack trace, corresponding to the original throw of the
        // exception, just before the exception is "rethrown".
        internal void RestoreDispatchState(in DispatchState dispatchState)
        {
            // Restore only for non-preallocated exceptions
            // SAFETY: To be audited
            unsafe
            {
                if (!IsImmutableException(this))
                {
                    // When restoring back the fields, we again create a copy and set reference to them
                    // in the exception object. This will ensure that when this exception is thrown and these
                    // fields are modified, then EDI's references remain intact.
                    //

                    // Watson buckets and remoteStackTraceString fields are captured and restored without any locks. It is possible for them to
                    // get out of sync without violating overall integrity of the system.
                    _watsonBuckets = dispatchState.WatsonBuckets;
                    _ipForWatsonBuckets = dispatchState.IpForWatsonBuckets;
                    _remoteStackTraceString = dispatchState.RemoteStackTrace;
                    _stackTrace = dispatchState.StackTrace;
                    _stackTraceString = null;

                    // Marks the TES state to indicate we have restored foreign exception
                    // dispatch information.
                    PrepareForForeignExceptionRaise();
                }
            }
        }

        private MethodBase? _exceptionMethod;  // Needed for serialization.
        internal string? _message;
        private IDictionary? _data;
        private readonly Exception? _innerException;
        private string? _helpURL;
        private object? _stackTrace;
        private byte[]? _watsonBuckets;
        private string? _stackTraceString; // Needed for serialization.
        private string? _remoteStackTraceString;
#pragma warning disable CA1823, 414  // Fields are not used from managed.
        // _dynamicMethods is an array of System.Resolver objects, used to keep
        // DynamicMethodDescs alive for the lifetime of the exception. We do this because
        // the _stackTrace field holds MethodDescs, and a DynamicMethodDesc can be destroyed
        // unless a System.Resolver object roots it.
        private string? _source;         // Mainly used by VB.
        private UIntPtr _ipForWatsonBuckets; // Used to persist the IP for Watson Bucketing
        private readonly IntPtr _xptrs;             // Internal EE stuff
        private readonly int _xcode = EXCEPTION_COMPLUS;             // Internal EE stuff
#pragma warning restore CA1823, 414

        // @MANAGED: HResult is used from within the EE!  Rename with care - check VM directory
        private int _HResult;       // HResult

        // See src\inc\corexcep.h's EXCEPTION_COMPLUS definition:
        private const int EXCEPTION_COMPLUS = unchecked((int)0xe0434352);   // Win32 exception code for CLR exceptions

        private bool HasBeenThrown => _stackTrace != null;

        private object? SerializationWatsonBuckets => _watsonBuckets;

        // This piece of infrastructure exists to help avoid deadlocks
        // between parts of CoreLib that might throw an exception while
        // holding a lock that are also used by CoreLib's ResourceManager
        // instance.  As a special case of code that may throw while holding
        // a lock, we also need to fix our asynchronous exceptions to use
        // Win32 resources as well (assuming we ever call a managed
        // constructor on instances of them).  We should grow this set of
        // exception messages as we discover problems, then move the resources
        // involved to native code.
        internal enum ExceptionMessageKind
        {
            ThreadAbort = 1,
            ThreadInterrupted = 2,
            OutOfMemory = 3
        }

        // See comment on ExceptionMessageKind
        internal static string GetMessageFromNativeResources(ExceptionMessageKind kind)
        {
            string? retMesg = null;
            // SAFETY: To be audited
            unsafe
            {
                GetMessageFromNativeResources(kind, new StringHandleOnStack(ref retMesg));
            }
            return retMesg!;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ExceptionNative_GetMessageFromNativeResources")]
        private static unsafe partial void GetMessageFromNativeResources(ExceptionMessageKind kind, StringHandleOnStack retMesg);

        internal readonly struct DispatchState
        {
            public readonly object? StackTrace;
            public readonly string? RemoteStackTrace;
            public readonly UIntPtr IpForWatsonBuckets;
            public readonly byte[]? WatsonBuckets;

            public DispatchState(
                object? stackTrace,
                string? remoteStackTrace,
                UIntPtr ipForWatsonBuckets,
                byte[]? watsonBuckets)
            {
                StackTrace = stackTrace;
                RemoteStackTrace = remoteStackTrace;
                IpForWatsonBuckets = ipForWatsonBuckets;
                WatsonBuckets = watsonBuckets;
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ExceptionNative_GetFrozenStackTrace")]
        private static unsafe partial void GetFrozenStackTrace(ObjectHandleOnStack exception, ObjectHandleOnStack stackTrace);

        internal DispatchState CaptureDispatchState()
        {
            Exception _this = this;
            object? stackTrace = null;
            // SAFETY: To be audited
            unsafe
            {
                GetFrozenStackTrace(ObjectHandleOnStack.Create(ref _this), ObjectHandleOnStack.Create(ref stackTrace));
            }

            return new DispatchState(stackTrace,
                _remoteStackTraceString, _ipForWatsonBuckets, _watsonBuckets);
        }

        // Returns true if setting the _remoteStackTraceString field is legal, false if not (immutable exception).
        // A false return value means the caller should early-exit the operation.
        // Can also throw InvalidOperationException if a stack trace is already set or if object has been thrown.
        private bool CanSetRemoteStackTrace()
        {
            // If this is a preallocated singleton exception, silently skip the operation,
            // regardless of the value of throwIfHasExistingStack.
            // SAFETY: To be audited
            unsafe
            {
                if (IsImmutableException(this))
                {
                    return false;
                }
            }

            // Check to see if the exception already has a stack set in it.
            if (_stackTrace != null || _stackTraceString != null || _remoteStackTraceString != null)
            {
                ThrowHelper.ThrowInvalidOperationException();
            }

            return true;
        }

        [UnmanagedCallersOnly]
        internal static unsafe void CreateRuntimeWrappedException(object* pThrownObject, object* pResult, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pResult = new System.Runtime.CompilerServices.RuntimeWrappedException(*pThrownObject);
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
        internal static unsafe void CreateTypeInitializationException(char* pTypeName, Exception* pInnerException, object* pResult, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    string? typeName = pTypeName is not null ? new string(pTypeName) : null;
                    Exception? innerException = pInnerException is not null ? *pInnerException : null;
                    *pResult = new TypeInitializationException(typeName, innerException);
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

#if FEATURE_COMINTEROP
        // used by vm
        [UnmanagedCallersOnly]
        internal static unsafe IntPtr GetDescriptionBstr(Exception* obj, Exception* pException)
        {
            try
            {
                string message;
                // SAFETY: To be audited
                unsafe
                {
                    message = obj->Message;
                }
                if (string.IsNullOrEmpty(message))
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        message = obj->GetClassName();
                    }
                }

                // Allocate the description BSTR.
                return Marshal.StringToBSTR(message);
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
                return IntPtr.Zero;
            }
        }

        // used by vm
        [UnmanagedCallersOnly]
        internal static unsafe IntPtr GetSourceBstr(Exception* obj, Exception* pException)
        {
            try
            {
                string? source;
                // SAFETY: To be audited
                unsafe
                {
                    source = obj->Source;
                }

                return Marshal.StringToBSTR(source);
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
                return IntPtr.Zero;
            }
        }

        private string? GetHelpContext(out uint helpContext)
        {
            helpContext = 0;
            string? helpFile = HelpLink;

            int poundPos, digitEnd;

            if (helpFile is null || (poundPos = helpFile.LastIndexOf('#')) == -1)
            {
                return helpFile;
            }

            for (digitEnd = poundPos + 1; digitEnd < helpFile.Length; digitEnd++)
            {
                if (char.IsWhiteSpace(helpFile[digitEnd]))
                    break;
            }

            if (uint.TryParse(helpFile.AsSpan(poundPos + 1, digitEnd - poundPos - 1), out helpContext))
            {
                helpFile = helpFile.Substring(0, poundPos);
            }

            return helpFile;
        }

        // used by vm
        [UnmanagedCallersOnly]
        internal static unsafe void GetHelpContextBstr(Exception* obj, IntPtr* bstr, uint* helpContext, Exception* pException)
        {
            // SAFETY: To be audited
            unsafe
            {
                *bstr = IntPtr.Zero;
            }
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    string? helpFile = obj->GetHelpContext(out *helpContext);

                    *bstr = Marshal.StringToBSTR(helpFile);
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
#endif

        [UnmanagedCallersOnly]
        internal static unsafe void CreateTargetInvocationException(Exception* pInnerException, object* pResult, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Exception? inner = pInnerException is not null ? *pInnerException : null;
                    *pResult = new System.Reflection.TargetInvocationException(inner);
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

        // See clrex.cpp for native version.
        internal enum ArgumentExceptionKind
        {
            Argument,
            ArgumentNull,
            ArgumentOutOfRange
        }

        [UnmanagedCallersOnly]
        internal static unsafe void CreateArgumentException(ArgumentExceptionKind kind, char* pResourceName, char* pParamName, object* pThrowable, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    string? message = pResourceName is not null ? SR.GetResourceString(new string(pResourceName)) : null;
                    string? paramName = pParamName is not null ? new string(pParamName) : null;

                    Debug.Assert(Enum.IsDefined(kind));
                    *pThrowable = kind switch
                    {
                        ArgumentExceptionKind.ArgumentNull => new ArgumentNullException(paramName, message),
                        ArgumentExceptionKind.ArgumentOutOfRange => new ArgumentOutOfRangeException(paramName, message),
                        _ /* ArgumentExceptionKind.Argument */ => new ArgumentException(message, paramName)
                    };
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
    }
}
