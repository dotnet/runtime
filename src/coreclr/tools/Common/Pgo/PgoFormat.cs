// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;

namespace Internal.Pgo
{
    public enum PgoInstrumentationKind
    {
        // This must be kept in sync with PgoInstrumentationKind in corjit.h
        // New InstrumentationKinds should receive corresponding merging logic in
        // PgoSchemeMergeComparer and the MergeInSchemaElem functions below

        // Schema data types
        None = 0,
        FourByte = 1,
        EightByte = 2,
        TypeHandle = 3,
        MethodHandle = 4,

        // Mask of all schema data types
        MarshalMask = 0xF,

        // ExcessAlignment
        Align4Byte = 0x10,
        Align8Byte = 0x20,
        AlignPointer = 0x30,

        // Mask of all schema data types
        AlignMask = 0x30,

        DescriptorMin = 0x40,
        DescriptorMask = ~(MarshalMask | AlignMask),

        Done = None, // All instrumentation schemas must end with a record which is "Done"
        BasicBlockIntCount = (DescriptorMin * 1) | FourByte, // basic block counter using unsigned 4 byte int
        BasicBlockLongCount = (DescriptorMin * 1) | EightByte, // basic block counter using unsigned 8 byte int
        HandleHistogramIntCount = (DescriptorMin * 2) | FourByte | AlignPointer, // 4 byte counter that is part of a type histogram. Aligned to match ClassProfile32's alignment.
        HandleHistogramLongCount = (DescriptorMin * 2) | EightByte, // 8 byte counter that is part of a type histogram
        HandleHistogramTypes = (DescriptorMin * 3) | TypeHandle, // TypeHandle that is part of a type histogram
        HandleHistogramMethods = (DescriptorMin * 3) | MethodHandle, // TypeHandle that is part of a type histogram
        Version = (DescriptorMin * 4) | None, // Version is encoded in the Other field of the schema
        NumRuns = (DescriptorMin * 5) | None, // Number of runs is encoded in the Other field of the schema
        EdgeIntCount = (DescriptorMin * 6) | FourByte, // edge counter using unsigned 4 byte int
        EdgeLongCount = (DescriptorMin * 6) | EightByte, // edge counter using unsigned 8 byte int
        GetLikelyClass = (DescriptorMin * 7) | TypeHandle, // Compressed get likely class data
        GetLikelyMethod = (DescriptorMin * 7) | MethodHandle, // Compressed get likely method data

        // Same as type/method histograms, but for generic integer values.
        // Values are recorded as 32-bit ints on all targets (wider values are truncated).
        ValueHistogramIntCount = (DescriptorMin * 8) | FourByte | AlignPointer,
        ValueHistogramLongCount = (DescriptorMin * 8) | EightByte,
        ValueHistogram = (DescriptorMin * 9) | FourByte, // Was EightByte before MIBC format version 1.1
    }

    public interface IPgoSchemaDataLoader<TType, TMethod>
    {
        TType TypeFromLong(long input);
        TMethod MethodFromLong(long input);
    }

    public interface IPgoEncodedValueEmitter<TType, TMethod>
    {
        void EmitType(TType type, TType previousValue);
        void EmitMethod(TMethod method, TMethod previousValue);
        void EmitLong(long value, long previousValue);
        bool EmitDone();
    }

    public struct PgoSchemaElem
    {
        public PgoInstrumentationKind InstrumentationKind;
        public int ILOffset;
        public int Count;
        public int Other;

        // Data is normally stored as a long
        // but for Types/Method/Fields/conditions where Count > 1
        // the DataObject field is used instead
        public long DataLong;
        public Array DataObject;

        public bool DataHeldInDataLong => (Count == 1 &&
                            (((InstrumentationKind & PgoInstrumentationKind.MarshalMask) == PgoInstrumentationKind.FourByte) ||
                            ((InstrumentationKind & PgoInstrumentationKind.MarshalMask) == PgoInstrumentationKind.EightByte)));

        public override string ToString() => $"{InstrumentationKind} @ {ILOffset} Count = {Count} DataLong = {DataLong}";
    }

    // Flags stored in 'Other' field of TypeHandleHistogram*Count entries.
    [Flags]
    public enum ClassProfileFlags : uint
    {
        IsInterface = 0x40000000,
        IsClass = 0x80000000,
    }

    public class PgoProcessor
    {
        private enum InstrumentationDataProcessingState
        {
            Done = 0,
            ILOffset = 0x1,
            Type = 0x2,
            Count = 0x4,
            Other = 0x8,
            UpdateProcessMask = 0xF,
            UpdateProcessMaskFlag = 0x100,
        }

        private const long SIGN_MASK_ONEBYTE_64BIT = unchecked((long)0xffffffffffffffc0L);
        private const long SIGN_MASK_TWOBYTE_64BIT = unchecked((long)0xffffffffffffe000L);
        private const long SIGN_MASK_FOURBYTE_64BIT = unchecked((long)0xffffffff80000000L);

        public class PgoEncodedCompressedIntParser : IEnumerable<long>, IEnumerator<long>
        {
            private long _current;
            private byte[] _bytes;

            public PgoEncodedCompressedIntParser(byte[] bytes, int startOffset)
            {
                _bytes = bytes;
                Offset = startOffset;
            }

            public int Offset { get; private set; }

            public long Current => _current;

            object IEnumerator.Current => throw new NotImplementedException();

            public PgoEncodedCompressedIntParser GetEnumerator() => this;

            public bool MoveNext()
            {
                byte[] bytes = _bytes;
                int offset = Offset;
                if (offset >= _bytes.Length)
                    return false;

                // This logic is a variant on CorSigUncompressSignedInt which allows for the full range of an int64_t
                long signedInt;
                if ((bytes[offset] & 0x80) == 0x0) // 0??? ????
                {
                    int shiftedInt = bytes[offset];
                    signedInt = shiftedInt >> 1;
                    if ((shiftedInt & 1) != 0)
                    {
                        signedInt |= SIGN_MASK_ONEBYTE_64BIT;
                    }
                    offset += 1;
                }
                else if ((bytes[offset] & 0xC0) == 0x80) // 10?? ????
                {
                    int shiftedInt = (bytes[offset] & 0x3f) << 8 | bytes[offset + 1];
                    signedInt = shiftedInt >> 1;
                    if ((shiftedInt & 1) != 0)
                        signedInt |= SIGN_MASK_TWOBYTE_64BIT;

                    offset += 2;
                }
                else if ((bytes[offset]) == 0xC1) // 8 byte specifier
                {
                    signedInt = BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(offset + 1, sizeof(long)));
                    offset += 9;
                }
                else
                {
                    signedInt = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset + 1, sizeof(int)));
                    offset += 5;
                }

                Offset = offset;
                _current = signedInt;
                return true;
            }

            void IDisposable.Dispose() { }
            IEnumerator<long> IEnumerable<long>.GetEnumerator() => this;
            IEnumerator IEnumerable.GetEnumerator() => this;
            void IEnumerator.Reset() => throw new NotImplementedException();
        }

        public static IEnumerable<byte> PgoEncodedCompressedLongGenerator(IEnumerable<long> input)
        {
            foreach (long value in input)
            {
                byte isSigned = 0;
                // This function is modeled on CorSigCompressSignedInt, but differs in that
                // it handles arbitrary int64 values, not just a subset
                if (value < 0)
                    isSigned = 1;

                if ((value & SIGN_MASK_ONEBYTE_64BIT) == 0 || (value & SIGN_MASK_ONEBYTE_64BIT) == SIGN_MASK_ONEBYTE_64BIT)
                {
                    yield return (byte)((byte)((value & ~SIGN_MASK_ONEBYTE_64BIT) << 1 | isSigned));
                }
                else if ((value & SIGN_MASK_TWOBYTE_64BIT) == 0 || (value & SIGN_MASK_TWOBYTE_64BIT) == SIGN_MASK_TWOBYTE_64BIT)
                {
                    int iData = (int)((value & ~SIGN_MASK_TWOBYTE_64BIT) << 1 | isSigned);
                    yield return (byte)((iData >> 8) | 0x80);
                    yield return (byte)(iData & 0xff);
                }
                else if ((value & SIGN_MASK_FOURBYTE_64BIT) == 0 || (value & SIGN_MASK_FOURBYTE_64BIT) == SIGN_MASK_FOURBYTE_64BIT)
                {
                    // Unlike CorSigCompressSignedInt, this just writes a header byte
                    // then 4 bytes, ignoring the whole signed bit detail
                    yield return 0xC0;
                    yield return (byte)((value >> 24) & 0xff);
                    yield return (byte)((value >> 16) & 0xff);
                    yield return (byte)((value >> 8) & 0xff);
                    yield return (byte)((value >> 0) & 0xff);
                }
                else
                {
                    // Unlike CorSigCompressSignedInt, this just writes a header byte
                    // then 8 bytes, ignoring the whole signed bit detail
                    yield return 0xC1;
                    yield return (byte)((value >> 56) & 0xff);
                    yield return (byte)((value >> 48) & 0xff);
                    yield return (byte)((value >> 40) & 0xff);
                    yield return (byte)((value >> 32) & 0xff);
                    yield return (byte)((value >> 24) & 0xff);
                    yield return (byte)((value >> 16) & 0xff);
                    yield return (byte)((value >> 8) & 0xff);
                    yield return (byte)((value >> 0) & 0xff);
                }
            }
        }

        public static IEnumerable<PgoSchemaElem> ParsePgoData<TType, TMethod>(IPgoSchemaDataLoader<TType, TMethod> dataProvider, IEnumerable<long> inputDataStream, bool longsAreCompressed)
        {
            int dataCountToRead = 0;
            PgoSchemaElem curSchema = default(PgoSchemaElem);
            InstrumentationDataProcessingState processingState = InstrumentationDataProcessingState.UpdateProcessMaskFlag;
            long lastDataValue = 0;
            long lastTypeValue = 0;
            long lastMethodValue = 0;

            foreach (long value in inputDataStream)
            {
                if (dataCountToRead > 0)
                {
                    if (curSchema.DataHeldInDataLong)
                    {
                        if (longsAreCompressed)
                            lastDataValue += value;
                        else
                            lastDataValue = value;
                        curSchema.DataLong = lastDataValue;
                    }
                    else
                    {
                        int dataIndex = curSchema.Count - dataCountToRead;
                        switch (curSchema.InstrumentationKind & PgoInstrumentationKind.MarshalMask)
                        {
                            case PgoInstrumentationKind.FourByte:
                                if (longsAreCompressed)
                                    lastDataValue += value;
                                else
                                    lastDataValue = value;
                                ((int[])curSchema.DataObject)[dataIndex] = checked((int)lastDataValue);
                                break;

                            case PgoInstrumentationKind.EightByte:
                                if (longsAreCompressed)
                                    lastDataValue += value;
                                else
                                    lastDataValue = value;
                                ((long[])curSchema.DataObject)[dataIndex] = lastDataValue;
                                break;

                            case PgoInstrumentationKind.TypeHandle:
                                if (longsAreCompressed)
                                    lastTypeValue += value;
                                else
                                    lastTypeValue = value;
                                ((TType[])curSchema.DataObject)[dataIndex] = dataProvider.TypeFromLong(lastTypeValue);
                                break;

                            case PgoInstrumentationKind.MethodHandle:
                                if (longsAreCompressed)
                                    lastMethodValue += value;
                                else
                                    lastMethodValue = value;
                                ((TMethod[])curSchema.DataObject)[dataIndex] = dataProvider.MethodFromLong(lastMethodValue);
                                break;
                        }
                    }
                    dataCountToRead--;
                    if (dataCountToRead == 0)
                    {
                        yield return curSchema;
                        curSchema.DataLong = 0;
                        curSchema.DataObject = null;
                    }
                    continue;
                }

                if (processingState == InstrumentationDataProcessingState.UpdateProcessMaskFlag)
                {
                    processingState = (InstrumentationDataProcessingState)value;
                    continue;
                }

                if ((processingState & InstrumentationDataProcessingState.ILOffset) == InstrumentationDataProcessingState.ILOffset)
                {
                    if (longsAreCompressed)
                        curSchema.ILOffset = checked((int)(value + (long)curSchema.ILOffset));
                    else
                        curSchema.ILOffset = checked((int)value);

                    processingState &= ~InstrumentationDataProcessingState.ILOffset;
                }
                else if ((processingState & InstrumentationDataProcessingState.Type) == InstrumentationDataProcessingState.Type)
                {
                    if (longsAreCompressed)
                        curSchema.InstrumentationKind = (PgoInstrumentationKind)(((int)(curSchema.InstrumentationKind)) + checked((int)value));
                    else
                        curSchema.InstrumentationKind = (PgoInstrumentationKind)value;

                    processingState &= ~InstrumentationDataProcessingState.Type;
                }
                else if ((processingState & InstrumentationDataProcessingState.Count) == InstrumentationDataProcessingState.Count)
                {
                    if (longsAreCompressed)
                        curSchema.Count = checked((int)(value + (long)curSchema.Count));
                    else
                        curSchema.Count = checked((int)value);
                    processingState &= ~InstrumentationDataProcessingState.Count;
                }
                else if ((processingState & InstrumentationDataProcessingState.Other) == InstrumentationDataProcessingState.Other)
                {
                    if (longsAreCompressed)
                        curSchema.Other = checked((int)(value + (long)curSchema.Other));
                    else
                        curSchema.Other = checked((int)value);
                    processingState &= ~InstrumentationDataProcessingState.Other;
                }

                if (processingState == InstrumentationDataProcessingState.Done)
                {
                    processingState = InstrumentationDataProcessingState.UpdateProcessMaskFlag;

                    if (curSchema.InstrumentationKind == PgoInstrumentationKind.Done)
                    {
                        yield break;
                    }

                    switch (curSchema.InstrumentationKind & PgoInstrumentationKind.MarshalMask)
                    {
                        case PgoInstrumentationKind.None:
                            yield return curSchema;
                            break;

                        case PgoInstrumentationKind.FourByte:
                            if (curSchema.Count > 1)
                            {
                                curSchema.DataObject = new int[curSchema.Count];
                            }
                            dataCountToRead = curSchema.Count;
                            break;
                        case PgoInstrumentationKind.EightByte:
                            if (curSchema.Count > 1)
                            {
                                curSchema.DataObject = new long[curSchema.Count];
                            }
                            dataCountToRead = curSchema.Count;
                            break;
                        case PgoInstrumentationKind.TypeHandle:
                            curSchema.DataObject = new TType[curSchema.Count];
                            dataCountToRead = curSchema.Count;
                            break;
                        case PgoInstrumentationKind.MethodHandle:
                            curSchema.DataObject = new TMethod[curSchema.Count];
                            dataCountToRead = curSchema.Count;
                            break;
                        default:
                            throw new Exception("Unknown Type");
                    }
                }
            }

            throw new Exception("Partial Instrumentation Data");
        }

        public static void EncodePgoData<TType, TMethod>(IEnumerable<PgoSchemaElem> schemas, IPgoEncodedValueEmitter<TType, TMethod> valueEmitter, bool emitAllElementsUnconditionally)
        {
            PgoSchemaElem prevSchema = default(PgoSchemaElem);
            TType prevEmittedType = default(TType);
            TMethod prevEmittedMethod = default(TMethod);
            long prevEmittedIntData = 0;

            foreach (PgoSchemaElem schema in schemas)
            {
                int ilOffsetDiff = schema.ILOffset - prevSchema.ILOffset;
                int OtherDiff = schema.Other - prevSchema.Other;
                int CountDiff = schema.Count - prevSchema.Count;
                int TypeDiff = (int)schema.InstrumentationKind - (int)prevSchema.InstrumentationKind;

                InstrumentationDataProcessingState modifyMask = (InstrumentationDataProcessingState)0;

                if (!emitAllElementsUnconditionally)
                {
                    if (ilOffsetDiff != 0)
                        modifyMask |= InstrumentationDataProcessingState.ILOffset;
                    if (TypeDiff != 0)
                        modifyMask |= InstrumentationDataProcessingState.Type;
                    if (CountDiff != 0)
                        modifyMask |= InstrumentationDataProcessingState.Count;
                    if (OtherDiff != 0)
                        modifyMask |= InstrumentationDataProcessingState.Other;
                }
                else
                {
                    modifyMask = InstrumentationDataProcessingState.ILOffset |
                                 InstrumentationDataProcessingState.Type |
                                 InstrumentationDataProcessingState.Count |
                                 InstrumentationDataProcessingState.Other;
                }

                Debug.Assert(modifyMask != InstrumentationDataProcessingState.Done);

                valueEmitter.EmitLong((long)modifyMask, 0);

                if ((modifyMask & InstrumentationDataProcessingState.ILOffset) == InstrumentationDataProcessingState.ILOffset)
                    valueEmitter.EmitLong(schema.ILOffset, prevSchema.ILOffset);
                if ((modifyMask & InstrumentationDataProcessingState.Type) == InstrumentationDataProcessingState.Type)
                    valueEmitter.EmitLong((long)schema.InstrumentationKind, (long)prevSchema.InstrumentationKind);
                if ((modifyMask & InstrumentationDataProcessingState.Count) == InstrumentationDataProcessingState.Count)
                    valueEmitter.EmitLong(schema.Count, prevSchema.Count);
                if ((modifyMask & InstrumentationDataProcessingState.Other) == InstrumentationDataProcessingState.Other)
                    valueEmitter.EmitLong(schema.Other, prevSchema.Other);

                for (int i = 0; i < schema.Count; i++)
                {
                    PgoInstrumentationKind marshal = schema.InstrumentationKind & PgoInstrumentationKind.MarshalMask;
                    switch (marshal)
                    {
                        case PgoInstrumentationKind.None:
                            break;
                        case PgoInstrumentationKind.FourByte:
                            {
                                long valueToEmit;
                                if (schema.Count == 1)
                                {
                                    valueToEmit = schema.DataLong;
                                }
                                else
                                {
                                    valueToEmit = ((int[])schema.DataObject)[i];
                                }
                                valueEmitter.EmitLong(valueToEmit, prevEmittedIntData);
                                prevEmittedIntData = valueToEmit;
                                break;
                            }
                        case PgoInstrumentationKind.EightByte:
                            {
                                long valueToEmit;
                                if (schema.Count == 1)
                                {
                                    valueToEmit = schema.DataLong;
                                }
                                else
                                {
                                    valueToEmit = ((long[])schema.DataObject)[i];
                                }
                                valueEmitter.EmitLong(valueToEmit, prevEmittedIntData);
                                prevEmittedIntData = valueToEmit;
                                break;
                            }
                        case PgoInstrumentationKind.TypeHandle:
                            {
                                TType typeToEmit = ((TType[])schema.DataObject)[i];
                                valueEmitter.EmitType(typeToEmit, prevEmittedType);
                                prevEmittedType = typeToEmit;
                                break;
                            }
                        case PgoInstrumentationKind.MethodHandle:
                            {
                                TMethod methodToEmit = ((TMethod[])schema.DataObject)[i];
                                valueEmitter.EmitMethod(methodToEmit, prevEmittedMethod);
                                prevEmittedMethod = methodToEmit;
                                break;
                            }
                        default:
                            throw new ArgumentException("Unknown schema marshal " + marshal);
                    }
                }

                prevSchema = schema;
            }

            // Emit a "done" schema
            if (!valueEmitter.EmitDone())
            {
                // If EmitDone returns true, no further data needs to be encoded.
                // Otherwise, emit a "Done" schema
                valueEmitter.EmitLong((long)InstrumentationDataProcessingState.Type, 0);
                valueEmitter.EmitLong((long)PgoInstrumentationKind.Done, (long)prevSchema.InstrumentationKind);
            }
        }


        private sealed class PgoSchemaMergeComparer : IComparer<PgoSchemaElem>, IEqualityComparer<PgoSchemaElem>
        {
            public static readonly PgoSchemaMergeComparer Singleton = new PgoSchemaMergeComparer();

            public int Compare(PgoSchemaElem x, PgoSchemaElem y)
            {
                if (x.ILOffset != y.ILOffset)
                {
                    return x.ILOffset.CompareTo(y.ILOffset);
                }
                int xKind = GetKindKey(x);
                int yKind = GetKindKey(y);
                if (xKind != yKind)
                {
                    return xKind.CompareTo(yKind);
                }
                // Edges at the same IL offset are distinct if they have different targets.
                if ((x.InstrumentationKind == PgoInstrumentationKind.EdgeIntCount || x.InstrumentationKind == PgoInstrumentationKind.EdgeLongCount)
                    && x.Other != y.Other)
                {
                    return x.Other.CompareTo(y.Other);
                }

                return 0;
            }

            public bool Equals(PgoSchemaElem x, PgoSchemaElem y)
                => Compare(x, y) == 0;
            int IEqualityComparer<PgoSchemaElem>.GetHashCode(PgoSchemaElem obj) => obj.ILOffset ^ (GetKindKey(obj) << 20);

            private static int GetKindKey(PgoSchemaElem element)
            {
                const int HistogramBase = (int)(PgoInstrumentationKind.HandleHistogramIntCount & PgoInstrumentationKind.DescriptorMask);
                // Keep each handle histogram table immediately after its own count.
                return element.InstrumentationKind switch
                {
                    PgoInstrumentationKind.HandleHistogramIntCount or PgoInstrumentationKind.HandleHistogramLongCount
                        => ((ClassProfileFlags)element.Other & ClassProfileFlags.IsClass) != 0 ? HistogramBase : HistogramBase + 2,
                    PgoInstrumentationKind.HandleHistogramTypes => HistogramBase + 1,
                    PgoInstrumentationKind.HandleHistogramMethods => HistogramBase + 3,
                    PgoInstrumentationKind.GetLikelyClass or PgoInstrumentationKind.GetLikelyMethod => (int)element.InstrumentationKind,
                    _ => (int)(element.InstrumentationKind & PgoInstrumentationKind.DescriptorMask),
                };
            }
        }

        public static PgoSchemaElem[] Merge<TType, TMethod>(ReadOnlySpan<PgoSchemaElem[]> schemasToMerge)
        {
            {
                // Sort by IL offset, preserving histogram count/table pairs and using each kind's merging rule.
                Dictionary<PgoSchemaElem, PgoSchemaElem> dataMerger = new Dictionary<PgoSchemaElem, PgoSchemaElem>(PgoSchemaMergeComparer.Singleton);
                Dictionary<PgoSchemaElem, List<(PgoSchemaElem Table, long Weight)>> histogramInputs = new Dictionary<PgoSchemaElem, List<(PgoSchemaElem Table, long Weight)>>(PgoSchemaMergeComparer.Singleton);

                foreach (PgoSchemaElem[] schemaSet in schemasToMerge)
                {
                    bool foundNumRuns = false;
                    long weight = GetCountWeight(schemaSet);

                    for (int i = 0; i < schemaSet.Length; i++)
                    {
                        PgoSchemaElem schema = schemaSet[i];
                        if (schema.InstrumentationKind is PgoInstrumentationKind.HandleHistogramIntCount or PgoInstrumentationKind.HandleHistogramLongCount &&
                            i + 1 < schemaSet.Length && schemaSet[i + 1].InstrumentationKind == PgoInstrumentationKind.HandleHistogramTypes)
                        {
                            // The table identifies a type count even in profiles that omit the class flag.
                            schema.Other |= unchecked((int)ClassProfileFlags.IsClass);
                        }

                        if (schema.InstrumentationKind == PgoInstrumentationKind.NumRuns)
                            foundNumRuns = true;

                        if (IsHistogramTable(schema.InstrumentationKind))
                        {
                            if (!histogramInputs.TryGetValue(schema, out List<(PgoSchemaElem Table, long Weight)> inputs))
                            {
                                inputs = new List<(PgoSchemaElem Table, long Weight)>();
                                histogramInputs.Add(schema, inputs);
                            }
                            inputs.Add((schema, weight));
                        }

                        MergeInSchemaElem(dataMerger, schema);
                    }

                    if (!foundNumRuns)
                    {
                        PgoSchemaElem oneRunSchema = default(PgoSchemaElem);
                        oneRunSchema.InstrumentationKind = PgoInstrumentationKind.NumRuns;
                        oneRunSchema.ILOffset = 0;
                        oneRunSchema.Other = 1;
                        oneRunSchema.Count = 1;
                        MergeInSchemaElem(dataMerger, oneRunSchema);
                    }
                }

                foreach (KeyValuePair<PgoSchemaElem, List<(PgoSchemaElem Table, long Weight)>> histogram in histogramInputs)
                {
                    PgoSchemaElem mergedElem = dataMerger[histogram.Key];
                    Array weightedTable = mergedElem.InstrumentationKind switch
                    {
                        PgoInstrumentationKind.HandleHistogramTypes => MergeWeightedHistograms<TType>(histogram.Value, mergedElem.InstrumentationKind),
                        PgoInstrumentationKind.HandleHistogramMethods => MergeWeightedHistograms<TMethod>(histogram.Value, mergedElem.InstrumentationKind),
                        PgoInstrumentationKind.ValueHistogram => MergeWeightedHistograms<int>(histogram.Value, mergedElem.InstrumentationKind),
                        _ => null,
                    };

                    if (weightedTable is not null)
                    {
                        Debug.Assert(weightedTable.Length == mergedElem.Count);
                        mergedElem.DataObject = weightedTable;
                        dataMerger[mergedElem] = mergedElem;
                    }
                }

                PgoSchemaElem[] result = new PgoSchemaElem[dataMerger.Count];
                dataMerger.Values.CopyTo(result, 0);
                Array.Sort(result, PgoSchemaMergeComparer.Singleton);
                return result;
            }

            static void MergeInSchemaElem(Dictionary<PgoSchemaElem, PgoSchemaElem> dataMerger, PgoSchemaElem schema)
            {
                if (dataMerger.TryGetValue(schema, out var existingSchemaItem))
                {
                    // Before MIBC format version 1.1, value histograms used 8-byte entries under a kind that
                    // shares ValueHistogram's descriptor. The JIT ignores that kind, so prefer current-format data.
                    if ((existingSchemaItem.InstrumentationKind != schema.InstrumentationKind) &&
                        ((schema.InstrumentationKind & PgoInstrumentationKind.DescriptorMask) ==
                            (PgoInstrumentationKind.ValueHistogram & PgoInstrumentationKind.DescriptorMask)))
                    {
                        if (schema.InstrumentationKind == PgoInstrumentationKind.ValueHistogram)
                        {
                            dataMerger[schema] = schema;
                        }
                        return;
                    }

                    // Actually merge two schema items
                    PgoSchemaElem mergedElem = existingSchemaItem;

                    switch (existingSchemaItem.InstrumentationKind)
                    {
                        case PgoInstrumentationKind.BasicBlockIntCount:
                        case PgoInstrumentationKind.BasicBlockLongCount:
                        case PgoInstrumentationKind.EdgeIntCount:
                        case PgoInstrumentationKind.EdgeLongCount:
                        case PgoInstrumentationKind.HandleHistogramIntCount:
                        case PgoInstrumentationKind.HandleHistogramLongCount:
                        case PgoInstrumentationKind.ValueHistogramIntCount:
                        case PgoInstrumentationKind.ValueHistogramLongCount:
                            if ((existingSchemaItem.Count != 1) || (schema.Count != 1))
                            {
                                throw new Exception("Unable to merge pgo data. Invalid format");
                            }
                            mergedElem.DataLong = existingSchemaItem.DataLong + schema.DataLong;
                            break;

                        case PgoInstrumentationKind.HandleHistogramTypes:
                            {
                                mergedElem.Count = existingSchemaItem.Count + schema.Count;
                                TType[] newMergedTypeArray = new TType[mergedElem.Count];
                                mergedElem.DataObject = newMergedTypeArray;
                                int i = 0;
                                foreach (TType type in (TType[])existingSchemaItem.DataObject)
                                {
                                    newMergedTypeArray[i++] = type;
                                }
                                foreach (TType type in (TType[])schema.DataObject)
                                {
                                    newMergedTypeArray[i++] = type;
                                }
                                break;
                            }

                        case PgoInstrumentationKind.ValueHistogram:
                            {
                                mergedElem.Count = existingSchemaItem.Count + schema.Count;
                                mergedElem.DataObject = (int[])[.. GetValues(existingSchemaItem), .. GetValues(schema)];
                                break;

                                static int[] GetValues(PgoSchemaElem element)
                                    => element.DataHeldInDataLong ? [(int)element.DataLong] : (int[])element.DataObject;
                            }

                        case PgoInstrumentationKind.HandleHistogramMethods:
                            {
                                mergedElem.Count = existingSchemaItem.Count + schema.Count;
                                TMethod[] newMergedMethodArray = new TMethod[mergedElem.Count];
                                mergedElem.DataObject = newMergedMethodArray;
                                int i = 0;
                                foreach (TMethod meth in (TMethod[])existingSchemaItem.DataObject)
                                {
                                    newMergedMethodArray[i++] = meth;
                                }
                                foreach (TMethod meth in (TMethod[])schema.DataObject)
                                {
                                    newMergedMethodArray[i++] = meth;
                                }
                                break;
                            }

                        case PgoInstrumentationKind.Version:
                            {
                                mergedElem.Other = Math.Max(existingSchemaItem.Other, schema.Other);
                                break;
                            }

                        case PgoInstrumentationKind.NumRuns:
                            {
                                mergedElem.Other = existingSchemaItem.Other + schema.Other;
                                break;
                            }
                    }

                    Debug.Assert(PgoSchemaMergeComparer.Singleton.Compare(schema, mergedElem) == 0);
                    Debug.Assert(PgoSchemaMergeComparer.Singleton.Equals(schema, mergedElem));
                    dataMerger[mergedElem] = mergedElem;
                }
                else
                {
                    dataMerger.Add(schema, schema);
                }
            }
        }

        private static bool IsHistogramTable(PgoInstrumentationKind kind) =>
            kind is PgoInstrumentationKind.HandleHistogramTypes
                or PgoInstrumentationKind.HandleHistogramMethods
                or PgoInstrumentationKind.ValueHistogram;

        // Merged block and edge counts are summed, so this weight is additive across repeated merges.
        private static long GetCountWeight(PgoSchemaElem[] schemaSet)
        {
            long weight = 0;
            foreach (PgoSchemaElem schema in schemaSet)
            {
                switch (schema.InstrumentationKind)
                {
                    case PgoInstrumentationKind.BasicBlockIntCount:
                    case PgoInstrumentationKind.BasicBlockLongCount:
                    case PgoInstrumentationKind.EdgeIntCount:
                    case PgoInstrumentationKind.EdgeLongCount:
                        if (schema.DataLong > 0)
                        {
                            weight = (long.MaxValue - weight < schema.DataLong) ? long.MaxValue : weight + schema.DataLong;
                        }
                        break;
                }
            }

            return weight;
        }

        // A histogram table holds a bounded sample of the values seen at a site regardless of how often the site
        // ran, so concatenating tables over-represents inputs that ran the site less often. Instead, redistribute
        // the concatenated samples among the values in proportion to each input's count weight. Empty entries
        // (default values, which the JIT skips) carry no weight and are kept as padding at the end of the table.
        // Returns null, keeping the concatenation, if fewer than two inputs have samples or one of them has no counts.
        private static T[] MergeWeightedHistograms<T>(List<(PgoSchemaElem Table, long Weight)> inputs, PgoInstrumentationKind kind)
        {
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            int length = 0;
            int samples = 0;
            int contributors = 0;
            foreach ((PgoSchemaElem table, long weight) in inputs)
            {
                if (table.InstrumentationKind != kind)
                {
                    continue;
                }

                T[] entries = GetHistogramEntries<T>(table);
                length += entries.Length;
                int inputSamples = CountSamples(entries, comparer);
                if (inputSamples > 0)
                {
                    if (weight <= 0)
                    {
                        return null;
                    }

                    contributors++;
                    samples += inputSamples;
                }
            }

            if (contributors < 2)
            {
                return null;
            }

            List<T> values = new List<T>();
            List<double> masses = new List<double>();
            Dictionary<T, int> indices = new Dictionary<T, int>(comparer);
            double totalMass = 0;
            foreach ((PgoSchemaElem table, long weight) in inputs)
            {
                if (table.InstrumentationKind != kind)
                {
                    continue;
                }

                T[] entries = GetHistogramEntries<T>(table);
                int inputSamples = CountSamples(entries, comparer);
                if (inputSamples == 0)
                {
                    continue;
                }

                double sampleMass = (double)weight / inputSamples;
                foreach (T entry in entries)
                {
                    if (comparer.Equals(entry, default))
                    {
                        continue;
                    }

                    if (!indices.TryGetValue(entry, out int index))
                    {
                        indices.Add(entry, values.Count);
                        values.Add(entry);
                        masses.Add(sampleMass);
                    }
                    else
                    {
                        masses[index] += sampleMass;
                    }
                }
                totalMass += weight;
            }

            // Largest remainder allocation; ties go to the value seen first.
            int[] slots = new int[values.Count];
            double[] remainders = new double[values.Count];
            int assigned = 0;
            for (int i = 0; i < values.Count; i++)
            {
                double exact = masses[i] / totalMass * samples;
                slots[i] = Math.Min((int)Math.Floor(exact), samples - assigned);
                remainders[i] = exact - slots[i];
                assigned += slots[i];
            }

            if (assigned < samples)
            {
                int[] order = new int[values.Count];
                for (int i = 0; i < order.Length; i++)
                {
                    order[i] = i;
                }

                Array.Sort(order, (a, b) => remainders[a] != remainders[b] ? remainders[b].CompareTo(remainders[a]) : a.CompareTo(b));
                for (int i = 0; assigned < samples; i++)
                {
                    slots[order[i]]++;
                    assigned++;
                }
            }

            T[] result = new T[length];
            int next = 0;
            for (int i = 0; i < values.Count; i++)
            {
                for (int j = 0; j < slots[i]; j++)
                {
                    result[next++] = values[i];
                }
            }

            return result;

            static TElement[] GetHistogramEntries<TElement>(PgoSchemaElem table)
            {
                if (table.DataHeldInDataLong)
                {
                    Debug.Assert(table.InstrumentationKind == PgoInstrumentationKind.ValueHistogram);
                    return (TElement[])(object)new int[] { (int)table.DataLong };
                }

                return (TElement[])table.DataObject;
            }

            static int CountSamples(T[] entries, EqualityComparer<T> comparer)
            {
                int count = 0;
                foreach (T entry in entries)
                {
                    if (!comparer.Equals(entry, default))
                    {
                        count++;
                    }
                }

                return count;
            }
        }
    }
}
