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
    // The table is direct-mapped and keyed by object identity, not content: strings are immutable, so the same object
    // always has the same content, and the identity hash costs the same for any length. Two equal strings in different
    // objects take a slot each, and two strings whose identity hashes share the low bits evict each other.
    internal sealed class JSStringCache
    {
        internal const int MaxLength = 64;
        private const int IdBits = 10;
        private const int Size = 1 << IdBits;

        private readonly string?[] _values = new string?[Size];
        // strings seen once, which went by value: the next time the same object comes it gets a slot
        private readonly string?[] _candidates = new string?[Size];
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

        // Returns false when the string goes by value this time. A string is cached the second time it's seen: the first
        // time only its reference is kept in _candidates, so strings sent once never take a handle or evict a cached one.
        internal bool TryLookup(string value, out IntPtr handle, out int token)
        {
            int id = RuntimeHelpers.GetHashCode(value) & (Size - 1);
            if (!ReferenceEquals(_values[id], value))
            {
                if (!ReferenceEquals(_candidates[id], value))
                {
                    _candidates[id] = value;
                    handle = default;
                    token = default;
                    return false;
                }
                _candidates[id] = null;
                if (_values[id] != null)
                {
                    if (_evictedCount == _evicted.Length)
                    {
                        Array.Resize(ref _evicted, _evicted.Length * 2);
                    }
                    _evicted[_evictedCount++] = _handles[id];
                }
                _values[id] = value;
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
