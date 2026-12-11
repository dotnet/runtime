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
        public unsafe void ToManaged(out string? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }
#if ENABLE_JS_INTEROP_BY_VALUE
            value = Marshal.PtrToStringUni(slot.Value.IntPtrValue, slot.Length);
            NativeMemory.Free((void*)slot.Value.IntPtrValue);
#else
            fixed (void* argAsRoot = &slot.Value.IntPtrValue)
            {
                value = Unsafe.AsRef<string>(argAsRoot);
            }
#endif
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public unsafe void ToJS(string? value)
        {
            if (value == null)
            {
                slot.Kind = MarshalerKind.None;
            }
            else
            {
                slot.Kind = MarshalerKind.String;
#if ENABLE_JS_INTEROP_BY_VALUE
                slot.Value.IntPtrValue = Marshal.StringToHGlobalUni(value); // alloc, JS side will free
                slot.Length = value.Length;
#else
                // here we treat JSMarshalerArgument.IntPtrValue as root, because it's allocated on stack
                // or we register the buffer with JSFunctionBinding._RegisterGCRoot
                // We assume that GC would keep updating on GC move
                // On JS side we wrap it with WasmExternalRoot
                fixed (IntPtr* argAsRoot = &slot.Value.IntPtrValue)
                {
                    string cpy = value;
                    var currentRoot = (IntPtr*)Unsafe.AsPointer(ref cpy);
                    argAsRoot[0] = currentRoot[0];
                }
#endif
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
        public unsafe void ToManaged(out string?[]? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }

            value = new string?[slot.Length];
            JSMarshalerArgument* payload = (JSMarshalerArgument*)slot.Value.IntPtrValue;
            for (int i = 0; i < slot.Length; i++)
            {
                ref JSMarshalerArgument arg = ref payload[i];
                string? val;
                arg.ToManaged(out val);
                value[i] = val;
            }
#if !ENABLE_JS_INTEROP_BY_VALUE
            Interop.Runtime.DeregisterGCRoot(slot.Value.IntPtrValue);
#endif
            NativeMemory.Free((void*)slot.Value.IntPtrValue);
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public unsafe void ToJS(string?[] value)
        {
            if (value == null)
            {
                slot.Kind = MarshalerKind.None;
                return;
            }
            slot.Length = value.Length;
            int bytes = checked(value.Length * sizeof(JSMarshalerArgument));
            slot.Kind = MarshalerKind.Array;
            JSMarshalerArgument* payload = (JSMarshalerArgument*)NativeMemory.Alloc((nuint)bytes);
            Unsafe.InitBlock(payload, 0, (uint)bytes);
#if !ENABLE_JS_INTEROP_BY_VALUE
            Interop.Runtime.RegisterGCRoot(payload, bytes, IntPtr.Zero);
#endif
            for (int i = 0; i < slot.Length; i++)
            {
                ref JSMarshalerArgument arg = ref payload[i];
                string? val = value[i];
                arg.ToJS(val);
                value[i] = val;
            }
            slot.Value.IntPtrValue = (IntPtr)payload;
            slot.ElementKind = MarshalerKind.String;
        }
    }
}
