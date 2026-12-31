// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Xunit;

namespace ComInterfaceGenerator.Tests
{
    internal partial class NativeExportsNE
    {
        internal partial class NoImplicitThis
        {
            [UnmanagedObjectUnwrapperAttribute<VTableGCHandlePair<IStaticMethodTable>>]
            internal partial interface IStaticMethodTable : IUnmanagedInterfaceType
            {
                static unsafe void* IUnmanagedInterfaceType.VirtualMethodTableManagedImplementation => null;

                [VirtualMethodIndex(0, Direction = MarshalDirection.ManagedToUnmanaged, ImplicitThisParameter = false)]
                int Add(int x, int y);
                [VirtualMethodIndex(1, Direction = MarshalDirection.ManagedToUnmanaged, ImplicitThisParameter = false)]
                int Multiply(int x, int y);
            }

            [NativeMarshalling(typeof(StaticMethodTableMarshaller))]
            public class StaticMethodTable : IStaticMethodTable.Native, IUnmanagedVirtualMethodTableProvider
            {
                private readonly unsafe void* _vtableStart;

                public unsafe StaticMethodTable(void* vtableStart)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        _vtableStart = vtableStart;
                    }
                }

                public VirtualMethodTableInfo GetVirtualMethodTableInfoForKey(Type type)
                {
                    Assert.Equal(typeof(IStaticMethodTable), type);
                    // SAFETY: To be audited
                    unsafe
                    {
                        return new VirtualMethodTableInfo((void*)null, (void**)_vtableStart);
                    }
                }
            }

            [CustomMarshaller(typeof(StaticMethodTable), MarshalMode.ManagedToUnmanagedOut, typeof(StaticMethodTableMarshaller))]
            static class StaticMethodTableMarshaller
            {
                public static unsafe StaticMethodTable ConvertToManaged(void* value)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return new StaticMethodTable(value);
                    }
                }
            }

            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "get_static_function_table")]
            public static unsafe partial StaticMethodTable GetStaticFunctionTable();
        }
    }

    public class NoImplicitThisTests
    {
        [Fact]
        public void ValidateNoImplicitThisFunctionCallsSucceed()
        {
            int x = 7;
            int y = 56;

            NativeExportsNE.NoImplicitThis.IStaticMethodTable staticMethodTable;
            // SAFETY: To be audited
            unsafe
            {
                staticMethodTable = NativeExportsNE.NoImplicitThis.GetStaticFunctionTable();
            }

            Assert.Equal(x + y, staticMethodTable.Add(x, y));
            Assert.Equal(x * y, staticMethodTable.Multiply(x, y));
        }
    }
}
