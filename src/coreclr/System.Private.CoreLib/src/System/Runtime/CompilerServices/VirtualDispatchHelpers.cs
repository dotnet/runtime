// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;

namespace System.Runtime.CompilerServices;

[StackTraceHidden]
[DebuggerStepThrough]
internal static unsafe partial class VirtualDispatchHelpers
{
    private struct VirtualResolutionData : IEquatable<VirtualResolutionData>
    {
        public int _hashCode;
        public MethodTable* _objectMethodTable;
        public IntPtr _classHandle;
        public IntPtr _methodHandle;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public VirtualResolutionData(MethodTable* objectMethodTable, IntPtr classHandle, IntPtr methodHandle)
        {
            _hashCode = (int) ((uint)objectMethodTable + (BitOperations.RotateLeft((uint)classHandle, 5)) + (BitOperations.RotateRight((uint)methodHandle, 5)));
            _objectMethodTable = objectMethodTable;
            _classHandle = classHandle;
            _methodHandle = methodHandle;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Equals(VirtualResolutionData other) =>
            _hashCode == other._hashCode &&
            (((nint)_objectMethodTable - (nint)other._objectMethodTable) |
            (_classHandle - other._classHandle) |
            (_methodHandle - other._methodHandle)) == 0;

        public override bool Equals(object? obj) => obj is VirtualResolutionData other && Equals(other);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override int GetHashCode() => _hashCode;
    }

    private struct VirtualFunctionPointerArgs
    {
        public IntPtr classHnd;
        public IntPtr methodHnd;
    };

#if DEBUG
        // use smaller numbers to hit resizing/preempting logic in debug
        private const int InitialCacheSize = 8; // MUST BE A POWER OF TWO
        private const int MaximumCacheSize = 512;
#else
        private const int InitialCacheSize = 128; // MUST BE A POWER OF TWO
        private const int MaximumCacheSize = 8 * 1024;
#endif // DEBUG

    private static GenericCache<VirtualResolutionData, IntPtr> s_virtualFunctionPointerCache = new GenericCache<VirtualResolutionData, IntPtr>(InitialCacheSize, MaximumCacheSize);

    // Keep in sync with CORINFO_SOA_REF_UNCACHED_DELEGATE. A delegate type
    // does not identify its bound target, so this lookup must bypass the cache.
    private const int SoaRowRefUncachedDelegate = 1;
    private const int SoaRowRefSharedMethod = 2;
    private const int SoaRowRefSharedOrdinaryMethod = 3;
    private const int SoaManagedCalli = 6;
    private const int SoaVersionedDirect = 8;
    private const int SoaVersionedShared = 9;
    private const int SoaVersionedVirtualTag = 1;

    private const int SoaRowRefUncachedDelegatePair = 4;

    private static nint[] ResolveSoaRowMulticastTargets(Delegate[] targets, int lookupKind = SoaRowRefUncachedDelegate)
    {
        var entries = new nint[targets.Length];
        for (int i = 0; i < targets.Length; i++)
        {
            object target = targets[i];
            entries[i] = ResolveVirtualFunctionPointer(ObjectHandleOnStack.Create(ref target), lookupKind, 0);
        }
        return entries;
    }

    private static nint[] PrepareSoaMulticast(object receiver, out object?[] receivers)
    {
        Delegate[] targets = ((Delegate)receiver).GetInvocationList();
        nint[] entries = ResolveSoaRowMulticastTargets(targets);
        receivers = new object?[targets.Length];
        for (int i = 0; i < targets.Length; i++)
            receivers[i] = targets[i].SoaRowDelegateReceiver;
        return entries;
    }

    private static T[] InvokeSoaRowMulticast<T>(object receiver, T[] array, nint index, out nint resultIndex)
    {
        Delegate[] targets = ((Delegate)receiver).GetInvocationList();
        nint[] entries = ResolveSoaRowMulticastTargets(targets);
        T[] result = array;
        resultIndex = index;
        for (int i = 0; i < entries.Length; i++)
        {
            var call = (delegate* managed<object?, T[], nint, out nint, T[]>)entries[i];
            result = call(targets[i].SoaRowDelegateReceiver, array, index, out resultIndex);
        }
        return result;
    }

    private static void InvokeSoaRowMulticastVoid<T>(object receiver, T[] array, nint index)
    {
        Delegate[] targets = ((Delegate)receiver).GetInvocationList();
        nint[] entries = ResolveSoaRowMulticastTargets(targets);
        for (int i = 0; i < entries.Length; i++)
        {
            var call = (delegate* managed<object?, T[], nint, void>)entries[i];
            call(targets[i].SoaRowDelegateReceiver, array, index);
        }
    }

    private static TResult InvokeSoaRowMulticastValue<T, TResult>(object receiver, T[] array, nint index)
    {
        Delegate[] targets = ((Delegate)receiver).GetInvocationList();
        nint[] entries = ResolveSoaRowMulticastTargets(targets);
        TResult result = default!;
        for (int i = 0; i < entries.Length; i++)
        {
            var call = (delegate* managed<object?, T[], nint, TResult>)entries[i];
            result = call(targets[i].SoaRowDelegateReceiver, array, index);
        }
        return result;
    }

    private static T[] InvokeSoaRowAndValueMulticast<T, TValue>(
        object receiver, T[] array, nint index, TValue value, out nint resultIndex)
    {
        Delegate[] targets = ((Delegate)receiver).GetInvocationList();
        nint[] entries = ResolveSoaRowMulticastTargets(targets);
        T[] result = array;
        resultIndex = index;
        for (int i = 0; i < entries.Length; i++)
        {
            var call = (delegate* managed<object?, T[], nint, TValue, out nint, T[]>)entries[i];
            result = call(targets[i].SoaRowDelegateReceiver, array, index, value, out resultIndex);
        }
        return result;
    }

    private static void InvokeSoaRowAndValueMulticastVoid<T, TValue>(object receiver, T[] array, nint index, TValue value)
    {
        Delegate[] targets = ((Delegate)receiver).GetInvocationList();
        nint[] entries = ResolveSoaRowMulticastTargets(targets);
        for (int i = 0; i < entries.Length; i++)
        {
            var call = (delegate* managed<object?, T[], nint, TValue, void>)entries[i];
            call(targets[i].SoaRowDelegateReceiver, array, index, value);
        }
    }

    private static TResult InvokeSoaRowAndValueMulticastValue<T, TValue, TResult>(
        object receiver, T[] array, nint index, TValue value)
    {
        Delegate[] targets = ((Delegate)receiver).GetInvocationList();
        nint[] entries = ResolveSoaRowMulticastTargets(targets);
        TResult result = default!;
        for (int i = 0; i < entries.Length; i++)
        {
            var call = (delegate* managed<object?, T[], nint, TValue, TResult>)entries[i];
            result = call(targets[i].SoaRowDelegateReceiver, array, index, value);
        }
        return result;
    }

    private static T[]? InvokeSoaRowPairMulticast<T, TSecond>(
        object receiver, T[]? array, nint index, ref T raw, TSecond[]? second, nint secondIndex, ref TSecond secondRaw,
        out nint resultIndex, out ByReference resultRaw)
    {
        Delegate[] targets = ((Delegate)receiver).GetInvocationList();
        nint[] entries = ResolveSoaRowMulticastTargets(targets, SoaRowRefUncachedDelegatePair);
        T[]? result = array;
        resultIndex = index;
        resultRaw = default;
        for (int i = 0; i < entries.Length; i++)
        {
            var call = (delegate* managed<object?, T[]?, nint, ref T, TSecond[]?, nint, ref TSecond,
                out nint, out ByReference, T[]?>)entries[i];
            result = call(targets[i].SoaRowDelegateReceiver, array, index, ref raw, second, secondIndex, ref secondRaw,
                out resultIndex, out resultRaw);
        }
        return result;
    }

    private static void InvokeSoaRowPairMulticastVoid<T, TSecond>(
        object receiver, T[]? array, nint index, ref T raw, TSecond[]? second, nint secondIndex, ref TSecond secondRaw)
    {
        Delegate[] targets = ((Delegate)receiver).GetInvocationList();
        nint[] entries = ResolveSoaRowMulticastTargets(targets, SoaRowRefUncachedDelegatePair);
        for (int i = 0; i < entries.Length; i++)
        {
            var call = (delegate* managed<object?, T[]?, nint, ref T, TSecond[]?, nint, ref TSecond, void>)entries[i];
            call(targets[i].SoaRowDelegateReceiver, array, index, ref raw, second, secondIndex, ref secondRaw);
        }
    }

    private static TResult InvokeSoaRowPairMulticastValue<T, TSecond, TResult>(
        object receiver, T[]? array, nint index, ref T raw, TSecond[]? second, nint secondIndex, ref TSecond secondRaw)
    {
        Delegate[] targets = ((Delegate)receiver).GetInvocationList();
        nint[] entries = ResolveSoaRowMulticastTargets(targets, SoaRowRefUncachedDelegatePair);
        TResult result = default!;
        for (int i = 0; i < entries.Length; i++)
        {
            var call = (delegate* managed<object?, T[]?, nint, ref T, TSecond[]?, nint, ref TSecond, TResult>)entries[i];
            result = call(targets[i].SoaRowDelegateReceiver, array, index, ref raw, second, secondIndex, ref secondRaw);
        }
        return result;
    }

    // This lookup returns the specialized declaration descriptor. The existing
    // virtual lookup then uses the explicit receiver to select the override.
    private const int SoaOpenVirtualDeclaration = 5;
    private const int SoaOpenListDeclaration = 7;

    private static nint ResolveSoaOpenVirtualTarget(object callback, object receiver)
    {
        if (receiver is null)
            throw new NullReferenceException();
        nint declaration = ResolveVirtualFunctionPointer(ObjectHandleOnStack.Create(ref callback), SoaOpenVirtualDeclaration, 0);
        return ResolveSoaOpenTarget(receiver, declaration);
    }

    private static nint ResolveSoaOpenDelegateListTarget(object callback, object receiver)
    {
        if (receiver is null)
            throw new NullReferenceException();
        nint declaration = ResolveVirtualFunctionPointer(ObjectHandleOnStack.Create(ref callback), SoaOpenListDeclaration, 0);
        return ResolveSoaOpenTarget(receiver, declaration);
    }

    private static nint ResolveSoaOpenTarget(object receiver, nint declaration)
    {
        if ((declaration & SoaVersionedVirtualTag) != 0)
            return ResolveVirtualFunctionPointer(ObjectHandleOnStack.Create(ref receiver), 0, declaration & ~SoaVersionedVirtualTag);

        return VirtualFunctionPointer(receiver, 0, declaration);
    }

    private static T[] InvokeSoaOpenVirtual<T>(object callback, T[] array, nint index, object receiver, out nint resultIndex)
    {
        var call = (delegate* managed<object, T[], nint, out nint, T[]>)ResolveSoaOpenVirtualTarget(callback, receiver);
        return call(receiver, array, index, out resultIndex);
    }

    private static void InvokeSoaOpenVirtualVoid<T>(object callback, T[] array, nint index, object receiver)
    {
        var call = (delegate* managed<object, T[], nint, void>)ResolveSoaOpenVirtualTarget(callback, receiver);
        call(receiver, array, index);
    }

    private static TResult InvokeSoaOpenVirtualValue<T, TResult>(object callback, T[] array, nint index, object receiver)
    {
        var call = (delegate* managed<object, T[], nint, TResult>)ResolveSoaOpenVirtualTarget(callback, receiver);
        return call(receiver, array, index);
    }

    [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
    [LibraryImport(RuntimeHelpers.QCall)]
    private static unsafe partial IntPtr ResolveVirtualFunctionPointer(ObjectHandleOnStack obj, IntPtr classHandle, IntPtr methodHandle);

    [MethodImpl(MethodImplOptions.NoInlining)]
    [DebuggerHidden]
    private static IntPtr VirtualFunctionPointerSlow(object obj, IntPtr classHandle, IntPtr methodHandle)
    {
        IntPtr result = ResolveVirtualFunctionPointer(ObjectHandleOnStack.Create(ref obj), classHandle, methodHandle);
        s_virtualFunctionPointerCache.TrySet(new VirtualResolutionData(RuntimeHelpers.GetMethodTable(obj), classHandle, methodHandle), result);
        GC.KeepAlive(obj);
        return result;
    }

    [DebuggerHidden]
    private static IntPtr VirtualFunctionPointer(object? obj, IntPtr classHandle, IntPtr methodHandle)
    {
        if (classHandle == SoaRowRefUncachedDelegate || classHandle == SoaRowRefSharedOrdinaryMethod || classHandle == SoaManagedCalli ||
            classHandle == SoaVersionedDirect || classHandle == SoaVersionedShared ||
            ((nuint)classHandle > SoaVersionedDirect && (classHandle & SoaVersionedVirtualTag) != 0) ||
            (classHandle == SoaRowRefSharedMethod && obj is null))
            return ResolveVirtualFunctionPointer(ObjectHandleOnStack.Create(ref obj), classHandle, methodHandle);

        if (s_virtualFunctionPointerCache.TryGet(new VirtualResolutionData(RuntimeHelpers.GetMethodTable(obj!), classHandle, methodHandle), out IntPtr result))
        {
            return result;
        }
        return VirtualFunctionPointerSlow(obj!, classHandle, methodHandle);
    }

    [DebuggerHidden]
    private static IntPtr VirtualFunctionPointer_Dynamic(object? obj, ref VirtualFunctionPointerArgs virtualFunctionPointerArgs)
    {
        IntPtr classHandle = virtualFunctionPointerArgs.classHnd;
        IntPtr methodHandle = virtualFunctionPointerArgs.methodHnd;

        if (classHandle == SoaRowRefUncachedDelegate || classHandle == SoaRowRefSharedOrdinaryMethod || classHandle == SoaManagedCalli ||
            classHandle == SoaVersionedDirect || classHandle == SoaVersionedShared ||
            ((nuint)classHandle > SoaVersionedDirect && (classHandle & SoaVersionedVirtualTag) != 0) ||
            (classHandle == SoaRowRefSharedMethod && obj is null))
            return ResolveVirtualFunctionPointer(ObjectHandleOnStack.Create(ref obj), classHandle, methodHandle);

        if (s_virtualFunctionPointerCache.TryGet(new VirtualResolutionData(RuntimeHelpers.GetMethodTable(obj!), classHandle, methodHandle), out IntPtr result))
        {
            return result;
        }
        return VirtualFunctionPointerSlow(obj!, classHandle, methodHandle);
    }
}
