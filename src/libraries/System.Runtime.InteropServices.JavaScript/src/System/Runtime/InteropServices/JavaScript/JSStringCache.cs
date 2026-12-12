// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime.InteropServices.JavaScript
{
    // Caches short strings that C# sends to JS, so that repeated strings are not copied and decoded on every call.
    // Each cached string has a slot with a GCHandle to the string and a token (generation << IdBits | id).
    // The argument carries both: MarshalerKind.StringHandle, the GCHandle in IntPtrValue and the token in CacheToken.
    // JS keeps the decoded string per slot and returns it when the token matches. Otherwise it reads the characters
    // straight from the managed string through the GCHandle, so JS never depends on having seen an earlier call.
    // Keep in sync with marshalStringHandleToJs in marshal-to-js.ts.
    //
    // The table is keyed by object identity, not content: strings are immutable, so the same object always has the same
    // content, and the identity hash costs the same for any length. Two equal strings in different objects take a slot
    // each. It is set-associative: the hash picks a set of Ways adjacent slots, and a lookup checks all of them, so
    // strings only evict each other when more than Ways of them pick the same set.
    //
    // A string gets a slot right away while its set has a free way. Once the set is full, it gets one only the second
    // time it's seen: the first time it goes by value and is remembered as one of the set's Ways candidates, so strings
    // sent once don't evict cached ones.
    internal sealed class JSStringCache
    {
        internal const int MaxLength = 64;
        private const int IdBits = 10;
        private const int Size = 1 << IdBits;
        private const int WayBits = 2;
        private const int Ways = 1 << WayBits; // TryLookup checks the ways one by one, unrolled for 4

        private readonly string?[] _values = new string?[Size];
        // per set, Ways strings seen once while the set was full, in the same layout as _values
        private readonly string?[] _candidates = new string?[Size];
        // per set, the way to replace next and the candidate to replace next: round-robin, so a hit writes nothing
        private readonly byte[] _nextVictim = new byte[Size >> WayBits];
        private readonly byte[] _nextCandidate = new byte[Size >> WayBits];
        private readonly IntPtr[] _handles = new IntPtr[Size];
        // generation starts at 1, so a token is never 0, which is what JS has for a slot it never saw
        private readonly int[] _tokens = new int[Size];
        // Handles of evicted strings. An argument of the call being marshaled may still carry one and JS reads it
        // only after marshaling, so they are freed when the next call starts.
        private IntPtr[] _evicted = new IntPtr[16];
        // read by JSMarshalerArgument.Initialize() on every call, so it checks a field instead of making a call
        internal int _evictedCount;

        // Called from JSMarshalerArgument.Initialize(), at the start of every generated JSImport stub, when _evictedCount
        // isn't 0. By then JS has read every argument of the previous call, or that call never reached JS.
        internal void FreeEvicted()
        {
            for (int i = 0; i < _evictedCount; i++)
            {
                GCHandle.FromIntPtr(_evicted[i]).Free();
            }
            _evictedCount = 0;
        }

        // Returns false when the string goes by value this time.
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
                    // the set is full: admit the string only if it's one of the set's candidates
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
