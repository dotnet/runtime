// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Win32.SafeHandles;
using System;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
#if NET
using System.Runtime.InteropServices.Marshalling;
#endif
using System.Security;
using System.Text;

namespace Microsoft.Win32
{
    internal static partial class UnsafeNativeMethods
    {
        // Event log specific codes:

        internal const int ERROR_EVT_MESSAGE_NOT_FOUND = 15027;
        internal const int ERROR_EVT_MESSAGE_ID_NOT_FOUND = 15028;
        internal const int ERROR_EVT_UNRESOLVED_VALUE_INSERT = 15029;
        internal const int ERROR_EVT_UNRESOLVED_PARAMETER_INSERT = 15030;
        internal const int ERROR_EVT_MAX_INSERTS_REACHED = 15031;
        internal const int ERROR_EVT_MESSAGE_LOCALE_NOT_FOUND = 15033;
        internal const int ERROR_MUI_FILE_NOT_FOUND = 15100;

        internal enum EvtQueryFlags
        {
            EvtQueryChannelPath = 0x1,
            EvtQueryFilePath = 0x2,
            EvtQueryForwardDirection = 0x100,
            EvtQueryReverseDirection = 0x200,
            EvtQueryTolerateQueryErrors = 0x1000
        }

        [Flags]
        internal enum EvtSubscribeFlags
        {
            EvtSubscribeToFutureEvents = 1,
            EvtSubscribeStartAtOldestRecord = 2,
            EvtSubscribeStartAfterBookmark = 3,
            EvtSubscribeTolerateQueryErrors = 0x1000,
            EvtSubscribeStrict = 0x10000
        }

        /// <summary>
        /// Evt Variant types
        /// </summary>
        internal enum EvtVariantType
        {
            EvtVarTypeNull = 0,
            EvtVarTypeString = 1,
            EvtVarTypeAnsiString = 2,
            EvtVarTypeSByte = 3,
            EvtVarTypeByte = 4,
            EvtVarTypeInt16 = 5,
            EvtVarTypeUInt16 = 6,
            EvtVarTypeInt32 = 7,
            EvtVarTypeUInt32 = 8,
            EvtVarTypeInt64 = 9,
            EvtVarTypeUInt64 = 10,
            EvtVarTypeSingle = 11,
            EvtVarTypeDouble = 12,
            EvtVarTypeBoolean = 13,
            EvtVarTypeBinary = 14,
            EvtVarTypeGuid = 15,
            EvtVarTypeSizeT = 16,
            EvtVarTypeFileTime = 17,
            EvtVarTypeSysTime = 18,
            EvtVarTypeSid = 19,
            EvtVarTypeHexInt32 = 20,
            EvtVarTypeHexInt64 = 21,
            // these types used internally
            EvtVarTypeEvtHandle = 32,
            EvtVarTypeEvtXml = 35,
            // Array = 128
            EvtVarTypeStringArray = 129,
            EvtVarTypeUInt32Array = 136
        }

        internal enum EvtMasks
        {
            EVT_VARIANT_TYPE_MASK = 0x7f,
            EVT_VARIANT_TYPE_ARRAY = 128
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SystemTime
        {
            [MarshalAs(UnmanagedType.U2)]
            public short Year;
            [MarshalAs(UnmanagedType.U2)]
            public short Month;
            [MarshalAs(UnmanagedType.U2)]
            public short DayOfWeek;
            [MarshalAs(UnmanagedType.U2)]
            public short Day;
            [MarshalAs(UnmanagedType.U2)]
            public short Hour;
            [MarshalAs(UnmanagedType.U2)]
            public short Minute;
            [MarshalAs(UnmanagedType.U2)]
            public short Second;
            [MarshalAs(UnmanagedType.U2)]
            public short Milliseconds;
        }

        [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Auto)]
#pragma warning disable 618 // System.Core still uses SecurityRuleSet.Level1
        [SecurityCritical(SecurityCriticalScope.Everything)]
#pragma warning restore 618
        internal struct EvtVariant
        {
            [FieldOffset(0)]
            public unsafe uint UInteger;
            [FieldOffset(0)]
            public unsafe int Integer;
            [FieldOffset(0)]
            public unsafe byte UInt8;
            [FieldOffset(0)]
            public unsafe short Short;
            [FieldOffset(0)]
            public unsafe ushort UShort;
            [FieldOffset(0)]
            public unsafe uint Bool;
            [FieldOffset(0)]
            public unsafe byte ByteVal;
            [FieldOffset(0)]
            public unsafe byte SByte;
            [FieldOffset(0)]
            public unsafe ulong ULong;
            [FieldOffset(0)]
            public unsafe long Long;
            [FieldOffset(0)]
            public unsafe float Single;
            [FieldOffset(0)]
            public unsafe double Double;
            [FieldOffset(0)]
            public unsafe IntPtr StringVal;
            [FieldOffset(0)]
            public unsafe IntPtr AnsiString;
            [FieldOffset(0)]
            public unsafe IntPtr SidVal;
            [FieldOffset(0)]
            public unsafe IntPtr Binary;
            [FieldOffset(0)]
            public unsafe IntPtr Reference;
            [FieldOffset(0)]
            public unsafe IntPtr Handle;
            [FieldOffset(0)]
            public unsafe IntPtr GuidReference;
            [FieldOffset(0)]
            public unsafe ulong FileTime;
            [FieldOffset(0)]
            public unsafe IntPtr SystemTime;
            [FieldOffset(0)]
            public unsafe IntPtr SizeT;
            [FieldOffset(8)]
            public unsafe uint Count;   // number of elements (not length) in bytes.
            [FieldOffset(12)]
            public unsafe uint Type;
        }

        internal enum EvtEventPropertyId
        {
            EvtEventQueryIDs = 0,
            EvtEventPath = 1
        }

        /// <summary>
        /// The query flags to get information about query
        /// </summary>
        internal enum EvtQueryPropertyId
        {
            EvtQueryNames = 0,   //String;   //Variant will be array of EvtVarTypeString
            EvtQueryStatuses = 1 //UInt32;   //Variant will be Array of EvtVarTypeUInt32
        }

        /// <summary>
        /// Publisher Metadata properties
        /// </summary>
        internal enum EvtPublisherMetadataPropertyId
        {
            EvtPublisherMetadataPublisherGuid = 0,      // EvtVarTypeGuid
            EvtPublisherMetadataResourceFilePath = 1,       // EvtVarTypeString
            EvtPublisherMetadataParameterFilePath = 2,      // EvtVarTypeString
            EvtPublisherMetadataMessageFilePath = 3,        // EvtVarTypeString
            EvtPublisherMetadataHelpLink = 4,               // EvtVarTypeString
            EvtPublisherMetadataPublisherMessageID = 5,     // EvtVarTypeUInt32

            EvtPublisherMetadataChannelReferences = 6,      // EvtVarTypeEvtHandle, ObjectArray
            EvtPublisherMetadataChannelReferencePath = 7,   // EvtVarTypeString
            EvtPublisherMetadataChannelReferenceIndex = 8,  // EvtVarTypeUInt32
            EvtPublisherMetadataChannelReferenceID = 9,     // EvtVarTypeUInt32
            EvtPublisherMetadataChannelReferenceFlags = 10,  // EvtVarTypeUInt32
            EvtPublisherMetadataChannelReferenceMessageID = 11, // EvtVarTypeUInt32

            EvtPublisherMetadataLevels = 12,                 // EvtVarTypeEvtHandle, ObjectArray
            EvtPublisherMetadataLevelName = 13,              // EvtVarTypeString
            EvtPublisherMetadataLevelValue = 14,             // EvtVarTypeUInt32
            EvtPublisherMetadataLevelMessageID = 15,         // EvtVarTypeUInt32

            EvtPublisherMetadataTasks = 16,                  // EvtVarTypeEvtHandle, ObjectArray
            EvtPublisherMetadataTaskName = 17,               // EvtVarTypeString
            EvtPublisherMetadataTaskEventGuid = 18,          // EvtVarTypeGuid
            EvtPublisherMetadataTaskValue = 19,              // EvtVarTypeUInt32
            EvtPublisherMetadataTaskMessageID = 20,          // EvtVarTypeUInt32

            EvtPublisherMetadataOpcodes = 21,                // EvtVarTypeEvtHandle, ObjectArray
            EvtPublisherMetadataOpcodeName = 22,             // EvtVarTypeString
            EvtPublisherMetadataOpcodeValue = 23,            // EvtVarTypeUInt32
            EvtPublisherMetadataOpcodeMessageID = 24,        // EvtVarTypeUInt32

            EvtPublisherMetadataKeywords = 25,               // EvtVarTypeEvtHandle, ObjectArray
            EvtPublisherMetadataKeywordName = 26,            // EvtVarTypeString
            EvtPublisherMetadataKeywordValue = 27,           // EvtVarTypeUInt64
            EvtPublisherMetadataKeywordMessageID = 28//,       // EvtVarTypeUInt32
            // EvtPublisherMetadataPropertyIdEND
        }

        internal enum EvtChannelReferenceFlags
        {
            EvtChannelReferenceImported = 1
        }

        internal enum EvtEventMetadataPropertyId
        {
            EventMetadataEventID,        // EvtVarTypeUInt32
            EventMetadataEventVersion,   // EvtVarTypeUInt32
            EventMetadataEventChannel,   // EvtVarTypeUInt32
            EventMetadataEventLevel,     // EvtVarTypeUInt32
            EventMetadataEventOpcode,    // EvtVarTypeUInt32
            EventMetadataEventTask,      // EvtVarTypeUInt32
            EventMetadataEventKeyword,   // EvtVarTypeUInt64
            EventMetadataEventMessageID, // EvtVarTypeUInt32
            EventMetadataEventTemplate   // EvtVarTypeString
            // EvtEventMetadataPropertyIdEND
        }

        // CHANNEL CONFIGURATION
        internal enum EvtChannelConfigPropertyId
        {
            EvtChannelConfigEnabled = 0,            // EvtVarTypeBoolean
            EvtChannelConfigIsolation,              // EvtVarTypeUInt32, EVT_CHANNEL_ISOLATION_TYPE
            EvtChannelConfigType,                   // EvtVarTypeUInt32, EVT_CHANNEL_TYPE
            EvtChannelConfigOwningPublisher,        // EvtVarTypeString
            EvtChannelConfigClassicEventlog,        // EvtVarTypeBoolean
            EvtChannelConfigAccess,                 // EvtVarTypeString
            EvtChannelLoggingConfigRetention,       // EvtVarTypeBoolean
            EvtChannelLoggingConfigAutoBackup,      // EvtVarTypeBoolean
            EvtChannelLoggingConfigMaxSize,         // EvtVarTypeUInt64
            EvtChannelLoggingConfigLogFilePath,     // EvtVarTypeString
            EvtChannelPublishingConfigLevel,        // EvtVarTypeUInt32
            EvtChannelPublishingConfigKeywords,     // EvtVarTypeUInt64
            EvtChannelPublishingConfigControlGuid,  // EvtVarTypeGuid
            EvtChannelPublishingConfigBufferSize,   // EvtVarTypeUInt32
            EvtChannelPublishingConfigMinBuffers,   // EvtVarTypeUInt32
            EvtChannelPublishingConfigMaxBuffers,   // EvtVarTypeUInt32
            EvtChannelPublishingConfigLatency,      // EvtVarTypeUInt32
            EvtChannelPublishingConfigClockType,    // EvtVarTypeUInt32, EVT_CHANNEL_CLOCK_TYPE
            EvtChannelPublishingConfigSidType,      // EvtVarTypeUInt32, EVT_CHANNEL_SID_TYPE
            EvtChannelPublisherList,                // EvtVarTypeString | EVT_VARIANT_TYPE_ARRAY
            EvtChannelConfigPropertyIdEND
        }

        // LOG INFORMATION
        internal enum EvtLogPropertyId
        {
            EvtLogCreationTime = 0,             // EvtVarTypeFileTime
            EvtLogLastAccessTime,               // EvtVarTypeFileTime
            EvtLogLastWriteTime,                // EvtVarTypeFileTime
            EvtLogFileSize,                     // EvtVarTypeUInt64
            EvtLogAttributes,                   // EvtVarTypeUInt32
            EvtLogNumberOfLogRecords,           // EvtVarTypeUInt64
            EvtLogOldestRecordNumber,           // EvtVarTypeUInt64
            EvtLogFull,                         // EvtVarTypeBoolean
        }

        internal enum EvtExportLogFlags
        {
            EvtExportLogChannelPath = 1,
            EvtExportLogFilePath = 2,
            EvtExportLogTolerateQueryErrors = 0x1000
        }

        // RENDERING
        internal enum EvtRenderContextFlags
        {
            EvtRenderContextValues = 0,      // Render specific properties
            EvtRenderContextSystem = 1,      // Render all system properties (System)
            EvtRenderContextUser = 2         // Render all user properties (User/EventData)
        }

        internal enum EvtRenderFlags
        {
            EvtRenderEventValues = 0,       // Variants
            EvtRenderEventXml = 1,          // XML
            EvtRenderBookmark = 2           // Bookmark
        }

        internal enum EvtFormatMessageFlags
        {
            EvtFormatMessageEvent = 1,
            EvtFormatMessageLevel = 2,
            EvtFormatMessageTask = 3,
            EvtFormatMessageOpcode = 4,
            EvtFormatMessageKeyword = 5,
            EvtFormatMessageChannel = 6,
            EvtFormatMessageProvider = 7,
            EvtFormatMessageId = 8,
            EvtFormatMessageXml = 9
        }

        internal enum EvtSystemPropertyId
        {
            EvtSystemProviderName = 0,          // EvtVarTypeString
            EvtSystemProviderGuid,              // EvtVarTypeGuid
            EvtSystemEventID,                   // EvtVarTypeUInt16
            EvtSystemQualifiers,                // EvtVarTypeUInt16
            EvtSystemLevel,                     // EvtVarTypeUInt8
            EvtSystemTask,                      // EvtVarTypeUInt16
            EvtSystemOpcode,                    // EvtVarTypeUInt8
            EvtSystemKeywords,                  // EvtVarTypeHexInt64
            EvtSystemTimeCreated,               // EvtVarTypeFileTime
            EvtSystemEventRecordId,             // EvtVarTypeUInt64
            EvtSystemActivityID,                // EvtVarTypeGuid
            EvtSystemRelatedActivityID,         // EvtVarTypeGuid
            EvtSystemProcessID,                 // EvtVarTypeUInt32
            EvtSystemThreadID,                  // EvtVarTypeUInt32
            EvtSystemChannel,                   // EvtVarTypeString
            EvtSystemComputer,                  // EvtVarTypeString
            EvtSystemUserID,                    // EvtVarTypeSid
            EvtSystemVersion,                   // EvtVarTypeUInt8
            EvtSystemPropertyIdEND
        }

        // SESSION
        internal enum EvtLoginClass
        {
            EvtRpcLogin = 1
        }

#if NET
        [NativeMarshalling(typeof(Marshaller))]
#endif
        [StructLayout(LayoutKind.Sequential)]
        internal struct EvtRpcLogin
        {
            [MarshalAs(UnmanagedType.LPWStr)]
            public string Server;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string? User;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string? Domain;
            public CoTaskMemUnicodeSafeHandle Password;
            public int Flags;

            public EvtRpcLogin(string server, string? user, string? domain, CoTaskMemUnicodeSafeHandle password, int flags)
            {
                Server = server;
                User = user;
                Domain = domain;
                Password = password;
                Flags = flags;
            }

#if NET
            [CustomMarshaller(typeof(EvtRpcLogin), MarshalMode.ManagedToUnmanagedRef, typeof(ValueMarshaller))]
            public static class Marshaller
            {
                public struct ValueMarshaller
                {
                    public struct Native
                    {
                        public IntPtr Server;
                        public IntPtr User;
                        public IntPtr Domain;
                        public IntPtr Password;
                        public int Flags;
                    }

                    private CoTaskMemUnicodeSafeHandle _passwordHandle;
                    private IntPtr _originalHandleValue;
                    private Native _value;
                    private bool _passwordHandleAddRefd;

                    public void FromManaged(EvtRpcLogin managed)
                    {
                        _passwordHandleAddRefd = false;
                        _value.Server = Marshal.StringToCoTaskMemUni(managed.Server);
                        _value.User = Marshal.StringToCoTaskMemUni(managed.User);
                        _value.Domain = Marshal.StringToCoTaskMemUni(managed.Domain);
                        _passwordHandle = managed.Password;
                        _passwordHandle.DangerousAddRef(ref _passwordHandleAddRefd);
                        _value.Password = _originalHandleValue = _passwordHandle.DangerousGetHandle();
                        _value.Flags = managed.Flags;
                    }

                    public Native ToUnmanaged() => _value;

                    public void FromUnmanaged(Native value)
                    {
                        _value = value;
                    }

                    public EvtRpcLogin ToManaged()
                    {
                        // SafeHandle fields cannot change the underlying handle value during marshalling.
                        if (_value.Password != _originalHandleValue)
                        {
                            // Match the same exception type that the built-in marshalling throws.
                            throw new NotSupportedException();
                        }

                        // SAFETY: To be audited
                        unsafe
                        {
                            return new EvtRpcLogin
                            (
                                server: Marshal.PtrToStringUni(_value.Server)!,
                                user: Marshal.PtrToStringUni(_value.User),
                                domain: Marshal.PtrToStringUni(_value.Domain),
                                password: _passwordHandle,
                                flags: _value.Flags
                            );
                        }
                    }

                    public void Free()
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            Marshal.FreeCoTaskMem(_value.Server);
                            Marshal.FreeCoTaskMem(_value.User);
                            Marshal.FreeCoTaskMem(_value.Domain);
                        }
                        if (_passwordHandleAddRefd)
                        {
                            _passwordHandle.DangerousRelease();
                        }
                    }
                }
            }
#endif
        }

        // SEEK
        [Flags]
        internal enum EvtSeekFlags
        {
            EvtSeekRelativeToFirst = 1,
            EvtSeekRelativeToLast = 2,
            EvtSeekRelativeToCurrent = 3,
            EvtSeekRelativeToBookmark = 4,
            EvtSeekOriginMask = 7,
            EvtSeekStrict = 0x10000
        }

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtQuery(
                            EventLogHandle session,
                            [MarshalAs(UnmanagedType.LPWStr)] string? path,
                            [MarshalAs(UnmanagedType.LPWStr)] string? query,
                            int flags);

        // SEEK
        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtSeek(
                            EventLogHandle resultSet,
                            long position,
                            EventLogHandle bookmark,
                            int timeout,
                            EvtSeekFlags flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtSubscribe(
                            EventLogHandle session,
                            SafeWaitHandle signalEvent,
                            [MarshalAs(UnmanagedType.LPWStr)] string? path,
                            [MarshalAs(UnmanagedType.LPWStr)] string? query,
                            EventLogHandle bookmark,
                            IntPtr context,
                            IntPtr callback,
                            int flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtNext(
                            EventLogHandle queryHandle,
                            int eventSize,
                            [MarshalAs(UnmanagedType.LPArray)] IntPtr[] events,
                            int timeout,
                            int flags,
                            ref int returned);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtCancel(EventLogHandle handle);

        [LibraryImport(Interop.Libraries.Wevtapi)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtClose(IntPtr handle);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtGetEventInfo(
                            EventLogHandle eventHandle,
                            EvtEventPropertyId propertyId,
                            int bufferSize,
                            IntPtr bufferPtr,
                            out int bufferUsed);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtGetQueryInfo(
                            EventLogHandle queryHandle,
                            EvtQueryPropertyId propertyId,
                            int bufferSize,
                            IntPtr buffer,
                            ref int bufferRequired);

        // PUBLISHER METADATA
        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtOpenPublisherMetadata(
                            EventLogHandle session,
                            [MarshalAs(UnmanagedType.LPWStr)] string? publisherId,
                            [MarshalAs(UnmanagedType.LPWStr)] string? logFilePath,
                            int locale,
                            int flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtGetPublisherMetadataProperty(
                            EventLogHandle publisherMetadataHandle,
                            EvtPublisherMetadataPropertyId propertyId,
                            int flags,
                            int publisherMetadataPropertyBufferSize,
                            IntPtr publisherMetadataPropertyBuffer,
                            out int publisherMetadataPropertyBufferUsed);

        // NEW

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtGetObjectArraySize(
                            EventLogHandle objectArray,
                            out int objectArraySize);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtGetObjectArrayProperty(
                            EventLogHandle objectArray,
                            int propertyId,
                            int arrayIndex,
                            int flags,
                            int propertyValueBufferSize,
                            IntPtr propertyValueBuffer,
                            out int propertyValueBufferUsed);

        // NEW 2
        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtOpenEventMetadataEnum(
                            EventLogHandle publisherMetadata,
                            int flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtNextEventMetadata(
                            EventLogHandle eventMetadataEnum,
                            int flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtGetEventMetadataProperty(
                            EventLogHandle eventMetadata,
                            EvtEventMetadataPropertyId propertyId,
                            int flags,
                            int eventMetadataPropertyBufferSize,
                            IntPtr eventMetadataPropertyBuffer,
                            out int eventMetadataPropertyBufferUsed);

        // Channel Configuration Native Api

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtOpenChannelEnum(
                            EventLogHandle session,
                            int flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtNextChannelPath(
                            EventLogHandle channelEnum,
                            int channelPathBufferSize,
                            [Out] char[]? channelPathBuffer,
                            out int channelPathBufferUsed);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtOpenPublisherEnum(
                            EventLogHandle session,
                            int flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtNextPublisherId(
                            EventLogHandle publisherEnum,
                            int publisherIdBufferSize,
                            [Out] char[]? publisherIdBuffer,
                            out int publisherIdBufferUsed);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtOpenChannelConfig(
                            EventLogHandle session,
                            [MarshalAs(UnmanagedType.LPWStr)] string channelPath,
                            int flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtSaveChannelConfig(
                            EventLogHandle channelConfig,
                            int flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtSetChannelConfigProperty(
                            EventLogHandle channelConfig,
                            EvtChannelConfigPropertyId propertyId,
                            int flags,
                            ref EvtVariant propertyValue);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtGetChannelConfigProperty(
                            EventLogHandle channelConfig,
                            EvtChannelConfigPropertyId propertyId,
                            int flags,
                            int propertyValueBufferSize,
                            IntPtr propertyValueBuffer,
                            out int propertyValueBufferUsed);

        // Log Information Native Api

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtOpenLog(
                            EventLogHandle session,
                            [MarshalAs(UnmanagedType.LPWStr)] string path,
                            PathType flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtGetLogInfo(
                            EventLogHandle log,
                            EvtLogPropertyId propertyId,
                            int propertyValueBufferSize,
                            IntPtr propertyValueBuffer,
                            out int propertyValueBufferUsed);

        // LOG MANIPULATION

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtExportLog(
                            EventLogHandle session,
                            [MarshalAs(UnmanagedType.LPWStr)] string channelPath,
                            [MarshalAs(UnmanagedType.LPWStr)] string? query,
                            [MarshalAs(UnmanagedType.LPWStr)] string targetFilePath,
                            int flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtArchiveExportedLog(
                            EventLogHandle session,
                            [MarshalAs(UnmanagedType.LPWStr)] string logFilePath,
                            int locale,
                            int flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtClearLog(
                            EventLogHandle session,
                            [MarshalAs(UnmanagedType.LPWStr)] string channelPath,
                            [MarshalAs(UnmanagedType.LPWStr)] string? targetFilePath,
                            int flags);

        // RENDERING
        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtCreateRenderContext(
                            int valuePathsCount,
                            [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)]
                                string[]? valuePaths,
                            EvtRenderContextFlags flags);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtRender(
                            EventLogHandle context,
                            EventLogHandle eventHandle,
                            EvtRenderFlags flags,
                            int buffSize,
                            [Out] char[]? buffer,
                            out int buffUsed,
                            out int propCount);

        [LibraryImport(Interop.Libraries.Wevtapi, EntryPoint = "EvtRender", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtRender(
                            EventLogHandle context,
                            EventLogHandle eventHandle,
                            EvtRenderFlags flags,
                            int buffSize,
                            IntPtr buffer,
                            out int buffUsed,
                            out int propCount);

#if NET
        [NativeMarshalling(typeof(Marshaller))]
#endif
        [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode)]
        internal struct EvtStringVariant
        {
            [MarshalAs(UnmanagedType.LPWStr), FieldOffset(0)]
            public unsafe string? StringVal;
            [FieldOffset(8)]
            public unsafe uint Count;
            [FieldOffset(12)]
            public unsafe uint Type;

#if NET
            [CustomMarshaller(typeof(EvtStringVariant), MarshalMode.Default, typeof(Marshaller))]
            public static class Marshaller
            {
                public static Native ConvertToUnmanaged(EvtStringVariant managed) => new(managed);
                public static EvtStringVariant ConvertToManaged(Native native) => native.ToManaged();
                public static void Free(Native native) => native.FreeNative();

                [StructLayout(LayoutKind.Explicit)]
                public struct Native
                {
                    [FieldOffset(0)]
                    private unsafe IntPtr StringVal;
                    [FieldOffset(8)]
                    private unsafe uint Count;
                    [FieldOffset(12)]
                    private unsafe uint Type;

                    public Native(EvtStringVariant managed)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            StringVal = Marshal.StringToCoTaskMemUni(managed.StringVal);
                            Count = managed.Count;
                            Type = managed.Type;
                        }
                    }

                    public EvtStringVariant ToManaged()
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            return new EvtStringVariant
                            {
                                StringVal = Marshal.PtrToStringUni(StringVal),
                                Count = Count,
                                Type = Type
                            };
                        }
                    }

                    public void FreeNative()
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            Marshal.FreeCoTaskMem(StringVal);
                        }
                    }
                }
            }
#endif
        };

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtFormatMessage(
                             EventLogHandle publisherMetadataHandle,
                             EventLogHandle eventHandle,
                             uint messageId,
                             int valueCount,
                             EvtStringVariant[]? values,
                             EvtFormatMessageFlags flags,
                             int bufferSize,
                             Span<char> buffer,
                             out int bufferUsed);

        [LibraryImport(Interop.Libraries.Wevtapi, EntryPoint = "EvtFormatMessage", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtFormatMessageBuffer(
                             EventLogHandle publisherMetadataHandle,
                             EventLogHandle eventHandle,
                             uint messageId,
                             int valueCount,
                             IntPtr values,
                             EvtFormatMessageFlags flags,
                             int bufferSize,
                             IntPtr buffer,
                             out int bufferUsed);

        // SESSION
        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtOpenSession(
                            EvtLoginClass loginClass,
                            ref EvtRpcLogin login,
                            int timeout,
                            int flags);

        // BOOKMARK
        [LibraryImport(Interop.Libraries.Wevtapi, EntryPoint = "EvtCreateBookmark", SetLastError = true)]
        internal static unsafe partial EventLogHandle EvtCreateBookmark(
                            [MarshalAs(UnmanagedType.LPWStr)] string? bookmarkXml);

        [LibraryImport(Interop.Libraries.Wevtapi, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool EvtUpdateBookmark(
                            EventLogHandle bookmark,
                            EventLogHandle eventHandle);
        //
        // EventLog
        //
    }
}
