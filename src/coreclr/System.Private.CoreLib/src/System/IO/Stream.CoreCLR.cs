// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.IO
{
    public abstract partial class Stream
    {
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "Stream_HasOverriddenSlow")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool HasOverriddenSlow(MethodTable* pMT, [MarshalAs(UnmanagedType.Bool)] bool isRead);

        private bool HasOverriddenBeginEndRead()
        {
            bool res;
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* pMT = RuntimeHelpers.GetMethodTable(this);
                res = pMT->AuxiliaryData->HasCheckedStreamOverride
                    ? pMT->AuxiliaryData->IsStreamOverriddenRead
                    : HasOverriddenReadSlow(pMT);
            }
            GC.KeepAlive(this);
            return res;

            [MethodImpl(MethodImplOptions.NoInlining)]
            static unsafe bool HasOverriddenReadSlow(MethodTable* pMT)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return HasOverriddenSlow(pMT, isRead: true);
                }
            }
        }

        private bool HasOverriddenBeginEndWrite()
        {
            bool res;
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* pMT = RuntimeHelpers.GetMethodTable(this);
                res = pMT->AuxiliaryData->HasCheckedStreamOverride
                    ? pMT->AuxiliaryData->IsStreamOverriddenWrite
                    : HasOverriddenWriteSlow(pMT);
            }
            GC.KeepAlive(this);
            return res;

            [MethodImpl(MethodImplOptions.NoInlining)]
            static unsafe bool HasOverriddenWriteSlow(MethodTable* pMT)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return HasOverriddenSlow(pMT, isRead: false);
                }
            }
        }
    }
}
