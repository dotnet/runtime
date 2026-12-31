// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NativeExports
{
    public static class VirtualMethodTables
    {
        struct StaticFunctionTable
        {
            public unsafe delegate* unmanaged<int, int, int> Add;
            public unsafe delegate* unmanaged<int, int, int> Multiply;
        }

        [UnmanagedCallersOnly]
        private static int Add(int x, int y) => x + y;

        [UnmanagedCallersOnly]
        private static int Multiply(int x, int y) => x * y;

        private static readonly unsafe StaticFunctionTable* StaticTable;

        static VirtualMethodTables()
        {
            // SAFETY: To be audited
            unsafe
            {
                StaticTable = (StaticFunctionTable*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(VirtualMethodTables), sizeof(StaticFunctionTable));

                StaticTable->Add = &Add;
                StaticTable->Multiply = &Multiply;
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "get_static_function_table")]
        public static unsafe void* GetStaticFunctionTable()
        {
            // SAFETY: To be audited
            unsafe
            {
                return StaticTable;
            }
        }

        public readonly struct NativeObjectInterface
        {
            public struct VirtualFunctionTable
            {
                public unsafe delegate* unmanaged<NativeObjectInterface*, int> getData;
                public unsafe delegate* unmanaged<NativeObjectInterface*, int, void> setData;
                public unsafe delegate* unmanaged<NativeObjectInterface*, int*, void> exchangeData;
                public unsafe delegate* unmanaged<NativeObjectInterface*, int*, int, int*, void> sumAndSetData;
                public unsafe delegate* unmanaged<NativeObjectInterface*, int**, int, int*, void> sumAndSetDataWithRef;
                public unsafe delegate* unmanaged<NativeObjectInterface*, int*, int, void> multiplyWithData;
            }

            public readonly unsafe VirtualFunctionTable* VTable;

            public NativeObjectInterface()
            {
                throw new UnreachableException("This type should only be accessed through a pointer as it represents an arbitrary implementation of a type that has a NativeObject virtual method table.");
            }
        }

        public struct NativeObject
        {

            public struct VirtualFunctionTable
            {
                // The order of functions here should match NativeObjectInterface.VirtualFunctionTable's members.
                public unsafe delegate* unmanaged<NativeObject*, int> getData;
                public unsafe delegate* unmanaged<NativeObject*, int, void> setData;
                public unsafe delegate* unmanaged<NativeObject*, int*, void> exchangeData;
                public unsafe delegate* unmanaged<NativeObject*, int*, int, int*, void> sumAndSetData;
                public unsafe delegate* unmanaged<NativeObject*, int**, int, int*, void> sumAndSetDataWithRef;
                public unsafe delegate* unmanaged<NativeObject*, int*, int, void> multiplyWithData;
            }
            static NativeObject()
            {
                // SAFETY: To be audited
                unsafe
                {
                    VTablePointer = (VirtualFunctionTable*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(NativeObject), sizeof(VirtualFunctionTable));
                    VTablePointer->getData = &GetData;
                    VTablePointer->setData = &SetData;
                    VTablePointer->exchangeData = &ExchangeData;
                    VTablePointer->sumAndSetData = &SumAndSetData;
                    VTablePointer->sumAndSetDataWithRef = &SumAndSetData;
                    VTablePointer->multiplyWithData = &MultiplyWithData;
                }
            }

            private static readonly unsafe VirtualFunctionTable* VTablePointer;

            private readonly unsafe VirtualFunctionTable* vtable = /* SAFETY: To be audited */ unsafe(VTablePointer);

            public NativeObject()
            {
            }

            public int Data { get; set; } = 0;

            [UnmanagedCallersOnly]
            private static unsafe int GetData(NativeObject* obj)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return obj->Data;
                }
            }

            [UnmanagedCallersOnly]
            private static unsafe void SetData(NativeObject* obj, int value)
            {
                // SAFETY: To be audited
                unsafe
                {
                    obj->Data = value;
                }
            }

            [UnmanagedCallersOnly]
            private static unsafe void ExchangeData(NativeObject* obj, int* value)
            {
                // SAFETY: To be audited
                unsafe
                {
                    var temp = obj->Data;
                    obj->Data = *value;
                    *value = temp;
                }
            }

            [UnmanagedCallersOnly]
            private static unsafe void SumAndSetData(NativeObject* obj, int** values, int numValues, int* oldValue)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *oldValue = obj->Data;

                    Span<int> arr = new(*values, numValues);
                    int sum = 0;
                    foreach (int value in arr)
                    {
                        sum += value;
                    }
                    obj->Data = sum;
                }
            }

            [UnmanagedCallersOnly]
            private static unsafe void SumAndSetData(NativeObject* obj, int* values, int numValues, int* oldValue)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *oldValue = obj->Data;

                    Span<int> arr = new(values, numValues);
                    int sum = 0;
                    foreach (int value in arr)
                    {
                        sum += value;
                    }
                    obj->Data = sum;
                }
            }

            [UnmanagedCallersOnly]
            private static unsafe void MultiplyWithData(NativeObject* obj, int* values, int numValues)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Span<int> arr = new(values, numValues);
                    foreach (ref int value in arr)
                    {
                        value *= obj->Data;
                    }
                }
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "new_native_object")]
        [DNNE.C99DeclCode("struct NativeObject;")]
        [return: DNNE.C99Type("struct NativeObject*")]
        public static unsafe NativeObject* NewNativeObject()
        {
            NativeObject* memory = (NativeObject*)NativeMemory.Alloc((nuint)sizeof(NativeObject));
            // SAFETY: To be audited
            unsafe
            {
                *memory = new NativeObject();
            }
            return memory;
        }

        [UnmanagedCallersOnly(EntryPoint = "delete_native_object")]
        [DNNE.C99DeclCode("struct NativeObject;")]
        public static unsafe void DeleteNativeObject([DNNE.C99Type("struct NativeObject*")] NativeObject* obj)
        {
            NativeMemory.Free(obj);
        }

        [UnmanagedCallersOnly(EntryPoint = "set_native_object_data")]
        [DNNE.C99DeclCode("struct INativeObject;")]
        public static unsafe void SetNativeObjectData([DNNE.C99Type("struct INativeObject*")] NativeObjectInterface* obj, int x)
        {
            // SAFETY: To be audited
            unsafe
            {
                obj->VTable->setData(obj, x);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "get_native_object_data")]
        [DNNE.C99DeclCode("struct INativeObject;")]
        public static unsafe int GetNativeObjectData([DNNE.C99Type("struct INativeObject*")] NativeObjectInterface* obj)
        {
            // SAFETY: To be audited
            unsafe
            {
                return obj->VTable->getData(obj);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "exchange_native_object_data")]
        [DNNE.C99DeclCode("struct INativeObject;")]
        public static unsafe void ExchangeNativeObjectData([DNNE.C99Type("struct INativeObject*")] NativeObjectInterface* obj, int* x)
        {
            // SAFETY: To be audited
            unsafe
            {
                obj->VTable->exchangeData(obj, x);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "sum_and_set_native_object_data")]
        [DNNE.C99DeclCode("struct INativeObject;")]
        public static unsafe void SumAndSetData([DNNE.C99Type("struct INativeObject*")] NativeObjectInterface* obj, int* values, int numValues, int* oldValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(*oldValue == default);
                obj->VTable->sumAndSetData(obj, values, numValues, oldValue);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "sum_and_set_native_object_data_with_ref")]
        [DNNE.C99DeclCode("struct INativeObject;")]
        public static unsafe void SumAndSetDataWithRef([DNNE.C99Type("struct INativeObject*")] NativeObjectInterface* obj, int** values, int numValues, int* oldValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(*oldValue == default);
                obj->VTable->sumAndSetDataWithRef(obj, values, numValues, oldValue);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "multiply_with_native_object_data")]
        [DNNE.C99DeclCode("struct INativeObject;")]
        public static unsafe void MultiplyWithData([DNNE.C99Type("struct INativeObject*")] NativeObjectInterface* obj, int* values, int numValues)
        {
            // SAFETY: To be audited
            unsafe
            {
                obj->VTable->multiplyWithData(obj, values, numValues);
            }
        }
    }
}
