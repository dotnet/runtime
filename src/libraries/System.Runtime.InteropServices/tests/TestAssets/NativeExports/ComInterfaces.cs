// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ObjectiveC;
using System.Text;
using System.Threading.Tasks;
using static System.Runtime.InteropServices.ComWrappers;

namespace NativeExports;

public static class ComInterfaces
{
    interface IComInterface1
    {
        public int GetData();

        public void SetData(int x);

        public static readonly Guid IID = new Guid("2c3f9903-b586-46b1-881b-adfce9af47b1");
    }

    // Call from another assembly to get a ptr to make an RCW
    [UnmanagedCallersOnly(EntryPoint = "get_com_object")]
    public static unsafe void* CreateComObject()
    {
        var myObject = new MyObject();
        nint ptr = ComWrappersInstance.GetOrCreateComInterfaceForObject(myObject, CreateComInterfaceFlags.None);

        return (void*)ptr;
    }

    [UnmanagedCallersOnly(EntryPoint = "set_com_object_data")]
    public static unsafe void SetComObjectData(void* ptr, int value)
    {
        IComInterface1 obj;
        // SAFETY: To be audited
        unsafe
        {
            obj = (IComInterface1)ComWrappersInstance.GetOrCreateObjectForComInstance((nint)ptr, CreateObjectFlags.None);
        }
        obj.SetData(value);
    }

    [UnmanagedCallersOnly(EntryPoint = "get_com_object_data")]
    public static unsafe int GetComObjectData(void* ptr)
    {
        IComInterface1 obj;
        // SAFETY: To be audited
        unsafe
        {
            obj = (IComInterface1)ComWrappersInstance.GetOrCreateObjectForComInstance((nint)ptr, CreateObjectFlags.None);
        }
        return obj.GetData();
    }

    private static readonly ComWrappers ComWrappersInstance = new MyComWrapper();

    class MyComWrapper : System.Runtime.InteropServices.ComWrappers
    {
        static volatile unsafe void* s_comInterface1VTable = null;
        static unsafe void* IComInterface1VTable
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (s_comInterface1VTable != null)
                        return s_comInterface1VTable;
                }
                void** vtable = (void**)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(ComInterfaces), sizeof(void*) * 5);
                GetIUnknownImpl(out var fpQueryInterface, out var fpAddReference, out var fpRelease);
                // SAFETY: To be audited
                unsafe
                {
                    vtable[0] = (void*)fpQueryInterface;
                    vtable[1] = (void*)fpAddReference;
                    vtable[2] = (void*)fpRelease;
                    vtable[3] = (delegate* unmanaged<void*, int*, int>)&MyObject.ABI.GetData;
                    vtable[4] = (delegate* unmanaged<void*, int, int>)&MyObject.ABI.SetData;
                    s_comInterface1VTable = vtable;
                    return s_comInterface1VTable;
                }
            }
        }

        static volatile unsafe ComInterfaceEntry* s_myObjectComInterfaceEntries = null;
        static unsafe ComInterfaceEntry* MyObjectComInterfaceEntries
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (s_myObjectComInterfaceEntries != null)
                        return s_myObjectComInterfaceEntries;
                }

                ComInterfaceEntry* comInterfaceEntry = (ComInterfaceEntry*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(MyObject), sizeof(ComInterfaceEntry));
                // SAFETY: To be audited
                unsafe
                {
                    comInterfaceEntry->IID = IComInterface1.IID;
                    comInterfaceEntry->Vtable = (nint)IComInterface1VTable;
                    s_myObjectComInterfaceEntries = comInterfaceEntry;
                    return s_myObjectComInterfaceEntries;
                }
            }
        }
        protected override unsafe ComInterfaceEntry* ComputeVtables(object obj, CreateComInterfaceFlags flags, out int count)
        {
            if (obj is MyObject)
            {
                count = 1;
                // SAFETY: To be audited
                unsafe
                {
                    return MyObjectComInterfaceEntries;
                }
            }
            count = 0;
            return null;
        }
        protected override object CreateObject(nint ptr, CreateObjectFlags flags)
        {
            IntPtr IComInterfaceImpl;
            int hr;
            // SAFETY: To be audited
            unsafe
            {
                hr = Marshal.QueryInterface(ptr, IComInterface1.IID, out IComInterfaceImpl);
            }
            if (hr != 0)
            {
                return null;
            }
            return new IComInterface1Impl(IComInterfaceImpl);
        }

        protected override void ReleaseObjects(IEnumerable objects) { }
    }

    // Wrapper for calling CCWs from the ComInterfaceGenerator
    sealed class IComInterface1Impl : IComInterface1
    {
        nint _ptr;

        public IComInterface1Impl(nint @this)
        {
            _ptr = @this;
        }

        ~IComInterface1Impl()
        {
            // SAFETY: To be audited
            unsafe
            {
                int refCount = Marshal.Release(_ptr);
            }
        }

        int GetData(nint inst)
        {
            int value;
            int hr;
            // SAFETY: To be audited
            unsafe
            {
                hr = ((delegate* unmanaged<nint, int*, int>)(*(*(void***)inst + 3)))(inst, &value);
            }
            if (hr != 0)
            {
                Marshal.GetExceptionForHR(hr);
            }
            return value;
        }

        void SetData(nint inst, int newValue)
        {
            int hr;
            // SAFETY: To be audited
            unsafe
            {
                hr = ((delegate* unmanaged<nint, int, int>)(*(*(void***)inst + 4)))(inst, newValue);
            }
            if (hr != 0)
            {
                Marshal.GetExceptionForHR(hr);
            }
        }

        int IComInterface1.GetData() => GetData(_ptr);

        void IComInterface1.SetData(int newValue) => SetData(_ptr, newValue);
    }

    class MyObject : IComInterface1
    {
        int _data = 0;

        int IComInterface1.GetData()
        {
            return _data;
        }
        void IComInterface1.SetData(int x)
        {
            _data = x;
        }

        // Provides function pointers in the COM format to use in COM VTables
        public static class ABI
        {

            [UnmanagedCallersOnly]
            public static unsafe int GetData(void* @this, int* value)
            {
                try
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        *value = ComInterfaceDispatch.GetInstance<IComInterface1>((ComInterfaceDispatch*)@this).GetData();
                    }
                    return 0;
                }
                catch (Exception e)
                {
                    return e.HResult;
                }
            }

            [UnmanagedCallersOnly]
            public static unsafe int SetData(void* @this, int newValue)
            {
                try
                {
                    ComInterfaceDispatch.GetInstance<IComInterface1>((ComInterfaceDispatch*)@this).SetData(newValue);
                    return 0;
                }
                catch (Exception e)
                {
                    return e.HResult;
                }
            }
        }
    }
}
