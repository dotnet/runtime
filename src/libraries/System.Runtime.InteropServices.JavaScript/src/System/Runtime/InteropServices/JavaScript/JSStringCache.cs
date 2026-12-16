// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime.InteropServices.JavaScript
{
    // Caches short strings that C# sends to JS, so repeated strings aren't copied and decoded on every call.
    // Keep in sync with marshalStringHandleToJs in marshal-to-js.ts.
    internal sealed class JSStringCache
    {
        internal const int MaxLength = 64;
        private const int IdBits = 10;
        private const int Size = 1 << IdBits;
        private const int WayBits = 2;
        private const int Ways = 1 << WayBits; // TryLookup is unrolled for 4

        private readonly string?[] _values = new string?[Size];
        // strings seen once while their set was full, admitted if seen again
        private readonly string?[] _candidates = new string?[Size];
        private readonly byte[] _nextVictim = new byte[Size >> WayBits];
        private readonly byte[] _nextCandidate = new byte[Size >> WayBits];
        private readonly IntPtr[] _handles = new IntPtr[Size];
        // generation << IdBits | id; generation starts at 1, because JS has 0 for a slot it never saw
        private readonly int[] _tokens = new int[Size];
        // freed when the next call starts, because an argument of the call being marshaled may still carry one
        private IntPtr[] _evicted = new IntPtr[16];
        internal int _evictedCount;

        internal void FreeEvicted()
        {
            for (int i = 0; i < _evictedCount; i++)
            {
                GCHandle.FromIntPtr(_evicted[i]).Free();
            }
            _evictedCount = 0;
        }

        // Finds or admits the string; false means it goes by value this time.
        internal bool TryLookup(string value, out IntPtr handle, out int token)
        {
            int first = RuntimeHelpers.GetHashCode(value) & (Size - 1) & ~(Ways - 1);
            string?[] values = _values;
            int id;
            if (ReferenceEquals(values[first], value))
            {
                id = first;
            }
            else if (ReferenceEquals(values[first + 1], value))
            {
                id = first + 1;
            }
            else if (ReferenceEquals(values[first + 2], value))
            {
                id = first + 2;
            }
            else if (ReferenceEquals(values[first + 3], value))
            {
                id = first + 3;
            }
            else
            {
                int set = first >> WayBits;
                id = first + _nextVictim[set];
                if (values[id] != null)
                {
                    // the set is full
                    string?[] candidates = _candidates;
                    int candidate;
                    if (ReferenceEquals(candidates[first], value))
                    {
                        candidate = first;
                    }
                    else if (ReferenceEquals(candidates[first + 1], value))
                    {
                        candidate = first + 1;
                    }
                    else if (ReferenceEquals(candidates[first + 2], value))
                    {
                        candidate = first + 2;
                    }
                    else if (ReferenceEquals(candidates[first + 3], value))
                    {
                        candidate = first + 3;
                    }
                    else
                    {
                        candidates[first + _nextCandidate[set]] = value;
                        _nextCandidate[set] = (byte)((_nextCandidate[set] + 1) & (Ways - 1));
                        handle = default;
                        token = default;
                        return false;
                    }
                    candidates[candidate] = null;

                    if (_evictedCount == _evicted.Length)
                    {
                        Array.Resize(ref _evicted, _evicted.Length * 2);
                    }
                    _evicted[_evictedCount++] = _handles[id];
                }
                _nextVictim[set] = (byte)((_nextVictim[set] + 1) & (Ways - 1));
                values[id] = value;
                _handles[id] = GCHandle.ToIntPtr(GCHandle.Alloc(value, GCHandleType.Normal));
                _tokens[id] = (((_tokens[id] >> IdBits) + 1) << IdBits) | id;
            }
            handle = _handles[id];
            token = _tokens[id];
            return true;
        }

        internal void FreeAll()
        {
            FreeEvicted();
            Array.Clear(_candidates);
            for (int id = 0; id < Size; id++)
            {
                if (_values[id] != null)
                {
                    GCHandle.FromIntPtr(_handles[id]).Free();
                    _values[id] = null;
                    _handles[id] = IntPtr.Zero;
                }
            }
        }
    }
}
