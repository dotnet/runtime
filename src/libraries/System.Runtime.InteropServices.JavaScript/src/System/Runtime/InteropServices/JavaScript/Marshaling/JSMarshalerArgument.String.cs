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
        public void ToManaged(out string? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }
            // SAFETY: To be audited
            unsafe
            {
                value = Marshal.PtrToStringUni(slot.Value.IntPtrValue, slot.Length);
                NativeMemory.Free((void*)slot.Value.IntPtrValue);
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
        public void ToJS(string? value)
        {
            if (value == null)
            {
                slot.Kind = MarshalerKind.None;
            }
            else
            {
                slot.Kind = MarshalerKind.String;
                // SAFETY: To be audited
                unsafe
                {
                    slot.Value.IntPtrValue = Marshal.StringToHGlobalUni(value); // alloc, JS side will free
                }
                slot.Length = value.Length;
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
        public void ToManaged(out string?[]? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }

            value = new string?[slot.Length];
            JSMarshalerArgument* payload;
            // SAFETY: To be audited
            unsafe
            {
                payload = (JSMarshalerArgument*)slot.Value.IntPtrValue;
            }
            for (int i = 0; i < slot.Length; i++)
            {
                string? val;
                // SAFETY: To be audited
                unsafe
                {
                    ref JSMarshalerArgument arg = ref payload[i];
                    arg.ToManaged(out val);
                }
                value[i] = val;
            }
            // SAFETY: To be audited
            unsafe
            {
                NativeMemory.Free((void*)slot.Value.IntPtrValue);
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
        public void ToJS(string?[] value)
        {
            if (value == null)
            {
                slot.Kind = MarshalerKind.None;
                return;
            }
            slot.Length = value.Length;
            int bytes = checked(value.Length * sizeof(JSMarshalerArgument));
            slot.Kind = MarshalerKind.Array;
            // SAFETY: To be audited
            unsafe
            {
                JSMarshalerArgument* payload = (JSMarshalerArgument*)NativeMemory.Alloc((nuint)bytes);
                Unsafe.InitBlock(payload, 0, (uint)bytes);
                for (int i = 0; i < slot.Length; i++)
                {
                    ref JSMarshalerArgument arg = ref payload[i];
                    string? val = value[i];
                    arg.ToJS(val);
                    value[i] = val;
                }
                slot.Value.IntPtrValue = (IntPtr)payload;
            }
            slot.ElementKind = MarshalerKind.String;
        }
    }
}
