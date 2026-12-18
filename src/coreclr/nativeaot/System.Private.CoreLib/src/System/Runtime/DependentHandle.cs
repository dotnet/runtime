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
            IntPtr handle;
            // SAFETY: To be audited
            unsafe
            {
                handle = AllocNoThrow(target, dependent);
            }
            if (handle == IntPtr.Zero)
                throw new OutOfMemoryException();
            return handle;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe IntPtr AllocNoThrow(object? target, object? dependent);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe object? GetTargetAndDependent(IntPtr handle, out object? dependent);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe void SetDependent(IntPtr handle, object? dependent);

        public object? Target
        {
            get
            {
                IntPtr handle = _handle;

                if ((nint)handle == 0)
                {
                    ThrowHelper.ThrowInvalidOperationException();
                }

                // SAFETY: To be audited
                unsafe
                {
                    return GCHandle.GetTarget(handle);
                }
            }
            set
            {
                IntPtr handle = _handle;

                if ((nint)handle == 0 || value is not null)
                {
                    ThrowHelper.ThrowInvalidOperationException();
                }

                // SAFETY: To be audited
                unsafe
                {
                    GCHandle.SetTarget(handle, null);
                }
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

                object? dependent;
                // SAFETY: To be audited
                unsafe
                {
                    GetTargetAndDependent(handle, out dependent);
                }
                return dependent;
            }
            set
            {
                IntPtr handle = _handle;

                if ((nint)handle == 0)
                {
                    ThrowHelper.ThrowInvalidOperationException();
                }

                // SAFETY: To be audited
                unsafe
                {
                    SetDependent(handle, value);
                }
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

                object? dependent;
                object? target;
                // SAFETY: To be audited
                unsafe
                {
                    target = GetTargetAndDependent(handle, out dependent);
                }

                return (target, dependent);
            }
        }

        internal object? UnsafeGetTarget()
        {
            // SAFETY: To be audited
            unsafe
            {
                return GCHandle.GetTarget(_handle);
            }
        }

        internal object? UnsafeGetTargetAndDependent(out object? dependent)
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetTargetAndDependent(_handle, out dependent);
            }
        }

        internal void UnsafeSetTargetToNull()
        {
            // SAFETY: To be audited
            unsafe
            {
                GCHandle.SetTarget(_handle, null);
            }
        }

        internal void UnsafeSetDependent(object? dependent)
        {
            // SAFETY: To be audited
            unsafe
            {
                SetDependent(_handle, dependent);
            }
        }

        public void Dispose()
        {
            // Forces the DependentHandle back to non-allocated state
            // (if not already there) and frees the handle if needed.
            IntPtr handle = _handle;

            if ((nint)handle != 0)
            {
                _handle = IntPtr.Zero;

                // SAFETY: To be audited
                unsafe
                {
                    GCHandle.FreeHandle(handle);
                }
            }
        }
    }
}
