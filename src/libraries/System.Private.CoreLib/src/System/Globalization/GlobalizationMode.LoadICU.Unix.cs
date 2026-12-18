// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Globalization
{
    internal static partial class GlobalizationMode
    {
        private static int LoadICU()
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Globalization.LoadICU();
            }
        }
    }
}
