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
        public void ToManaged(out byte value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = default;
                return;
            }
            // SAFETY: To be audited
            unsafe
            {
                value = slot.Value.ByteValue;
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
        public void ToJS(byte value)
        {
            slot.Kind = MarshalerKind.Byte;
            // SAFETY: To be audited
            unsafe
            {
                slot.Value.ByteValue = value;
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
        public void ToManaged(out byte? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }
            // SAFETY: To be audited
            unsafe
            {
                value = slot.Value.ByteValue;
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
        public void ToJS(byte? value)
        {
            if (value.HasValue)
            {
                slot.Kind = MarshalerKind.Byte;
                // SAFETY: To be audited
                unsafe
                {
                    slot.Value.ByteValue = value.Value;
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
        public void ToManaged(out byte[]? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }
            value = new byte[slot.Length];
            // SAFETY: To be audited
            unsafe
            {
                Marshal.Copy(slot.Value.IntPtrValue, value, 0, slot.Length);
                NativeMemory.Free((void*)slot.Value.IntPtrValue);
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
        public void ToJS(byte[]? value)
        {
            if (value == null)
            {
                slot.Kind = MarshalerKind.None;
                return;
            }
            slot.Length = value.Length;
            slot.Kind = MarshalerKind.Array;
            // SAFETY: To be audited
            unsafe
            {
                slot.Value.IntPtrValue = (IntPtr)NativeMemory.Alloc((nuint)value.Length, (nuint)sizeof(byte));
                slot.ElementKind = MarshalerKind.Byte;
                Marshal.Copy(value, 0, slot.Value.IntPtrValue, slot.Length);
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
        // this only supports array round-trip, there is no way how to create ArraySegment in JS
        public void ToManaged(out ArraySegment<byte> value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = default;
                return;
            }
            byte[]? array;
            int byteOffset;
            // SAFETY: To be audited
            unsafe
            {
                array = (byte[])((GCHandle)slot.Value.GCHandle.Value).Target!;
                var refPtr = (IntPtr)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(array));
                byteOffset = (int)(slot.Value.IntPtrValue - (nint)refPtr);
            }
            value = new ArraySegment<byte>(array, byteOffset, slot.Length);
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
        public void ToJS(ArraySegment<byte> value)
        {
            if (value.Array == null)
            {
                slot.Kind = MarshalerKind.None;
                return;
            }
            slot.Kind = MarshalerKind.ArraySegment;
            var ctx = ToJSContext;
            // SAFETY: To be audited
            unsafe
            {
                slot.Value.GCHandle.Value = ctx.GetJSOwnedObjectGCHandle(value.Array, GCHandleType.Pinned);
                var refPtr = (IntPtr)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(value.Array));
                slot.Value.IntPtrValue = refPtr + value.Offset;
            }
            slot.Length = value.Count;
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
        public void ToManaged(out Span<byte> value)
        {
            // SAFETY: To be audited
            unsafe
            {
                value = new Span<byte>((void*)slot.Value.IntPtrValue, slot.Length);
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <remarks>caller is responsible for pinning.</remarks>
        /// <param name="value">The value to be marshaled.</param>
        public void ToJS(Span<byte> value)
        {
            slot.Length = value.Length;
            // SAFETY: To be audited
            unsafe
            {
                slot.Value.IntPtrValue = (IntPtr)Unsafe.AsPointer(ref value.GetPinnableReference());
            }
            slot.Kind = MarshalerKind.Span;
        }
    }
}
