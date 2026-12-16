// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Crypt32
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct CERT_ID
        {
            internal CertIdChoice dwIdChoice;
            internal CERT_ID_UNION u;

            [StructLayout(LayoutKind.Explicit)]
            internal struct CERT_ID_UNION
            {
                /// <safety>The field overlaps only integer or floating-point data, so any bit pattern is a valid value and the overlap cannot forge a managed reference.</safety>
                [FieldOffset(0)]
                internal safe CERT_ISSUER_SERIAL_NUMBER IssuerSerialNumber;

                /// <safety>The field overlaps only integer or floating-point data, so any bit pattern is a valid value and the overlap cannot forge a managed reference.</safety>
                [FieldOffset(0)]
                internal safe DATA_BLOB KeyId;

                /// <safety>The field overlaps only integer or floating-point data, so any bit pattern is a valid value and the overlap cannot forge a managed reference.</safety>
                [FieldOffset(0)]
                internal safe DATA_BLOB HashId;
            }
        }
    }
}
