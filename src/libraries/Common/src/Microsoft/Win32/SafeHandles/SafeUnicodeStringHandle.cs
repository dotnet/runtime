// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Microsoft.Win32.SafeHandles
{
    /// <summary>
    ///     Holds a managed string marshaled as a LPCWSTR.
    /// </summary>
    internal sealed class SafeUnicodeStringHandle : SafeHandle
    {
        /// <summary>
        ///     Marshal a String to a native LPCWSTR. It is permitted to pass "null" for the string.
        /// </summary>
        public SafeUnicodeStringHandle(string s)
            : base(IntPtr.Zero, ownsHandle: true)
        {
            handle = Marshal.StringToHGlobalUni(s);
        }

        public SafeUnicodeStringHandle(ReadOnlySpan<char> s)
            : base(IntPtr.Zero, ownsHandle: true)
        {
            // If s contains a null ref then the span represents the null string,
            // and handle should be IntPtr.Zero to match Marshal.StringToHGlobalUni.
            //
            // Since that was already done in the base ctor call, we only need to do
            // work when s does not contain a null ref.
            // SAFETY: To be audited
            unsafe
            {
                if (!Unsafe.IsNullRef(ref MemoryMarshal.GetReference(s)))
                {
                    int cch = checked(s.Length + 1);
                    int cb = checked(cch * sizeof(char));
                    handle = Marshal.AllocHGlobal(cb);

                    Span<char> dest = new Span<char>(handle.ToPointer(), cch);
                    s.CopyTo(dest);
                    dest[s.Length] = (char)0;
                }
            }
        }

        public sealed override bool IsInvalid
        {
            get
            {
                return handle == IntPtr.Zero;
            }
        }

        protected sealed override bool ReleaseHandle()
        {
            // SAFETY: To be audited
            unsafe
            {
                Marshal.FreeHGlobal(handle);
            }
            return true;
        }
    }
}
