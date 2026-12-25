// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
#if NET
using System.Runtime.Loader;
#endif

namespace System.Runtime.Loader.Tests
{
    public class TestClass
    {
        // Used to check that the value is actually reset to 0
        // when loading multiple times this assembly
        public static int StaticInt;

        // Allow to store a static reference (either an instance of the ALC or an instance outside of it)
        public static object StaticObjectRef;

        // Allow to store an object instance
        public object Instance;

        [DllImport("user32.dll")]
        private static unsafe extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        public static void TestDelegateMarshalling()
        {
            // SAFETY: To be audited
            unsafe
            {
                EnumWindows((IntPtr wnd, IntPtr param) =>
                {
                    return true;
                }, IntPtr.Zero);
            }
        }

        [ComImport]
        [Guid("AC7A1319-E041-4F75-9481-AB5F632F95F7")]
        public class COMClass
        {
        }

#if NET
        // Subscribe handlers defined in this assembly to the resolving events of the load context that loaded it
        public static int ResolvingCount;
        public static int ResolvingUnmanagedDllCount;

        public static void SubscribeResolving(AssemblyLoadContext alc) => alc.Resolving += OnResolving;

        public static void SubscribeResolvingUnmanagedDll(AssemblyLoadContext alc) => alc.ResolvingUnmanagedDll += OnResolvingUnmanagedDll;

        private static Reflection.Assembly OnResolving(AssemblyLoadContext alc, Reflection.AssemblyName assemblyName)
        {
            ResolvingCount++;
            return null;
        }

        private static IntPtr OnResolvingUnmanagedDll(Reflection.Assembly assembly, string unmanagedDllName)
        {
            ResolvingUnmanagedDllCount++;
            return IntPtr.Zero;
        }

        [DllImport("System.Runtime.Loader.Tests.DoesNotExist")]
        private static extern void MissingNativeMethod();

        public static void TriggerResolving()
        {
            try
            {
                Reflection.Assembly.Load("System.Runtime.Loader.Tests.DoesNotExist");
            }
            catch (IO.FileNotFoundException)
            {
            }
        }

        public static void TriggerResolvingUnmanagedDll()
        {
            try
            {
                MissingNativeMethod();
            }
            catch (DllNotFoundException)
            {
            }
        }
#endif
    }

    // Used to test LoaderAllocator used for a generic type instance allocation
    public class GenericTestClass<T>
    {
        // Allow to store a static reference (either an instance of the ALC or an instance outside of it)
        public static T StaticObjectRef;
    }
}
