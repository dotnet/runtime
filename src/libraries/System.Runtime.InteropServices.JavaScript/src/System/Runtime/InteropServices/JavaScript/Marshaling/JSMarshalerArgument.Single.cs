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
        public void ToManaged(out float value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = default;
                return;
            }
            // SAFETY: To be audited
            unsafe
            {
                value = slot.Value.SingleValue;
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
        public void ToJS(float value)
        {
            slot.Kind = MarshalerKind.Single;
            // SAFETY: To be audited
            unsafe
            {
                slot.Value.SingleValue = value;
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
        public void ToManaged(out float? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }
            // SAFETY: To be audited
            unsafe
            {
                value = slot.Value.SingleValue;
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
        public void ToJS(float? value)
        {
            if (value.HasValue)
            {
                slot.Kind = MarshalerKind.Single;
                // SAFETY: To be audited
                unsafe
                {
                    slot.Value.SingleValue = value.Value;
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
        public void ToManaged(out float[]? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }
            value = new float[slot.Length];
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
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToJS(float[] value)
        {
            if (value == null)
            {
                slot.Kind = MarshalerKind.None;
                return;
            }
            slot.Kind = MarshalerKind.Array;
            // SAFETY: To be audited
            unsafe
            {
                slot.Value.IntPtrValue = (IntPtr)NativeMemory.Alloc((nuint)value.Length, (nuint)sizeof(float));
                slot.Length = value.Length;
                slot.ElementKind = MarshalerKind.Single;
                Marshal.Copy(value, 0, slot.Value.IntPtrValue, slot.Length);
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
        // this only supports array round-trip
        public void ToManaged(out ArraySegment<float> value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = default;
                return;
            }
            float[]? array;
            int byteOffset;
            // SAFETY: To be audited
            unsafe
            {
                array = (float[])((GCHandle)slot.Value.GCHandle.Value).Target!;
                var refPtr = (IntPtr)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(array));
                byteOffset = (int)(slot.Value.IntPtrValue - (nint)refPtr);
            }
            value = new ArraySegment<float>(array, byteOffset / sizeof(float), slot.Length);
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
        public void ToJS(ArraySegment<float> value)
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
                slot.Value.IntPtrValue = refPtr + (value.Offset * sizeof(float));
            }
            slot.Length = value.Count;
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
        public void ToManaged(out Span<float> value)
        {
            // SAFETY: To be audited
            unsafe
            {
                value = new Span<float>((void*)slot.Value.IntPtrValue, slot.Length);
            }
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <remarks>caller is responsible for pinning.</remarks>
        /// <param name="value">The value to be marshaled.</param>
        public void ToJS(Span<float> value)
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
