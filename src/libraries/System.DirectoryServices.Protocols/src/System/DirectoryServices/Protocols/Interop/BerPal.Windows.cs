// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

namespace System.DirectoryServices.Protocols
{
    internal static class BerPal
    {
        internal static void FreeBervalArray(IntPtr ptrResult)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ldap.ber_bvecfree(ptrResult);
            }
        }

        internal static void FreeBerval(IntPtr flattenptr)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ldap.ber_bvfree(flattenptr);
            }
        }

        internal static void FreeBerElement(IntPtr berelement, int option)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ldap.ber_free(berelement, option);
            }
        }

        internal static int FlattenBerElement(SafeBerHandle berElement, ref IntPtr flattenptr)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ber_flatten(berElement, ref flattenptr);
            }
        }

        internal static int PrintBerArray(SafeBerHandle berElement, string format, IntPtr value, nuint _)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ber_printf(berElement, format, value);
            }
        }

        internal static int PrintByteArray(SafeBerHandle berElement, string format, HGlobalMemHandle value, uint length, nuint _)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ber_printf(berElement, format, value, length);
            }
        }

        internal static int PrintEmptyArgument(SafeBerHandle berElement, string format, nuint _)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ber_printf(berElement, format);
            }
        }

        internal static int PrintInt(SafeBerHandle berElement, string format, int value, nuint _)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ber_printf(berElement, format, value);
            }
        }

        internal static int PrintTag(SafeBerHandle berElement, string format, nuint tag)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ber_printf(berElement, format, (uint)tag);
            }
        }

        internal static int ScanNext(SafeBerHandle berElement, string format)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ber_scanf(berElement, format);
            }
        }

        internal static int ScanNextBitString(SafeBerHandle berElement, string format, ref IntPtr ptrResult, ref uint bitLength)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ber_scanf(berElement, format, ref ptrResult, ref bitLength);
            }
        }

        internal static int ScanNextInt(SafeBerHandle berElement, string format, ref int result)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ber_scanf(berElement, format, ref result);
            }
        }

        internal static int ScanNextPtr(SafeBerHandle berElement, string format, ref IntPtr value)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ber_scanf(berElement, format, ref value);
            }
        }

        internal static int ScanNextMultiByteArray(SafeBerHandle berElement, string format, ref IntPtr value)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Ldap.ber_scanf(berElement, format, ref value);
            }
        }

        internal static bool IsBerDecodeError(int errorCode) => errorCode != 0;
    }
}
