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
        public void ToManaged(out int value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = default;
                return;
            }
            value = slot.Value.Int32Value;
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToJS(int value)
        {
            slot.Kind = MarshalerKind.Int32;
            slot.Value.Int32Value = value;
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToManaged(out int? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }
            value = slot.Value.Int32Value;
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToJS(int? value)
        {
            if (value.HasValue)
            {
                slot.Kind = MarshalerKind.Int32;
                slot.Value.Int32Value = value.Value;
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
        public unsafe void ToManaged(out int[]? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }
            value = new int[slot.Length];
            Marshal.Copy(slot.Value.IntPtrValue, value, 0, slot.Length);
            NativeMemory.Free((void*)slot.Value.IntPtrValue);
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
        public unsafe void ToJS(int[]? value)
        {
            if (value == null)
            {
                slot.Kind = MarshalerKind.None;
                return;
            }
            slot.Kind = MarshalerKind.Array;
            slot.Value.IntPtrValue = (IntPtr)NativeMemory.Alloc((nuint)value.Length, (nuint)sizeof(int));
            slot.Length = value.Length;
            slot.ElementKind = MarshalerKind.Int32;
            Marshal.Copy(value, 0, slot.Value.IntPtrValue, slot.Length);
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
        // this only supports array round-trip
        public unsafe void ToManaged(out ArraySegment<int> value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = default;
                return;
            }
            var array = (int[])((GCHandle)slot.Value.GCHandle.Value).Target!;
            var refPtr = (IntPtr)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(array));
            int byteOffset = (int)(slot.Value.IntPtrValue - (nint)refPtr);
            value = new ArraySegment<int>(array, byteOffset / sizeof(int), slot.Length);
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
        public unsafe void ToJS(ArraySegment<int> value)
        {
            if (value.Array == null)
            {
                slot.Kind = MarshalerKind.None;
                return;
            }
            var ctx = ToJSContext;
            slot.Kind = MarshalerKind.ArraySegment;
            slot.Value.GCHandle.Value = ctx.GetJSOwnedObjectGCHandle(value.Array, GCHandleType.Pinned);
            var refPtr = (IntPtr)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(value.Array));
            slot.Value.IntPtrValue = refPtr + (value.Offset * sizeof(int));
            slot.Length = value.Count;
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
        public unsafe void ToManaged(out Span<int> value)
        {
            value = new Span<int>((void*)slot.Value.IntPtrValue, slot.Length);
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <remarks>caller is responsible for pinning.</remarks>
        /// <param name="value">The value to be marshaled.</param>
        public unsafe void ToJS(Span<int> value)
        {
            slot.Length = value.Length;
            slot.Value.IntPtrValue = (IntPtr)Unsafe.AsPointer(ref value.GetPinnableReference());
            slot.Kind = MarshalerKind.Span;
        }
    }
}
