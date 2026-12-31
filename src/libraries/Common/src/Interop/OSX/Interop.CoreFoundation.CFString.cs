// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class CoreFoundation
    {
        /// <summary>
        /// Returns the interior pointer of the cfString if it has the specified encoding.
        /// If it has the wrong encoding, or if the interior pointer isn't being shared for some reason, returns NULL
        /// </summary>
        [LibraryImport(Libraries.CoreFoundationLibrary)]
        private static unsafe partial byte* CFStringGetCStringPtr(
            SafeCFStringHandle cfString,
            CFStringBuiltInEncodings encoding);

        [LibraryImport(Libraries.CoreFoundationLibrary)]
        private static unsafe partial SafeCFDataHandle CFStringCreateExternalRepresentation(
            IntPtr alloc,
            SafeCFStringHandle theString,
            CFStringBuiltInEncodings encoding,
            byte lossByte);

        internal static string CFStringToString(SafeCFStringHandle cfString)
        {
            Debug.Assert(cfString != null);
            Debug.Assert(!cfString.IsInvalid);
            Debug.Assert(!cfString.IsClosed);

            // If the string is already stored internally as UTF-8 we can (usually)
            // get the raw pointer to the data blob, then we can Marshal in the string
            // via pointer semantics, avoiding a copy.

            SafeCFDataHandle cfData;
            // SAFETY: To be audited
            unsafe
            {
                byte* interiorPointer = CFStringGetCStringPtr(
                    cfString,
                    CFStringBuiltInEncodings.kCFStringEncodingUTF8);

                if (interiorPointer != null)
                {
                    return Utf8StringMarshaller.ConvertToManaged(interiorPointer)!;
                }
                cfData = CFStringCreateExternalRepresentation(
                    IntPtr.Zero,
                    cfString,
                    CFStringBuiltInEncodings.kCFStringEncodingUTF8,
                    0);
            }

            using (cfData)
            {
                bool addedRef = false;

                try
                {
                    cfData.DangerousAddRef(ref addedRef);

                    // SAFETY: To be audited
                    unsafe
                    {
                        // Note that CFDataGetLength(cfData).ToInt32() will throw on
                        // too large of an input. Since a >2GB string is pretty unlikely,
                        // that's considered a good thing here.
                        return Encoding.UTF8.GetString(
                            CFDataGetBytePtr(cfData),
                            CFDataGetLength(cfData).ToInt32());
                    }
                }
                finally
                {
                    if (addedRef)
                    {
                        cfData.DangerousRelease();
                    }
                }
            }
        }
    }
}

namespace Microsoft.Win32.SafeHandles
{
    internal sealed class SafeCFStringHandle : SafeHandle
    {
        public SafeCFStringHandle()
            : base(IntPtr.Zero, ownsHandle: true)
        {
        }

        internal SafeCFStringHandle(IntPtr handle, bool ownsHandle)
            : base(handle, ownsHandle)
        {
        }

        protected override bool ReleaseHandle()
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.CoreFoundation.CFRelease(handle);
            }
            SetHandle(IntPtr.Zero);
            return true;
        }

        public override bool IsInvalid => handle == IntPtr.Zero;
    }
}
