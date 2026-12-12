// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization.DataContracts;

namespace System.Runtime.Serialization
{
    internal sealed class ContextAwareDataContractIndex<TContract>
        where TContract : class
    {
        private (TContract? strong, WeakReference<TContract>? weak)[] _contracts;
        private ConditionalWeakTable<Type, List<TContract>> _keepAlive;

        public int Length => _contracts.Length;

        public ContextAwareDataContractIndex(int size)
        {
            _contracts = new (TContract?, WeakReference<TContract>?)[size];
            _keepAlive = new ConditionalWeakTable<Type, List<TContract>>();
        }

        public TContract? GetItem(int index) => _contracts[index].strong ?? (_contracts[index].weak?.TryGetTarget(out TContract? ret) == true ? ret : null);

        // Callers must hold the lock that also guards Resize, or a write to a replaced array leaves an orphaned keep-alive entry
        public void SetItem(int index, Type underlyingType, TContract dataContract)
        {
            // Check for unloadability to decide how to store the value
            if (!underlyingType.IsCollectible)
            {
                _contracts[index].strong = dataContract;
            }
            else
            {
                _contracts[index].weak = new WeakReference<TContract>(dataContract);
                // Several ids can share an underlying type, e.g. T and Nullable<T>
                _keepAlive.GetOrCreateValue(underlyingType).Add(dataContract);
            }
        }

        public void Resize(int newSize)
        {
            Array.Resize<(TContract?, WeakReference<TContract>?)>(ref _contracts, newSize);
        }
    }

    internal sealed class ContextAwareDictionary<TKey, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TValue>
        where TKey : Type
        where TValue : class?
    {
        private readonly ConcurrentDictionary<TKey, TValue> _fastDictionary = new();
        private readonly ConditionalWeakTable<TKey, TValue> _collectibleTable = new();


        internal TValue GetOrAdd(TKey t, Func<TKey, TValue> f)
        {
            TValue? ret;

            // The fast and most common default case
            if (_fastDictionary.TryGetValue(t, out ret))
                return ret;

            // Common case for collectible contexts
            if (_collectibleTable.TryGetValue(t, out ret))
                return ret;

            // Not found. Do the slower work of creating the value in the correct collection.

            // Non-collectible types use the default table
            if (!t.IsCollectible)
            {
                // The create delegate here could be quite expensive. ConcurrentDictionary semantics would let use
                // do this without a lock and not corrupt the dictionary, but the delegate still might be called multiple
                // times. So we use a lock to ensure the delegate is only called once. Keep the lock off the hot path.
                if (!_fastDictionary.TryGetValue(t, out ret))
                {
                    lock (_fastDictionary)
                    {
                        return _fastDictionary.GetOrAdd(t, f);
                    }
                }
            }

            // Collectible load contexts should use the ConditionalWeakTable so they can be unloaded
            else
            {
                if (!_collectibleTable.TryGetValue(t, out ret))
                {
                    lock (_collectibleTable)
                    {
                        return _collectibleTable.GetValue(t, k => f(k));
                    }
                }
            }

            return ret;
        }
    }
}
