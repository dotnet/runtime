// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

namespace Microsoft.Quic;

// The generated table ends at ConnectionCertificateValidationComplete. The exporter is in
// the user-mode preview tail, which must only be read on versions with this layout.
// https://github.com/microsoft/msquic/blob/v2.6.4/src/inc/msquic.h
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct QUIC_API_TABLE_V2_6
{
    internal QUIC_API_TABLE Base;
    internal nint ConnectionOpenInPartition;
    internal nint StreamProvideReceiveBuffers;
    internal nint ConnectionPoolCreate;
    internal nint ExecutionCreate;
    internal nint ExecutionDelete;
    internal nint ExecutionPoll;
    internal nint RegistrationClose2;
    internal delegate* unmanaged[Cdecl]<QUIC_HANDLE*, QUIC_KEYING_MATERIAL_CONFIG*, byte*, int> ConnectionExportKeyingMaterial;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct QUIC_KEYING_MATERIAL_CONFIG
{
    internal byte* Label;
    internal uint ContextLength;
    internal byte* Context;
    internal uint OutputLength;
}
