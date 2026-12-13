// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System
{
    [StructLayout(LayoutKind.Sequential)]
    public unsafe ref partial struct ArgIterator
    {
        private IntPtr _vaListPtr;
        private TypedReference* _args;
        private int _remainingArgs;
        private bool _isManaged;

        private ArgIterator* ThisPtr => (ArgIterator*)Unsafe.AsPointer(ref _vaListPtr);

        public ArgIterator(RuntimeArgumentHandle arglist)
        {
            IntPtr ptr = arglist.Value;
            if (ptr == 0)
            {
                throw new ArgumentException(SR.InvalidOperation_HandleIsNotInitialized);
            }

            VarArgs* varArgs = (VarArgs*)ptr;
            _vaListPtr = IntPtr.Zero;
            _args = varArgs->_ptr;
            _remainingArgs = varArgs->_length;
            _isManaged = true;
        }

        [CLSCompliant(false)]
        public ArgIterator(RuntimeArgumentHandle arglist, void* ptr)
        {
            if (arglist.Value == 0)
            {
                throw new ArgumentException(SR.InvalidOperation_HandleIsNotInitialized);
            }

            throw new PlatformNotSupportedException();
        }

        [CLSCompliant(false)]
        public TypedReference GetNextArg()
        {
            if (!_isManaged)
            {
                ThrowHelper.ThrowNotSupportedException();
            }

            if (_remainingArgs == 0)
            {
                throw new InvalidOperationException(SR.InvalidOperation_EnumEnded);
            }

            TypedReference result = *_args;
            _args++;
            _remainingArgs--;
            return result;
        }

        [CLSCompliant(false)]
        public TypedReference GetNextArg(RuntimeTypeHandle rth)
        {
            if (_isManaged)
            {
                return GetNextArg();
            }

#if FEATURE_VARARGS
            if (_vaListPtr == IntPtr.Zero)
            {
                throw new ArgumentNullException(null);
            }

            if (rth.IsNullHandle())
            {
                throw new ArgumentNullException(nameof(rth), SR.Arg_InvalidHandle);
            }

            TypedReference result = default;
            GetNextArg(ThisPtr, new QCallTypeHandle(ref rth), &result);
            return result;
#else
            ThrowHelper.ThrowNotSupportedException();
            return default;
#endif
        }

#if FEATURE_VARARGS
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ArgIterator_GetNextArg2")]
        private static partial void GetNextArg(ArgIterator* thisPtr, QCallTypeHandle rth, TypedReference* pResult);
#endif

        public void End()
        {
        }

        public int GetRemainingCount()
        {
            if (!_isManaged)
            {
                ThrowHelper.ThrowNotSupportedException();
            }

            return _remainingArgs;
        }

        public RuntimeTypeHandle GetNextArgType()
        {
            if (!_isManaged)
            {
                ThrowHelper.ThrowNotSupportedException();
            }

            if (_remainingArgs == 0)
            {
                throw new InvalidOperationException(SR.InvalidOperation_EnumEnded);
            }

            return RuntimeTypeHandle.FromIntPtr(_args->TypeHandleValue);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine((IntPtr)_args, _vaListPtr);
        }

        public override bool Equals(object? o)
        {
            throw new NotSupportedException(SR.NotSupported_NYI);
        }
    }
}
