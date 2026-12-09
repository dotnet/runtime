// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.Runtime
{
    public struct DependentHandle : IDisposable
    {
        private IntPtr _handle;

        public DependentHandle(object? target, object? dependent) =>
            _handle = Alloc(target, dependent);

        public bool IsAllocated => _handle != IntPtr.Zero;

        private static IntPtr Alloc(object? target, object? dependent)
        {
            IntPtr handle = AllocNoThrow(target, dependent);
            if (handle == IntPtr.Zero)
                throw new OutOfMemoryException();
            return handle;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern IntPtr AllocNoThrow(object? target, object? dependent);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern object? GetTargetAndDependent(IntPtr handle, out object? dependent);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern void SetDependent(IntPtr handle, object? dependent);

        public object? Target
        {
            get
            {
                IntPtr handle = _handle;

                if ((nint)handle == 0)
                {
                    ThrowHelper.ThrowInvalidOperationException();
                }

                return GCHandle.GetTarget(handle);
            }
            set
            {
                IntPtr handle = _handle;

                if ((nint)handle == 0 || value is not null)
                {
                    ThrowHelper.ThrowInvalidOperationException();
                }

                GCHandle.SetTarget(handle, null);
            }
        }


        public object? Dependent
        {
            get
            {
                IntPtr handle = _handle;

                if ((nint)handle == 0)
                {
                    ThrowHelper.ThrowInvalidOperationException();
                }

                GetTargetAndDependent(handle, out object? dependent);
                return dependent;
            }
            set
            {
                IntPtr handle = _handle;

                if ((nint)handle == 0)
                {
                    ThrowHelper.ThrowInvalidOperationException();
                }

                SetDependent(handle, value);
            }
        }

        public (object? Target, object? Dependent) TargetAndDependent
        {
            get
            {
                IntPtr handle = _handle;

                if ((nint)handle == 0)
                {
                    ThrowHelper.ThrowInvalidOperationException();
                }

                object? target = GetTargetAndDependent(handle, out object? dependent);

                return (target, dependent);
            }
        }

        internal object? UnsafeGetTarget()
        {
            return GCHandle.GetTarget(_handle);
        }

        internal object? UnsafeGetTargetAndDependent(out object? dependent)
        {
            return GetTargetAndDependent(_handle, out dependent);
        }

        internal void UnsafeSetTargetToNull()
        {
            GCHandle.SetTarget(_handle, null);
        }

        internal void UnsafeSetDependent(object? dependent)
        {
            SetDependent(_handle, dependent);
        }

        public void Dispose()
        {
            // Forces the DependentHandle back to non-allocated state
            // (if not already there) and frees the handle if needed.
            IntPtr handle = _handle;

            if ((nint)handle != 0)
            {
                _handle = IntPtr.Zero;

                GCHandle.FreeHandle(handle);
            }
        }
    }
}
