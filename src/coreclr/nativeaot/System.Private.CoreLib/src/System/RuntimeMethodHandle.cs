// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;

using Internal.Metadata.NativeFormat;
using Internal.Reflection.Augments;
using Internal.Runtime;
using Internal.Runtime.Augments;
using Internal.Runtime.CompilerServices;

namespace System
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RuntimeMethodHandle : IEquatable<RuntimeMethodHandle>, ISerializable
    {
        private IntPtr _value;

        private RuntimeMethodHandle(IntPtr value)
        {
            _value = value;
        }

        public IntPtr Value => _value;

        public override bool Equals(object? obj)
        {
            if (!(obj is RuntimeMethodHandle))
                return false;

            return Equals((RuntimeMethodHandle)obj);
        }

        public bool Equals(RuntimeMethodHandle handle)
        {
            if (_value == handle._value)
                return true;

            if (_value == IntPtr.Zero || handle._value == IntPtr.Zero)
                return false;

            MethodHandleInfo* thisInfo;
            MethodHandleInfo* thatInfo;
            // SAFETY: To be audited
            unsafe
            {
                thisInfo = ToMethodHandleInfo();
                thatInfo = handle.ToMethodHandleInfo();
            }

            // SAFETY: To be audited
            unsafe
            {
                if (!thisInfo->DeclaringType.Equals(thatInfo->DeclaringType))
                    return false;
            }
            // SAFETY: To be audited
            unsafe
            {
                if (!thisInfo->Handle.Equals(thatInfo->Handle))
                    return false;
            }
            // SAFETY: To be audited
            unsafe
            {
                if (thisInfo->NumGenericArgs != thatInfo->NumGenericArgs)
                    return false;
            }

            // SAFETY: To be audited
            unsafe
            {
                RuntimeTypeHandle* thisFirstArg = &thisInfo->FirstArgument;
                RuntimeTypeHandle* thatFirstArg = &thatInfo->FirstArgument;
                for (int i = 0; i < thisInfo->NumGenericArgs; i++)
                {
                    if (!thisFirstArg[i].Equals(thatFirstArg[i]))
                        return false;
                }
            }

            return true;
        }

        public override int GetHashCode()
        {
            if (_value == IntPtr.Zero)
                return 0;


            int hashcode;
            // SAFETY: To be audited
            unsafe
            {
                MethodHandleInfo* info = ToMethodHandleInfo();
                hashcode = info->DeclaringType.GetHashCode();
                hashcode = (hashcode + int.RotateLeft(hashcode, 13)) ^ info->Handle.GetHashCode();
                for (int i = 0; i < info->NumGenericArgs; i++)
                {
                    int argumentHashCode = (&info->FirstArgument)[i].GetHashCode();
                    hashcode = (hashcode + int.RotateLeft(hashcode, 13)) ^ argumentHashCode;
                }
            }

            return hashcode;
        }

        public static RuntimeMethodHandle FromIntPtr(IntPtr value) => new RuntimeMethodHandle(value);

        public static IntPtr ToIntPtr(RuntimeMethodHandle value) => value.Value;

        public static bool operator ==(RuntimeMethodHandle left, RuntimeMethodHandle right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(RuntimeMethodHandle left, RuntimeMethodHandle right)
        {
            return !left.Equals(right);
        }

        public IntPtr GetFunctionPointer()
        {
            if (_value == IntPtr.Zero)
                throw new ArgumentNullException(null, SR.Arg_InvalidHandle);

            // SAFETY: To be audited
            unsafe
            {
                return ReflectionAugments.GetFunctionPointer(this, ToMethodHandleInfo()->DeclaringType);
            }
        }

        [Obsolete(Obsoletions.LegacyFormatterImplMessage, DiagnosticId = Obsoletions.LegacyFormatterImplDiagId, UrlFormat = Obsoletions.SharedUrlFormat)]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            throw new PlatformNotSupportedException();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal readonly unsafe MethodHandleInfo* ToMethodHandleInfo()
        {
            return (MethodHandleInfo*)_value;
        }

        internal readonly IntPtr ResolveGenericVirtualMethodTarget(object target)
        {
            // SAFETY: To be audited
            unsafe
            {
                MethodHandleInfo* info = ToMethodHandleInfo();
                void* methodInstantiation = info->NumGenericArgs != 0 ? (MethodTable*)&info->FirstArgument : null;

                return RuntimeAugments.TypeLoaderCallbacks.ResolveGenericVirtualMethodTarget(
                    new RuntimeTypeHandle(target.GetMethodTable()),
                    info->DeclaringType,
                    info->Handle,
                    isAsyncVariant: false,
                    methodInstantiation,
                    isMethodInstantiationDataRelative: false);
            }
        }
    }

    [CLSCompliant(false)]
    [StructLayout(LayoutKind.Sequential)]
    public struct MethodHandleInfo
    {
        public RuntimeTypeHandle DeclaringType;
        public MethodHandle Handle;
        public int NumGenericArgs;
        public RuntimeTypeHandle FirstArgument;
    }
}
