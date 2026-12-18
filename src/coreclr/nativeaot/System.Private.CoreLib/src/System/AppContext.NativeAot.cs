// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Text;

namespace System
{
    public static partial class AppContext
    {
        // Reading these slots must not trigger AppContext's static constructor.
        private static class ExceptionCallbacks
        {
            internal static volatile unsafe delegate*<object, void> s_firstChanceException;
            internal static volatile unsafe delegate*<object, void> s_unhandledException;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe uint GetKnobValues(out byte** keyArray, out byte** valueArray);

        private static Dictionary<string, object?> InitializeDataStore()
        {
            byte** keys;
            byte** values;
            uint count;
            // SAFETY: To be audited
            unsafe
            {
                count = GetKnobValues(out keys, out values);
            }

            var dataStore = new Dictionary<string, object?>((int)count);
            for (int i = 0; i < count; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    dataStore.Add(
                        Encoding.UTF8.GetString(keys[i], string.strlen(keys[i])),
                        Encoding.UTF8.GetString(values[i], string.strlen(values[i])));
                }
            }

            return dataStore;
        }

        static partial void SetFirstChanceExceptionHandler()
        {
            // SAFETY: To be audited
            unsafe
            {
                ExceptionCallbacks.s_firstChanceException = &Callback;
            }

            static void Callback(object e) => OnFirstChanceException((Exception)e);
        }

        static partial void SetUnhandledExceptionHandler()
        {
            // SAFETY: To be audited
            unsafe
            {
                ExceptionCallbacks.s_unhandledException = &OnUnhandledExceptionCore;
            }
        }

        [RuntimeExport("OnFirstChanceException")]
        internal static void OnFirstChanceException(object e)
        {
            delegate*<object, void> callback;
            // SAFETY: To be audited
            unsafe
            {
                callback = ExceptionCallbacks.s_firstChanceException;
            }
            if (callback != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    callback(e);
                }
            }
        }

        [RuntimeExport("OnUnhandledException")]
        internal static void OnUnhandledException(object e)
        {
            RuntimeExceptionHelpers.SerializeCrashInfo(RhFailFastReason.UnhandledException, (e as Exception)?.Message, e as Exception);

            delegate*<object, void> callback;
            // SAFETY: To be audited
            unsafe
            {
                callback = ExceptionCallbacks.s_unhandledException;
            }
            if (callback != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    callback(e);
                }
            }
        }
    }
}
