// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

using Internal.Runtime;
using Internal.Runtime.Augments;
using Internal.Runtime.CompilerHelpers;

namespace System.Runtime.InteropServices
{
    public static partial class Marshal
    {
        internal static int SizeOfHelper(RuntimeType t, bool throwIfNotMarshalable)
        {
            Debug.Assert(throwIfNotMarshalable);

            if (t.IsPointer || t.IsFunctionPointer)
                return IntPtr.Size;

            if (t.IsByRef || t.IsArray || t.ContainsGenericParameters)
                throw new ArgumentException(SR.Format(SR.Arg_CannotMarshal, t));

            return RuntimeInteropData.GetStructUnsafeStructSize(t.TypeHandle);
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public static IntPtr OffsetOf(Type t, string fieldName)
        {
            ArgumentNullException.ThrowIfNull(t);

            if (string.IsNullOrEmpty(fieldName))
                throw new ArgumentNullException(nameof(fieldName));

            // COMPAT: CoreCLR would allow a non-runtime type as long as has a runtime field.
            // We need a runtime type because we don't reflection-locate the field.
            if (t is not RuntimeType)
            {
                throw new ArgumentException(SR.Argument_MustBeRuntimeFieldInfo, nameof(fieldName));
            }

            // SAFETY: To be audited
            unsafe
            {
                if (t.TypeHandle.ToMethodTable()->IsGenericTypeDefinition)
                    throw new ArgumentException(SR.Argument_NeedNonGenericType, nameof(t));
            }

            return new IntPtr(RuntimeInteropData.GetStructFieldOffset(t.TypeHandle, fieldName));
        }

        private static void PtrToStructureHelper(IntPtr ptr, object structure, bool allowValueClasses)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (!allowValueClasses && structure.GetMethodTable()->IsValueType)
                {
                    throw new ArgumentException(SR.Argument_StructMustNotBeValueClass, nameof(structure));
                }
            }

            PtrToStructureImpl(ptr, structure);
        }

        internal static void PtrToStructureImpl(IntPtr ptr, object structure)
        {
            MethodTable* structureMT;
            RuntimeTypeHandle structureTypeHandle;
            // SAFETY: To be audited
            unsafe
            {
                structureMT = structure.GetMethodTable();
                structureTypeHandle = new RuntimeTypeHandle(structureMT);
            }

            IntPtr unmarshalStub = RuntimeInteropData.GetStructUnmarshalStub(structureTypeHandle);
            if (unmarshalStub != IntPtr.Zero)
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (structureMT->IsValueType)
                    {
                        ((delegate*<ref byte, ref byte, void>)unmarshalStub)(ref *(byte*)ptr, ref structure.GetRawData());
                    }
                    else
                    {
                        ((delegate*<ref byte, object, void>)unmarshalStub)(ref *(byte*)ptr, structure);
                    }
                }
            }
            else
            {
                nuint size = (nuint)RuntimeInteropData.GetStructUnsafeStructSize(structureTypeHandle);

                // SAFETY: To be audited
                unsafe
                {
                    SpanHelpers.Memmove(ref structure.GetRawData(), ref *(byte*)ptr, size);
                }
            }
        }

        [RequiresDynamicCode("Marshalling code for the object might not be available. Use the DestroyStructure<T> overload instead.")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void DestroyStructure(IntPtr ptr, Type structuretype)
        {
            ArgumentNullException.ThrowIfNull(ptr);
            ArgumentNullException.ThrowIfNull(structuretype);

            RuntimeTypeHandle structureTypeHandle = structuretype.TypeHandle;

            // SAFETY: To be audited
            unsafe
            {
                if (structureTypeHandle.ToMethodTable()->IsGeneric)
                    throw new ArgumentException(SR.Argument_NeedNonGenericType, nameof(structuretype));
            }

            // SAFETY: To be audited
            unsafe
            {
                if (structureTypeHandle.ToMethodTable()->IsEnum ||
                    structureTypeHandle.ToMethodTable()->IsInterface ||
                    RuntimeImports.AreTypesAssignable(MethodTable.Of<Delegate>(), structureTypeHandle.ToMethodTable()))
                {
                    throw new ArgumentException(SR.Format(SR.Argument_MustHaveLayoutOrBeBlittable, structuretype));
                }
            }

            IntPtr destroyStructureStub = RuntimeInteropData.GetDestroyStructureStub(structureTypeHandle);
            // DestroyStructureStub == IntPtr.Zero means its fields don't need to be destroyed
            if (destroyStructureStub != IntPtr.Zero)
            {
                // SAFETY: To be audited
                unsafe
                {
                    ((delegate*<ref byte, void>)destroyStructureStub)(ref *(byte*)ptr);
                }
            }
        }

        [RequiresDynamicCode("Marshalling code for the object might not be available. Use the StructureToPtr<T> overload instead.")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void StructureToPtr(object structure, IntPtr ptr, bool fDeleteOld)
        {
            ArgumentNullException.ThrowIfNull(structure);
            ArgumentNullException.ThrowIfNull(ptr);

            MethodTable* structureMT;
            RuntimeTypeHandle structureTypeHandle;
            // SAFETY: To be audited
            unsafe
            {
                structureMT = structure.GetMethodTable();
                structureTypeHandle = new RuntimeTypeHandle(structureMT);
            }

            // SAFETY: To be audited
            unsafe
            {
                if (structureMT->IsGeneric)
                {
                    throw new ArgumentException(SR.Argument_NeedNonGenericObject, nameof(structure));
                }
            }

            if (fDeleteOld)
            {
                DestroyStructure(ptr, structure.GetType());
            }

            IntPtr marshalStub = RuntimeInteropData.GetStructMarshalStub(structureTypeHandle);
            if (marshalStub != IntPtr.Zero)
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (structureMT->IsValueType)
                    {
                        ((delegate*<ref byte, ref byte, void>)marshalStub)(ref structure.GetRawData(), ref *(byte*)ptr);
                    }
                    else
                    {
                        ((delegate*<object, ref byte, void>)marshalStub)(structure, ref *(byte*)ptr);
                    }
                }
            }
            else
            {
                nuint size = (nuint)RuntimeInteropData.GetStructUnsafeStructSize(structureTypeHandle);

                // SAFETY: To be audited
                unsafe
                {
                    SpanHelpers.Memmove(ref *(byte*)ptr, ref structure.GetRawData(), size);
                }
            }
        }

        // This method is effectively a no-op for NativeAOT, everything pre-generated.
        static partial void PrelinkCore(MethodInfo m);

        internal static Delegate GetDelegateForFunctionPointerInternal(IntPtr ptr, RuntimeType t)
        {
            return PInvokeMarshal.GetDelegateForFunctionPointer(ptr, t.TypeHandle);
        }

        internal static IntPtr GetFunctionPointerForDelegateInternal(Delegate d)
        {
            return PInvokeMarshal.GetFunctionPointerForDelegate(d);
        }

        public static int GetLastPInvokeError()
        {
            return PInvokeMarshal.t_lastError;
        }

        public static void SetLastPInvokeError(int error)
        {
            PInvokeMarshal.t_lastError = error;
        }

        internal static bool IsPinnable(object o)
        {
            // SAFETY: To be audited
            unsafe
            {
                return (o == null) || !o.GetMethodTable()->ContainsGCPointers;
            }
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        [Obsolete("GetExceptionCode() may be unavailable in future releases.")]
        public static int GetExceptionCode()
        {
            // Obsolete
            throw new PlatformNotSupportedException();
        }

        public static IntPtr GetExceptionPointers()
        {
            throw new PlatformNotSupportedException();
        }

        [RequiresDynamicCode("Marshalling code for the object might not be available")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        [Obsolete("ReadByte(Object, Int32) may be unavailable in future releases.")]
        public static byte ReadByte(object ptr, int ofs)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ReadValueSlow<byte>(ptr, ofs, &ReadByte);
            }
        }

        [RequiresDynamicCode("Marshalling code for the object might not be available")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        [Obsolete("ReadInt16(Object, Int32) may be unavailable in future releases.")]
        public static short ReadInt16(object ptr, int ofs)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ReadValueSlow<short>(ptr, ofs, &ReadInt16);
            }
        }

        [RequiresDynamicCode("Marshalling code for the object might not be available")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        [Obsolete("ReadInt32(Object, Int32) may be unavailable in future releases.")]
        public static int ReadInt32(object ptr, int ofs)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ReadValueSlow<int>(ptr, ofs, &ReadInt32);
            }
        }

        [RequiresDynamicCode("Marshalling code for the object might not be available")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        [Obsolete("ReadInt64(Object, Int32) may be unavailable in future releases.")]
        public static long ReadInt64(object ptr, int ofs)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ReadValueSlow<long>(ptr, ofs, &ReadInt64);
            }
        }

        //====================================================================
        // Read value from marshaled object (marshaled using AsAny)
        // It's quite slow and can return back dangling pointers
        // It's only there for backcompact
        // People should instead use the IntPtr overloads
        //====================================================================
        [RequiresDynamicCode("Marshalling code for the object might not be available")]
        private static unsafe T ReadValueSlow<T>(object ptr, int ofs, delegate*<IntPtr, int, T> readValueHelper)
        {
            // Compatibility: null input to these obsolete APIs throws AccessViolationException.
            if (ptr is null)
            {
                throw new AccessViolationException();
            }

            // SAFETY: To be audited
            unsafe
            {
                if (ptr.GetMethodTable()->IsArray ||
                    ptr is string ||
                    ptr is StringBuilder)
                {
                    // We could implement these if really needed.
                    throw new PlatformNotSupportedException();
                }
            }

            // We are going to assume this is a Sequential or Explicit layout type because
            // we don't want to touch reflection metadata for this.
            // If we're wrong, this will throw the exception we get for missing interop data
            // instead of an ArgumentException.
            // That's quite acceptable for an obsoleted API.

            Type structType = ptr.GetType();

            int size = SizeOf(structType);

            // Compat note: CLR wouldn't bother with a range check. If someone does this,
            // they're likely taking dependency on some CLR implementation detail quirk.
            ArgumentOutOfRangeException.ThrowIfGreaterThan(checked(ofs + sizeof(T)), size, nameof(ofs));

            IntPtr nativeBytes = AllocCoTaskMem(size);
            // SAFETY: To be audited
            unsafe
            {
                NativeMemory.Clear((void*)nativeBytes, (nuint)size);
            }

            try
            {
                StructureToPtr(ptr, nativeBytes, false);
                // SAFETY: To be audited
                unsafe
                {
                    return readValueHelper(nativeBytes, ofs);
                }
            }
            finally
            {
                DestroyStructure(nativeBytes, structType);
                FreeCoTaskMem(nativeBytes);
            }
        }

        [RequiresDynamicCode("Marshalling code for the object might not be available")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        [Obsolete("WriteByte(Object, Int32, Byte) may be unavailable in future releases.")]
        public static void WriteByte(object ptr, int ofs, byte val)
        {
            // SAFETY: To be audited
            unsafe
            {
                WriteValueSlow(ptr, ofs, val, &WriteByte);
            }
        }

        [RequiresDynamicCode("Marshalling code for the object might not be available")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        [Obsolete("WriteInt16(Object, Int32, Int16) may be unavailable in future releases.")]
        public static void WriteInt16(object ptr, int ofs, short val)
        {
            // SAFETY: To be audited
            unsafe
            {
                WriteValueSlow(ptr, ofs, val, &WriteInt16);
            }
        }

        [RequiresDynamicCode("Marshalling code for the object might not be available")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        [Obsolete("WriteInt32(Object, Int32, Int32) may be unavailable in future releases.")]
        public static void WriteInt32(object ptr, int ofs, int val)
        {
            // SAFETY: To be audited
            unsafe
            {
                WriteValueSlow(ptr, ofs, val, &WriteInt32);
            }
        }

        [RequiresDynamicCode("Marshalling code for the object might not be available")]
        [EditorBrowsable(EditorBrowsableState.Never)]
        [Obsolete("WriteInt64(Object, Int32, Int64) may be unavailable in future releases.")]
        public static void WriteInt64(object ptr, int ofs, long val)
        {
            // SAFETY: To be audited
            unsafe
            {
                WriteValueSlow(ptr, ofs, val, &WriteInt64);
            }
        }

        [RequiresDynamicCode("Marshalling code for the object might not be available")]
        private static unsafe void WriteValueSlow<T>(object ptr, int ofs, T val, delegate*<IntPtr, int, T, void> writeValueHelper)
        {
            // Compatibility: null input to these obsolete APIs throws AccessViolationException.
            if (ptr is null)
            {
                throw new AccessViolationException();
            }

            // SAFETY: To be audited
            unsafe
            {
                if (ptr.GetMethodTable()->IsArray ||
                    ptr is string ||
                    ptr is StringBuilder)
                {
                    // We could implement these if really needed.
                    throw new PlatformNotSupportedException();
                }
            }

            // We are going to assume this is a Sequential or Explicit layout type because
            // we don't want to touch reflection metadata for this.
            // If we're wrong, this will throw the exception we get for missing interop data
            // instead of an ArgumentException.
            // That's quite acceptable for an obsoleted API.

            Type structType = ptr.GetType();

            int size = SizeOf(structType);

            // Compat note: CLR wouldn't bother with a range check. If someone does this,
            // they're likely taking dependency on some CLR implementation detail quirk.
            ArgumentOutOfRangeException.ThrowIfGreaterThan(checked(ofs + sizeof(T)), size, nameof(ofs));

            IntPtr nativeBytes = AllocCoTaskMem(size);
            // SAFETY: To be audited
            unsafe
            {
                NativeMemory.Clear((void*)nativeBytes, (nuint)size);
            }

            try
            {
                StructureToPtr(ptr, nativeBytes, false);
                // SAFETY: To be audited
                unsafe
                {
                    writeValueHelper(nativeBytes, ofs, val);
                }
                PtrToStructureImpl(nativeBytes, ptr);
            }
            finally
            {
                DestroyStructure(nativeBytes, structType);
                FreeCoTaskMem(nativeBytes);
            }
        }
    }
}
