// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security;
using Xunit;

namespace System.Runtime.InteropServices.Tests
{
    public class ZeroFreeGlobalAllocUnicodeTests
    {
        [Fact]
        public void ZeroFreeGlobalAllocUnicode_ValidPointer_Success()
        {
            using (SecureString secureString = ToSecureString("hello"))
            {
                IntPtr ptr = Marshal.SecureStringToGlobalAllocUnicode(secureString);
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.ZeroFreeGlobalAllocUnicode(ptr);
                }
            }
        }

        [Fact]
        public void ZeroFreeGlobalAllocUnicode_Zero_Nop()
        {
            // SAFETY: To be audited
            unsafe
            {
                Marshal.ZeroFreeGlobalAllocUnicode(IntPtr.Zero);
            }
        }

        private static SecureString ToSecureString(string data)
        {
            var str = new SecureString();
            foreach (char c in data)
            {
                str.AppendChar(c);
            }
            str.MakeReadOnly();
            return str;
        }
    }
}
