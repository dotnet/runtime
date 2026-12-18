// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace System.Diagnostics.Tracing
{
    internal sealed class EventPipeEventProvider : EventProviderImpl
    {
        private const int DisabledProviderHandle = -1;

        private readonly WeakReference<EventProvider> _eventProvider;
        private IntPtr _provHandle;
        private GCHandle<EventPipeEventProvider> _gcHandle;

        internal EventPipeEventProvider(EventProvider eventProvider)
        {
            _eventProvider = new WeakReference<EventProvider>(eventProvider);
        }

        protected override unsafe void HandleEnableNotification(
                                    EventProvider target,
                                    byte* additionalData,
                                    byte level,
                                    long matchAnyKeywords,
                                    long matchAllKeywords,
                                    Interop.Advapi32.EVENT_FILTER_DESCRIPTOR* filterData)
        {
            ulong id = 0;
            if (additionalData != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    id = BitConverter.ToUInt64(new ReadOnlySpan<byte>(additionalData, sizeof(ulong)));
                }
            }

            // EventPipe issues Interop.Advapi32.EVENT_CONTROL_CODE_ENABLE_PROVIDER if a session
            // is stopping as long as some other session is still enabled. If the session is stopping
            // the session ID will be null, if it is a session starting it will be a non-zero value
            bool bEnabling = id != 0;

            IDictionary<string, string?>? args = null;
            ControllerCommand command = ControllerCommand.Update;

            if (bEnabling)
            {
                byte[]? filterDataBytes = null;
                if (filterData != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        MarshalFilterData(filterData, out command, out filterDataBytes);
                    }
                }

                args = ParseFilterData(filterDataBytes);
            }

            // Since we are sharing logic across ETW and EventPipe in OnControllerCommand we have to set up data to
            // mimic ETW to get the right commands sent to EventSources. perEventSourceSessionId has special meaning,
            // if it is -1 the this command will be translated to a Disable command in EventSource.OnEventCommand. If
            // it is 0-3 it indicates an ETW session with activities, and SessionMask.MAX (4) means legacy ETW session.
            // We send SessionMask.MAX just to conform.
            target.OnControllerCommand(command, args, bEnabling ? (int)SessionMask.MAX : -1);
        }

        [UnmanagedCallersOnly]
        private static unsafe void Callback(byte* sourceId, int isEnabled, byte level,
            long matchAnyKeywords, long matchAllKeywords, Interop.Advapi32.EVENT_FILTER_DESCRIPTOR* filterData, void* callbackContext)
        {
            EventPipeEventProvider _this = GCHandle<EventPipeEventProvider>.FromIntPtr((IntPtr)callbackContext).Target;
            if (_this._eventProvider.TryGetTarget(out EventProvider? target))
            {
                // SAFETY: To be audited
                unsafe
                {
                    _this.ProviderCallback(target, sourceId, isEnabled, level, matchAnyKeywords, matchAllKeywords, filterData);
                }
            }
        }

        internal bool IsRegistered => _provHandle != IntPtr.Zero;

        // Register an event provider.
        internal override void Register(Guid id, string name)
        {
            Debug.Assert(!_gcHandle.IsAllocated);
            _gcHandle = new GCHandle<EventPipeEventProvider>(this);

            try
            {
                IntPtr handle;
                // SAFETY: To be audited
                unsafe
                {
                    handle = EventPipeInternal.CreateProvider(name, &Callback, (void*)GCHandle<EventPipeEventProvider>.ToIntPtr(_gcHandle));
                }
                if (handle == IntPtr.Zero)
                    throw new OutOfMemoryException();

                if (handle != DisabledProviderHandle)
                    _provHandle = handle;
            }
            finally
            {
                if (!IsRegistered)
                    _gcHandle.Dispose();
            }
        }

        // Unregister an event provider.
        // Calling Unregister within a Callback will result in a deadlock
        // as deleting the provider with an active tracing session will block
        // until all of the provider's callbacks are completed.
        internal override void Unregister()
        {
            if (_provHandle != 0)
            {
                // SAFETY: To be audited
                unsafe
                {
                    EventPipeInternal.DeleteProvider(_provHandle);
                }
                _provHandle = 0;
            }
            _gcHandle.Dispose();
        }

        // Write an event.
        internal override unsafe EventProvider.WriteEventErrorCode EventWriteTransfer(
            in EventDescriptor eventDescriptor,
            IntPtr eventHandle,
            Guid* activityId,
            Guid* relatedActivityId,
            int userDataCount,
            EventProvider.EventData* userData)
        {
            if (eventHandle != IntPtr.Zero)
            {
                if (userDataCount == 0)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        EventPipeInternal.WriteEventData(eventHandle, null, 0, activityId, relatedActivityId);
                    }
                    return EventProvider.WriteEventErrorCode.NoError;
                }

                // If Channel == 11, this is a TraceLogging event.
                // The first 3 descriptors contain event metadata that is emitted for ETW and should be discarded on EventPipe.
                // EventPipe metadata is provided via the EventPipeEventProvider.DefineEventHandle.
                if (eventDescriptor.Channel == 11)
                {
                    userData += 3;
                    userDataCount -= 3;
                    Debug.Assert(userDataCount >= 0);
                }
                // SAFETY: To be audited
                unsafe
                {
                    EventPipeInternal.WriteEventData(eventHandle, userData, (uint)userDataCount, activityId, relatedActivityId);
                }
            }

            return EventProvider.WriteEventErrorCode.NoError;
        }

        // Define an EventPipeEvent handle.
        internal override unsafe IntPtr DefineEventHandle(uint eventID, string eventName, long keywords, uint eventVersion, uint level,
            byte* pMetadata, uint metadataLength)
        {
            // SAFETY: To be audited
            unsafe
            {
                return IsRegistered
                    ? EventPipeInternal.DefineEvent(_provHandle, eventID, keywords, eventVersion, level, pMetadata, metadataLength)
                    : IntPtr.Zero;
            }
        }

        // Get or set the per-thread activity ID.
        internal static int EventActivityIdControl(Interop.Advapi32.ActivityControl controlCode, ref Guid activityId)
        {
            // SAFETY: To be audited
            unsafe
            {
                return EventPipeInternal.EventActivityIdControl((uint)controlCode, ref activityId);
            }
        }
    }
}
