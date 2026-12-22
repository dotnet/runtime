// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

using Internal.JitInterface;
using Internal.Pgo;
using Internal.Text;
using Internal.TypeSystem;

namespace ILCompiler.DependencyAnalysis.ReadyToRun
{
    public sealed class PgoInstrumentationSchemaTableNode : HeaderTableNode
    {
        public sealed class Entry
        {
            internal Entry(byte[] data) => Data = data;

            internal readonly byte[] Data;
            internal int Index;
        }

        private readonly Dictionary<byte[], Entry> _entries = new(ByteArrayComparer.Instance);
        private readonly Dictionary<(MethodDesc Method, Entry Schema), PrecodeHelperImport> _imports = new();
        private Entry[] _orderedEntries;

        // The runtime looks up records by (kind, IL offset, other), so a schema with duplicate keys
        // cannot be used. Validating here keeps the per-method check out of the runtime's load path.
        internal static bool HasDuplicateRecords(ReadOnlySpan<PgoInstrumentationSchema> schema)
        {
            HashSet<(PgoInstrumentationKind, int, int)> keys = new(schema.Length);
            foreach (ref readonly PgoInstrumentationSchema record in schema)
            {
                if (!keys.Add((record.InstrumentationKind, record.ILOffset, record.Other)))
                    return true;
            }

            return false;
        }

        internal static void Layout(Span<PgoInstrumentationSchema> schema, int pointerSize)
        {
            int offset = 0;
            foreach (ref PgoInstrumentationSchema record in schema)
            {
                int size = record.InstrumentationKind switch
                {
                    PgoInstrumentationKind.BasicBlockLongCount or PgoInstrumentationKind.EdgeLongCount or
                        PgoInstrumentationKind.ValueHistogramLongCount or PgoInstrumentationKind.HandleHistogramLongCount => sizeof(long),
                    PgoInstrumentationKind.ValueHistogram => sizeof(int),
                    PgoInstrumentationKind.HandleHistogramTypes or PgoInstrumentationKind.HandleHistogramMethods => pointerSize,
                    _ => throw new NotSupportedException($"Unsupported R2R instrumentation kind: {record.InstrumentationKind}"),
                };
                if (record.Count <= 0)
                    throw new InvalidOperationException($"Invalid R2R instrumentation count: {record.Count}");
                offset = checked((offset + size - 1) & -size);
                record.Offset = new IntPtr(offset);
                offset = checked(offset + size * record.Count);
            }
        }

        public Entry Add(ReadOnlySpan<PgoInstrumentationSchema> schema)
        {
            byte[] data = new byte[checked(4 + schema.Length * 16)];
            BinaryPrimitives.WriteInt32LittleEndian(data, schema.Length);
            for (int i = 0; i < schema.Length; i++)
            {
                PgoInstrumentationSchema record = schema[i];
                Span<byte> output = data.AsSpan(4 + i * 16, 16);
                BinaryPrimitives.WriteUInt32LittleEndian(output, (uint)record.InstrumentationKind);
                BinaryPrimitives.WriteInt32LittleEndian(output.Slice(4), record.ILOffset);
                BinaryPrimitives.WriteInt32LittleEndian(output.Slice(8), record.Count);
                BinaryPrimitives.WriteInt32LittleEndian(output.Slice(12), record.Other);
            }

            lock (_entries)
            {
                if (!_entries.TryGetValue(data, out Entry entry))
                {
                    // Indices are assigned when the table is ordered; a later entry would alias index 0.
                    if (_orderedEntries is not null)
                        throw new InvalidOperationException("PGO instrumentation schemas cannot be added after the table is ordered.");

                    entry = new Entry(data);
                    _entries.Add(data, entry);
                }

                return entry;
            }
        }

        public PrecodeHelperImport GetImport(NodeFactory factory, MethodWithToken method, Entry schema)
        {
            lock (_entries)
            {
                if (!_imports.TryGetValue((method.Method, schema), out PrecodeHelperImport import))
                {
                    import = new PrecodeHelperImport(factory, new PgoInstrumentationDataSignature(method, this, schema));
                    _imports.Add((method.Method, schema), import);
                }

                return import;
            }
        }

        private void OrderEntries()
        {
            lock (_entries)
            {
                if (_orderedEntries is not null)
                    return;
                _orderedEntries = new Entry[_entries.Count];
                _entries.Values.CopyTo(_orderedEntries, 0);
                Array.Sort(_orderedEntries, (a, b) => a.Data.AsSpan().SequenceCompareTo(b.Data));
                for (int i = 0; i < _orderedEntries.Length; i++)
                    _orderedEntries[i].Index = i;
            }
        }

        public int GetIndex(Entry entry)
        {
            OrderEntries();
            return entry.Index;
        }

        internal byte[] Encode()
        {
            OrderEntries();
            int offset = checked(8 + (_orderedEntries.Length + 1) * 4);
            int length = offset;
            foreach (Entry entry in _orderedEntries)
                length = checked(length + entry.Data.Length);
            byte[] data = new byte[length];
            BinaryPrimitives.WriteInt32LittleEndian(data, 1);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), _orderedEntries.Length);
            for (int i = 0; i < _orderedEntries.Length; i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8 + i * 4), offset);
                _orderedEntries[i].Data.CopyTo(data, offset);
                offset += _orderedEntries[i].Data.Length;
            }
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8 + _orderedEntries.Length * 4), offset);

            return data;
        }

        public override ObjectData GetData(NodeFactory factory, bool relocsOnly = false)
        {
            return new ObjectData(relocsOnly ? Array.Empty<byte>() : Encode(),
                Array.Empty<Relocation>(), 4, [this]);
        }

        public override int ClassCode => 1887299453;

        public override void AppendMangledName(NameMangler nameMangler, Utf8StringBuilder sb)
        {
            sb.Append(nameMangler.CompilationUnitPrefix);
            sb.Append("__PgoInstrumentationSchemas"u8);
        }
    }
}
