// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace System.Reflection
{
    /// <summary>
    /// Provides a set of helper methods for calling instance methods using calli.
    /// This is necessary since C# function pointers currently do not support instance methods.
    /// </summary>
    internal static class InstanceCalliHelper
    {
        // Zero parameter methods such as property getters:

        [Intrinsic]
        internal static unsafe bool Call(delegate*<object, bool> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe byte Call(delegate*<object, byte> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe char Call(delegate*<object, char> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe DateTime Call(delegate*<object, DateTime> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe DateTimeOffset Call(delegate*<object, DateTimeOffset> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe decimal Call(delegate*<object, decimal> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe double Call(delegate*<object, double> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe float Call(delegate*<object, float> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe Guid Call(delegate*<object, Guid> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe short Call(delegate*<object, short> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe int Call(delegate*<object, int> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe long Call(delegate*<object, long> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe nint Call(delegate*<object, nint> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe nuint Call(delegate*<object, nuint> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe object? Call(delegate*<object, object?> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe sbyte Call(delegate*<object, sbyte> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe ushort Call(delegate*<object, ushort> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe uint Call(delegate*<object, uint> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe ulong Call(delegate*<object, ulong> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, void> fn, object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o);
            }
        }

        // One parameter methods with no return such as property setters:

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, bool, void> fn, object o, bool arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, byte, void> fn, object o, byte arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, char, void> fn, object o, char arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, DateTime, void> fn, object o, DateTime arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, DateTimeOffset, void> fn, object o, DateTimeOffset arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, decimal, void> fn, object o, decimal arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, double, void> fn, object o, double arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, float, void> fn, object o, float arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, Guid, void> fn, object o, Guid arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, short, void> fn, object o, short arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, int, void> fn, object o, int arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, long, void> fn, object o, long arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, nint, void> fn, object o, nint arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, nuint, void> fn, object o, nuint arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, void> fn, object o, object? arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, sbyte, void> fn, object o, sbyte arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, ushort, void> fn, object o, ushort arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, uint, void> fn, object o, uint arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, ulong, void> fn, object o, ulong arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        // Other methods:

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, object?, void> fn, object o, object? arg1, object? arg2)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, object?, object?, void> fn, object o, object? arg1, object? arg2, object? arg3)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2, arg3);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, object?, object?, object?, void> fn, object o, object? arg1, object? arg2, object? arg3, object? arg4)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2, arg3, arg4);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, object?, object?, object?, object?, void> fn, object o, object? arg1, object? arg2, object? arg3, object? arg4, object? arg5)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2, arg3, arg4, arg5);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, object?, object?, object?, object?, object?, void> fn, object o, object? arg1, object? arg2, object? arg3, object? arg4, object? arg5, object? arg6)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2, arg3, arg4, arg5, arg6);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, object?, object?, object?, object?, object?, object?, void> fn, object o, object? arg1, object? arg2, object? arg3, object? arg4, object? arg5, object? arg6, object? arg7)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2, arg3, arg4, arg5, arg6, arg7);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, object?, object?, object?, object?, object?, object?, object?, void> fn, object o, object? arg1, object? arg2, object? arg3, object? arg4, object? arg5, object? arg6, object? arg7, object? arg8)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8);
            }
        }

        [Intrinsic]
        internal static unsafe object? Call(delegate*<object, object?, object?> fn, object o, object? arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe object? Call(delegate*<object, object?, object?, object?> fn, object o, object? arg1, object? arg2)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o, arg1, arg2);
            }
        }

        [Intrinsic]
        internal static unsafe object? Call(delegate*<object, object?, object?, object?, object?> fn, object o, object? arg1, object? arg2, object? arg3)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o, arg1, arg2, arg3);
            }
        }

        [Intrinsic]
        internal static unsafe object? Call(delegate*<object, object?, object?, object?, object?, object?> fn, object o, object? arg1, object? arg2, object? arg3, object? arg4)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o, arg1, arg2, arg3, arg4);
            }
        }

        [Intrinsic]
        internal static unsafe int Call(delegate*<object, object?, object?, int> fn, object o, object? arg1, object? arg2)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fn(o, arg1, arg2);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, int, int, void> fn, object o, int arg1, int arg2)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, long, long, void> fn, object o, long arg1, long arg2)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, int, void> fn, object o, object? arg1, int arg2)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, int, object?, object?, void> fn, object o, object? arg1, int arg2, object? arg3, object? arg4)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2, arg3, arg4);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, object?, bool, object?, void> fn, object o, object? arg1, object? arg2, bool arg3, object? arg4)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2, arg3, arg4);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, object?, object?, object?, bool, object?, void> fn, object o, object? arg1, object? arg2, object? arg3, bool arg4, object? arg5)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2, arg3, arg4, arg5);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, float, float, float, int, void> fn, object o, float arg1, float arg2, float arg3, int arg4)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2, arg3, arg4);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, IEnumerable<object>?, void> fn, object o, IEnumerable<object>? arg1)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1);
            }
        }

        [Intrinsic]
        internal static unsafe void Call(delegate*<object, IEnumerable<object>?, IEnumerable<object>?, void> fn, object o, IEnumerable<object>? arg1, IEnumerable<object>? arg2)
        {
            // SAFETY: To be audited
            unsafe
            {
                fn(o, arg1, arg2);
            }
        }
    }
}
