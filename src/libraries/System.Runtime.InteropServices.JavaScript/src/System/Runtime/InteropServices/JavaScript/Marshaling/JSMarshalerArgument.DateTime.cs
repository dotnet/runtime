// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime.InteropServices.JavaScript
{
    public partial struct JSMarshalerArgument
    {
        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToManaged(out DateTimeOffset value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = default;
                return;
            }
            // SAFETY: To be audited
            unsafe
            {
                value = DateTimeOffset.FromUnixTimeMilliseconds((long)slot.Value.DoubleValue);
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToJS(DateTimeOffset value)
        {
            slot.Kind = MarshalerKind.DateTimeOffset;
            // SAFETY: To be audited
            unsafe
            {
                slot.Value.DoubleValue = (double)value.ToUnixTimeMilliseconds();
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToManaged(out DateTimeOffset? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }
            // SAFETY: To be audited
            unsafe
            {
                value = DateTimeOffset.FromUnixTimeMilliseconds((long)slot.Value.DoubleValue);
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToJS(DateTimeOffset? value)
        {
            if (value.HasValue)
            {
                slot.Kind = MarshalerKind.DateTimeOffset;
                // SAFETY: To be audited
                unsafe
                {
                    slot.Value.DoubleValue = value.Value.ToUnixTimeMilliseconds(); ;
                }
            }
            else
            {
                slot.Kind = MarshalerKind.None;
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToManaged(out DateTime value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = default;
                return;
            }
            // SAFETY: To be audited
            unsafe
            {
                value = DateTimeOffset.FromUnixTimeMilliseconds((long)slot.Value.DoubleValue).UtcDateTime;
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToJS(DateTime value)
        {
            slot.Kind = MarshalerKind.DateTime;
            // SAFETY: To be audited
            unsafe
            {
                slot.Value.DoubleValue = new DateTimeOffset(value.Ticks, TimeSpan.Zero).ToUnixTimeMilliseconds();
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToManaged(out DateTime? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }
            // SAFETY: To be audited
            unsafe
            {
                value = DateTimeOffset.FromUnixTimeMilliseconds((long)slot.Value.DoubleValue).UtcDateTime;
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToJS(DateTime? value)
        {
            if (value.HasValue)
            {
                slot.Kind = MarshalerKind.DateTime;
                // SAFETY: To be audited
                unsafe
                {
                    slot.Value.DoubleValue = new DateTimeOffset(value.Value.Ticks, TimeSpan.Zero).ToUnixTimeMilliseconds();
                }
            }
            else
            {
                slot.Kind = MarshalerKind.None;
            }
        }
    }
}
