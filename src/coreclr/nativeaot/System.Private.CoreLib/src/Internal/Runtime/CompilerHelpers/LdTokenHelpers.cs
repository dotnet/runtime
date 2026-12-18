// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

namespace Internal.Runtime.CompilerHelpers
{
    /// <summary>
    /// These methods are used to implement ldtoken instruction.
    /// </summary>
    internal static class LdTokenHelpers
    {
        private static RuntimeMethodHandle GetRuntimeMethodHandle(IntPtr pHandleSignature)
        {
            RuntimeMethodHandle returnValue;
            // SAFETY: To be audited
            unsafe
            {
                *(IntPtr*)&returnValue = pHandleSignature;
            }
            return returnValue;
        }

        private static RuntimeFieldHandle GetRuntimeFieldHandle(IntPtr pHandleSignature)
        {
            RuntimeFieldHandle returnValue;
            // SAFETY: To be audited
            unsafe
            {
                *(IntPtr*)&returnValue = pHandleSignature;
            }
            return returnValue;
        }
    }
}
