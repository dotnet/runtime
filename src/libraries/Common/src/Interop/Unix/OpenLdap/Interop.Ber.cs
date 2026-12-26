// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.DirectoryServices.Protocols;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Ldap
    {
        public const int ber_default_successful_return_code = 0;
        private const int LBER_BV_NOTERM = 0x02;

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_alloc_t")]
        public static unsafe partial IntPtr ber_alloc(int option);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_init")]
        public static unsafe partial IntPtr ber_init(BerVal value);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_free")]
        public static unsafe partial IntPtr ber_free(IntPtr berelement, int option);

        public static int ber_printf_emptyarg(SafeBerHandle berElement, string format, nuint tag)
        {
            if (format == "{")
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ber_start_seq(berElement, tag);
                }
            }
            else if (format == "}")
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ber_put_seq(berElement, tag);
                }
            }
            else if (format == "[")
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ber_start_set(berElement, tag);
                }
            }
            else if (format == "]")
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ber_put_set(berElement, tag);
                }
            }
            else
            {
                Debug.Assert(format == "n");
                // SAFETY: To be audited
                unsafe
                {
                    return ber_put_null(berElement, tag);
                }
            }
        }

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_start_seq")]
        public static unsafe partial int ber_start_seq(SafeBerHandle berElement, nuint tag);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_start_set")]
        public static unsafe partial int ber_start_set(SafeBerHandle berElement, nuint tag);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_put_seq")]
        public static unsafe partial int ber_put_seq(SafeBerHandle berElement, nuint tag);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_put_set")]
        public static unsafe partial int ber_put_set(SafeBerHandle berElement, nuint tag);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_put_null")]
        public static unsafe partial int ber_put_null(SafeBerHandle berElement, nuint tag);

        public static int ber_printf_int(SafeBerHandle berElement, string format, int value, nuint tag)
        {
            if (format == "i")
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ber_put_int(berElement, value, tag);
                }
            }
            else if (format == "e")
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ber_put_enum(berElement, value, tag);
                }
            }
            else
            {
                Debug.Assert(format == "b");
                // SAFETY: To be audited
                unsafe
                {
                    return ber_put_boolean(berElement, value, tag);
                }
            }
        }

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_put_int")]
        public static unsafe partial int ber_put_int(SafeBerHandle berElement, int value, nuint tag);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_put_enum")]
        public static unsafe partial int ber_put_enum(SafeBerHandle berElement, int value, nuint tag);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_put_boolean")]
        public static unsafe partial int ber_put_boolean(SafeBerHandle berElement, int value, nuint tag);

        public static int ber_printf_bytearray(SafeBerHandle berElement, string format, HGlobalMemHandle value, nuint length, nuint tag)
        {
            if (format == "o")
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ber_put_ostring(berElement, value, length, tag);
                }
            }
            else if (format == "s")
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ber_put_string(berElement, value, tag);
                }
            }
            else
            {
                Debug.Assert(format == "X");
                // SAFETY: To be audited
                unsafe
                {
                    return ber_put_bitstring(berElement, value, length, tag);
                }
            }
        }

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_put_ostring")]
        private static unsafe partial int ber_put_ostring(SafeBerHandle berElement, HGlobalMemHandle value, nuint length, nuint tag);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_put_string")]
        private static unsafe partial int ber_put_string(SafeBerHandle berElement, HGlobalMemHandle value, nuint tag);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_put_bitstring")]
        private static unsafe partial int ber_put_bitstring(SafeBerHandle berElement, HGlobalMemHandle value, nuint length, nuint tag);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_flatten")]
        public static unsafe partial int ber_flatten(SafeBerHandle berElement, ref IntPtr value);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_bvfree")]
        public static unsafe partial int ber_bvfree(IntPtr value);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_bvecfree")]
        public static unsafe partial int ber_bvecfree(IntPtr value);

        public static int ber_scanf_emptyarg(SafeBerHandle berElement, string format)
        {
            Debug.Assert(format == "{" || format == "}" || format == "[" || format == "]" || format == "n" || format == "x");
            if (format == "{" || format == "[")
            {
                nuint len = 0;
                // SAFETY: To be audited
                unsafe
                {
                    return ber_skip_tag(berElement, ref len);
                }
            }
            else if (format == "]" || format == "}")
            {
                return ber_default_successful_return_code;
            }
            else if (format == "n")
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ber_get_null(berElement);
                }
            }
            else
            {
                Debug.Assert(format == "x");
                // SAFETY: To be audited
                unsafe
                {
                    return ber_get_stringbv(berElement, new BerVal(), LBER_BV_NOTERM);
                }
            }
        }

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_skip_tag")]
        private static unsafe partial int ber_skip_tag(SafeBerHandle berElement, ref nuint len);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_get_stringbv")]
        private static unsafe partial int ber_get_stringbv(SafeBerHandle berElement, BerVal value, int options);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_get_null")]
        private static unsafe partial int ber_get_null(SafeBerHandle berElement);

        public static int ber_scanf_int(SafeBerHandle berElement, string format, ref int value)
        {
            if (format == "i")
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ber_get_int(berElement, ref value);
                }
            }
            else if (format == "e")
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ber_get_enum(berElement, ref value);
                }
            }
            else
            {
                Debug.Assert(format == "b");
                // SAFETY: To be audited
                unsafe
                {
                    return ber_get_boolean(berElement, ref value);
                }
            }
        }

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_get_int")]
        private static unsafe partial int ber_get_int(SafeBerHandle berElement, ref int value);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_get_enum")]
        private static unsafe partial int ber_get_enum(SafeBerHandle berElement, ref int value);

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_get_boolean")]
        private static unsafe partial int ber_get_boolean(SafeBerHandle berElement, ref int value);

        public static int ber_scanf_bitstring(SafeBerHandle berElement, string format, ref IntPtr value, ref uint bitLength)
        {
            Debug.Assert(format == "B");
            nuint bitLengthAsNuint = 0;
            int res;
            // SAFETY: To be audited
            unsafe
            {
                res = ber_get_stringb(berElement, ref value, ref bitLengthAsNuint);
            }
            bitLength = (uint)bitLengthAsNuint;
            return res;
        }

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_get_stringb")]
        private static unsafe partial int ber_get_stringb(SafeBerHandle berElement, ref IntPtr value, ref nuint bitLength);

        public static int ber_scanf_ptr(SafeBerHandle berElement, string format, ref IntPtr value)
        {
            Debug.Assert(format == "O");
            // SAFETY: To be audited
            unsafe
            {
                return ber_get_stringal(berElement, ref value);
            }
        }

        [LibraryImport(Libraries.OpenLdap, EntryPoint = "ber_get_stringal")]
        private static unsafe partial int ber_get_stringal(SafeBerHandle berElement, ref IntPtr value);

#pragma warning disable IDE0060
        public static int ber_printf_berarray(SafeBerHandle berElement, string format, IntPtr value, nuint tag)
        {
            Debug.Assert(format == "v" || format == "V");
            // V and v are not supported on Unix yet.
            return -1;
        }

        public static int ber_scanf_multibytearray(SafeBerHandle berElement, string format, ref IntPtr value)
        {
            Debug.Assert(format == "v" || format == "V");
            // V and v are not supported on Unix yet.
            return -1;
        }
#pragma warning restore IDE0060
    }
}
