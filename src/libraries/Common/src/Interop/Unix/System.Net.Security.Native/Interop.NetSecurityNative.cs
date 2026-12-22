// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Security.Authentication.ExtendedProtection;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class NetSecurityNative
    {
        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_ReleaseGssBuffer")]
        internal static unsafe partial void ReleaseGssBuffer(
            byte* bufferPtr,
            ulong length);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_DisplayMinorStatus")]
        internal static unsafe partial Status DisplayMinorStatus(
            out Status minorStatus,
            Status statusValue,
            ref GssBuffer buffer);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_DisplayMajorStatus")]
        internal static unsafe partial Status DisplayMajorStatus(
            out Status minorStatus,
            Status statusValue,
            ref GssBuffer buffer);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_ImportUserName")]
        internal static unsafe partial Status ImportUserName(
            out Status minorStatus,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string inputName,
            int inputNameByteCount,
            out SafeGssNameHandle outputName);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_ImportPrincipalName")]
        internal static unsafe partial Status ImportPrincipalName(
            out Status minorStatus,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string inputName,
            int inputNameByteCount,
            out SafeGssNameHandle outputName);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_ReleaseName")]
        internal static unsafe partial Status ReleaseName(
            out Status minorStatus,
            ref IntPtr inputName);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_AcquireAcceptorCred")]
        internal static unsafe partial Status AcquireAcceptorCred(
            out Status minorStatus,
            PackageType packageType,
            out SafeGssCredHandle outputCredHandle);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_InitiateCredSpNego")]
        internal static unsafe partial Status InitiateCredSpNego(
            out Status minorStatus,
            SafeGssNameHandle desiredName,
            out SafeGssCredHandle outputCredHandle);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_InitiateCredWithPassword", StringMarshalling = StringMarshalling.Utf8)]
        internal static unsafe partial Status InitiateCredWithPassword(
            out Status minorStatus,
            PackageType packageType,
            SafeGssNameHandle desiredName,
            string password,
            int passwordLen,
            out SafeGssCredHandle outputCredHandle);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_ReleaseCred")]
        internal static unsafe partial Status ReleaseCred(
            out Status minorStatus,
            ref IntPtr credHandle);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_InitSecContext")]
        private static unsafe partial Status InitSecContext(
            out Status minorStatus,
            SafeGssCredHandle initiatorCredHandle,
            ref SafeGssContextHandle contextHandle,
            PackageType packageType,
            SafeGssNameHandle? targetName,
            uint reqFlags,
            ref byte inputBytes,
            int inputLength,
            ref GssBuffer token,
            out uint retFlags,
            [MarshalAs(UnmanagedType.Bool)] out bool isNtlmUsed);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_InitSecContextEx")]
        private static unsafe partial Status InitSecContext(
            out Status minorStatus,
            SafeGssCredHandle initiatorCredHandle,
            ref SafeGssContextHandle contextHandle,
            PackageType packageType,
            IntPtr cbt,
            int cbtSize,
            SafeGssNameHandle? targetName,
            uint reqFlags,
            ref byte inputBytes,
            int inputLength,
            ref GssBuffer token,
            out uint retFlags,
            [MarshalAs(UnmanagedType.Bool)] out bool isNtlmUsed);

        internal static Status InitSecContext(
            out Status minorStatus,
            SafeGssCredHandle initiatorCredHandle,
            ref SafeGssContextHandle contextHandle,
            PackageType packageType,
            SafeGssNameHandle? targetName,
            uint reqFlags,
            ReadOnlySpan<byte> inputBytes,
            ref GssBuffer token,
            out uint retFlags,
            out bool isNtlmUsed)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InitSecContext(
                    out minorStatus,
                    initiatorCredHandle,
                    ref contextHandle,
                    packageType,
                    targetName,
                    reqFlags,
                    ref MemoryMarshal.GetReference(inputBytes),
                    inputBytes.Length,
                    ref token,
                    out retFlags,
                    out isNtlmUsed);
            }
        }

        internal static Status InitSecContext(
            out Status minorStatus,
            SafeGssCredHandle initiatorCredHandle,
            ref SafeGssContextHandle contextHandle,
            PackageType packageType,
            ChannelBinding channelBinding,
            SafeGssNameHandle? targetName,
            uint reqFlags,
            ReadOnlySpan<byte> inputBytes,
            ref GssBuffer token,
            out uint retFlags,
            out bool isNtlmUsed)
        {
            // Ref-count the channel binding handle so it cannot be released while the native
            // call, which receives a raw pointer into the application-specific data, is in flight.
            bool refAdded = false;
            try
            {
                channelBinding.DangerousAddRef(ref refAdded);
                if (!TryGetChannelBindingApplicationData(channelBinding, out IntPtr cbtAppData, out int cbtAppDataSize))
                {
                    // Invalid or malformed channel binding; fail rather than passing a bogus pointer to interop.
                    minorStatus = Status.GSS_S_COMPLETE;
                    retFlags = 0;
                    isNtlmUsed = false;
                    return Status.GSS_S_BAD_BINDINGS;
                }

                // SAFETY: To be audited
                unsafe
                {
                    return InitSecContext(
                        out minorStatus,
                        initiatorCredHandle,
                        ref contextHandle,
                        packageType,
                        cbtAppData,
                        cbtAppDataSize,
                        targetName,
                        reqFlags,
                        ref MemoryMarshal.GetReference(inputBytes),
                        inputBytes.Length,
                        ref token,
                        out retFlags,
                        out isNtlmUsed);
                }
            }
            finally
            {
                if (refAdded)
                {
                    channelBinding.DangerousRelease();
                }
            }
        }

        // Resolves the application-specific data inside a SecChannelBindings buffer, honoring the
        // ApplicationDataOffset/ApplicationDataLength fields rather than assuming the data starts
        // immediately after the header. Returns false for invalid handles or out-of-bounds ranges.
        // The caller must hold a ref on the handle (DangerousAddRef) while using the returned pointer.
        private static bool TryGetChannelBindingApplicationData(ChannelBinding channelBinding, out IntPtr applicationData, out int applicationDataSize)
        {
            applicationData = IntPtr.Zero;
            applicationDataSize = 0;

            int size = channelBinding.Size;
            if (channelBinding.IsInvalid || size < sizeof(SecChannelBindings))
            {
                return false;
            }

            SecChannelBindings* bindings = (SecChannelBindings*)channelBinding.DangerousGetHandle();
            int offset;
            int length;
            // SAFETY: To be audited
            unsafe
            {
                offset = bindings->ApplicationDataOffset;
                length = bindings->ApplicationDataLength;
            }

            // The application data must lie entirely within the buffer, after the fixed header.
            if (offset < sizeof(SecChannelBindings) || length < 0 || (long)offset + length > size)
            {
                return false;
            }

            applicationData = (IntPtr)((byte*)bindings + offset);
            applicationDataSize = length;
            return true;
        }

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_AcceptSecContext")]
        private static unsafe partial Status AcceptSecContext(
            out Status minorStatus,
            SafeGssCredHandle acceptorCredHandle,
            ref SafeGssContextHandle acceptContextHandle,
            IntPtr cbt,
            int cbtSize,
            ref byte inputBytes,
            int inputLength,
            ref GssBuffer token,
            out uint retFlags,
            [MarshalAs(UnmanagedType.Bool)] out bool isNtlmUsed);

        internal static Status AcceptSecContext(
            out Status minorStatus,
            SafeGssCredHandle acceptorCredHandle,
            ref SafeGssContextHandle acceptContextHandle,
            ChannelBinding? channelBinding,
            ReadOnlySpan<byte> inputBytes,
            ref GssBuffer token,
            out uint retFlags,
            out bool isNtlmUsed)
        {
            if (channelBinding is null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return AcceptSecContext(
                        out minorStatus,
                        acceptorCredHandle,
                        ref acceptContextHandle,
                        IntPtr.Zero,
                        0,
                        ref MemoryMarshal.GetReference(inputBytes),
                        inputBytes.Length,
                        ref token,
                        out retFlags,
                        out isNtlmUsed);
                }
            }

            // Ref-count the channel binding handle so it cannot be released while the native
            // call, which receives a raw pointer into the application-specific data, is in flight.
            bool refAdded = false;
            try
            {
                channelBinding.DangerousAddRef(ref refAdded);
                if (!TryGetChannelBindingApplicationData(channelBinding, out IntPtr cbtAppData, out int cbtAppDataSize))
                {
                    // Invalid or malformed channel binding; fail rather than passing a bogus pointer to interop.
                    minorStatus = Status.GSS_S_COMPLETE;
                    retFlags = 0;
                    isNtlmUsed = false;
                    return Status.GSS_S_BAD_BINDINGS;
                }

                // SAFETY: To be audited
                unsafe
                {
                    return AcceptSecContext(
                        out minorStatus,
                        acceptorCredHandle,
                        ref acceptContextHandle,
                        cbtAppData,
                        cbtAppDataSize,
                        ref MemoryMarshal.GetReference(inputBytes),
                        inputBytes.Length,
                        ref token,
                        out retFlags,
                        out isNtlmUsed);
                }
            }
            finally
            {
                if (refAdded)
                {
                    channelBinding.DangerousRelease();
                }
            }
        }

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_DeleteSecContext")]
        internal static unsafe partial Status DeleteSecContext(
            out Status minorStatus,
            ref IntPtr contextHandle);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_GetUser")]
        internal static unsafe partial Status GetUser(
            out Status minorStatus,
            SafeGssContextHandle? acceptContextHandle,
            ref GssBuffer token);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_GetNameAttribute")]
        internal static unsafe partial Status GetNameAttribute(
            out Status minorStatus,
            SafeGssContextHandle? acceptContextHandle,
            byte* attributeName,
            uint attributeNameLen,
            [MarshalAs(UnmanagedType.Bool)] out bool isAvailable,
            [MarshalAs(UnmanagedType.Bool)] out bool isAuthenticated,
            ref GssBuffer token);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_Wrap")]
        private static unsafe partial Status Wrap(
            out Status minorStatus,
            SafeGssContextHandle? contextHandle,
            [MarshalAs(UnmanagedType.Bool)] ref bool isEncrypt,
            byte* inputBytes,
            int count,
            ref GssBuffer outBuffer);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_Unwrap")]
        private static unsafe partial Status Unwrap(
            out Status minorStatus,
            SafeGssContextHandle? contextHandle,
            [MarshalAs(UnmanagedType.Bool)] out bool isEncrypt,
            byte* inputBytes,
            int count,
            ref GssBuffer outBuffer);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_GetMic")]
        private static unsafe partial Status GetMic(
            out Status minorStatus,
            SafeGssContextHandle? contextHandle,
            byte* inputBytes,
            int inputLength,
            ref GssBuffer outBuffer);

        [LibraryImport(Interop.Libraries.NetSecurityNative, EntryPoint = "NetSecurityNative_VerifyMic")]
        private static unsafe partial Status VerifyMic(
            out Status minorStatus,
            SafeGssContextHandle? contextHandle,
            byte* inputBytes,
            int inputLength,
            byte* tokenBytes,
            int tokenLength);

        internal static Status WrapBuffer(
            out Status minorStatus,
            SafeGssContextHandle? contextHandle,
            ref bool isEncrypt,
            ReadOnlySpan<byte> inputBytes,
            ref GssBuffer outBuffer)
        {
            fixed (byte* inputBytesPtr = inputBytes)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Wrap(out minorStatus, contextHandle, ref isEncrypt, inputBytesPtr, inputBytes.Length, ref outBuffer);
                }
            }
        }

        internal static Status UnwrapBuffer(
            out Status minorStatus,
            SafeGssContextHandle? contextHandle,
            out bool isEncrypt,
            ReadOnlySpan<byte> inputBytes,
            ref GssBuffer outBuffer)
        {
            fixed (byte* inputBytesPtr = inputBytes)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unwrap(out minorStatus, contextHandle, out isEncrypt, inputBytesPtr, inputBytes.Length, ref outBuffer);
                }
            }
        }

        internal static Status GetMic(
            out Status minorStatus,
            SafeGssContextHandle? contextHandle,
            ReadOnlySpan<byte> inputBytes,
            ref GssBuffer outBuffer)
        {
            fixed (byte* inputBytesPtr = inputBytes)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return GetMic(out minorStatus, contextHandle, inputBytesPtr, inputBytes.Length, ref outBuffer);
                }
            }
        }

        internal static Status VerifyMic(
            out Status minorStatus,
            SafeGssContextHandle? contextHandle,
            ReadOnlySpan<byte> inputBytes,
            ReadOnlySpan<byte> tokenBytes)
        {
            fixed (byte* inputBytesPtr = inputBytes)
            fixed (byte* tokenBytesPtr = tokenBytes)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return VerifyMic(out minorStatus, contextHandle, inputBytesPtr, inputBytes.Length, tokenBytesPtr, tokenBytes.Length);
                }
            }
        }
    }
}
