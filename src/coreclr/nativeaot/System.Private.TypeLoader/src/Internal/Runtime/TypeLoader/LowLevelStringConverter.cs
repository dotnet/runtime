// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.


using System;
using System.Reflection.Runtime.General;

using Internal.Metadata.NativeFormat;
using Internal.Runtime.Augments;
using Internal.Runtime.TypeLoader;
using Internal.TypeSystem;

namespace System
{
    internal static class TypeLoaderFormattingHelpers
    {
        public static string ToStringInvariant(this int arg) => arg.LowLevelToString();
    }
}

namespace Internal.Runtime.TypeLoader
{
    /// <summary>
    /// Extension methods that provide low level ToString() equivalents for some of the core types.
    /// Calling regular ToString() on these types goes through a lot of the CultureInfo machinery
    /// which is not low level enough for the type loader purposes.
    /// </summary>
    internal static class LowLevelStringConverter
    {
        private const string HexDigits = "0123456789ABCDEF";

        private static string ToHexString(ulong value, int digits)
        {
            Span<char> buffer = stackalloc char[16];
            for (int i = digits - 1; i >= 0; i--)
            {
                buffer[i] = HexDigits[(int)(value & 0xF)];
                value >>= 4;
            }

            return new string(buffer.Slice(0, digits));
        }

        public static string LowLevelToString(this int arg) => ToHexString((uint)arg, 8);

        public static string LowLevelToString(this uint arg) => ToHexString(arg, 8);

        public static string LowLevelToString(this IntPtr arg) => ToHexString((ulong)arg, IntPtr.Size * 2);

        public static string LowLevelToString(this RuntimeTypeHandle rtth)
        {
            QTypeDefinition qTypeDefinition;
            MetadataReader reader;

            // Try to get the name from metadata
            if (TypeLoaderEnvironment.TryGetMetadataForNamedType(rtth, out qTypeDefinition))
            {
                reader = qTypeDefinition.NativeFormatReader;
                TypeDefinitionHandle typeDefHandle = qTypeDefinition.NativeFormatHandle;
                return typeDefHandle.GetFullName(reader);
            }

            // Fallback implementation when no metadata available
            return "MethodTable:0x" + LowLevelToString(rtth.ToIntPtr());
        }
    }
}
