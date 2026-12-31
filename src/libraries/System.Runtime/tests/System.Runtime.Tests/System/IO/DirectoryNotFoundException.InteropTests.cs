// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using Xunit;
using System.Tests;

namespace System.IO.Tests
{
    public static class DirectoryNotFoundExceptionInteropTests
    {
        [Theory]
        [InlineData(HResults.COR_E_DIRECTORYNOTFOUND)]
        [InlineData(HResults.STG_E_PATHNOTFOUND)]
        [InlineData(HResults.CTL_E_PATHNOTFOUND)]
        public static void From_HR(int hr)
        {
            DirectoryNotFoundException exception;
            // SAFETY: To be audited
            unsafe
            {
                exception = Assert.IsAssignableFrom<DirectoryNotFoundException>(Marshal.GetExceptionForHR(hr, new IntPtr(-1)));
            }

            // Don't validate the message.  Currently .NET Native does not produce HR-specific messages
            ExceptionHelpers.ValidateExceptionProperties(exception, hResult: hr, validateMessage: false);
        }
    }
}
