// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;

namespace System.Runtime.InteropServices.JavaScript
{
    // Caches short strings that C# sends to JS, so that repeated strings are not copied and decoded on every call.
    // Each cached string has a slot with a GCHandle to the string and a token (generation << IdBits | id).
    // The argument carries both: MarshalerKind.StringHandle, the GCHandle in IntPtrValue and the token in CacheToken.
    // JS keeps the decoded string per slot and returns it when the token matches. Otherwise it reads the characters
    // straight from the managed string through the GCHandle, so JS never depends on having seen an earlier call.
    // Keep in sync with marshalStringHandleToJs in marshal-to-js.ts.
    internal sealed class JSStringCache
    {
        internal const int MaxLength = 64;
        private const int IdBits = 10;
        private const int Size = 1 << IdBits; // slot 0 is the sentinel of the LRU ring, ids are 1..Size-1

        private readonly Dictionary<string, int> _ids = new Dictionary<string, int>(Size);
        private readonly string?[] _values = new string?[Size];
        private readonly IntPtr[] _handles = new IntPtr[Size];
        private readonly int[] _tokens = new int[Size];
        // LRU ring through the sentinel: _next[0] is the most recently used slot, _prev[0] the least recently used
        private readonly short[] _prev = new short[Size];
        private readonly short[] _next = new short[Size];
        // Handles of evicted strings. An argument of the call being marshaled may still carry one and JS reads it
        // only after marshaling, so they are freed when the next call starts.
        private readonly List<IntPtr> _toFree = new List<IntPtr>();

        public JSStringCache()
        {
            for (int i = 0; i < Size; i++)
            {
                _next[i] = (short)((i + 1) & (Size - 1));
                _prev[i] = (short)((i - 1) & (Size - 1));
            }
        }

        // Called from JSMarshalerArgument.Initialize(), at the start of every generated JSImport stub.
        // By then JS has read every argument of the previous call, or that call never reached JS.
        internal void BeginCall()
        {
            if (_toFree.Count == 0)
            {
                return;
            }
            foreach (IntPtr handle in _toFree)
            {
                GCHandle.FromIntPtr(handle).Free();
            }
            _toFree.Clear();
        }

        internal void Lookup(string value, out IntPtr handle, out int token)
        {
            if (!_ids.TryGetValue(value, out int id))
            {
                id = _prev[0];
                string? old = _values[id];
                if (old != null)
                {
                    _ids.Remove(old);
                    _toFree.Add(_handles[id]);
                }
                _values[id] = value;
                _ids.Add(value, id);
                _handles[id] = GCHandle.ToIntPtr(GCHandle.Alloc(value, GCHandleType.Normal));
                _tokens[id] = (((_tokens[id] >> IdBits) + 1) << IdBits) | id;
            }
            MoveToFront(id);
            handle = _handles[id];
            token = _tokens[id];
        }

        private void MoveToFront(int id)
        {
            if (_next[0] == id)
            {
                return;
            }
            _next[_prev[id]] = _next[id];
            _prev[_next[id]] = _prev[id];
            _next[id] = _next[0];
            _prev[id] = 0;
            _prev[_next[0]] = (short)id;
            _next[0] = (short)id;
        }

        internal void FreeAll()
        {
            BeginCall();
            for (int id = 1; id < Size; id++)
            {
                if (_values[id] != null)
                {
                    GCHandle.FromIntPtr(_handles[id]).Free();
                    _values[id] = null;
                    _handles[id] = IntPtr.Zero;
                }
            }
            _ids.Clear();
        }
    }
}
