// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysis.Wasm;
using ILCompiler.ObjectWriter.WasmInstructions;

namespace ILCompiler.ObjectWriter
{
    public interface IWasmEncodable
    {
        int EncodeSize();
        int Encode(Span<byte> buffer);
        int EncodeRelocationCount();
        int EncodeRelocations(Span<Relocation> buffer);
    }

    public enum WasmSectionType
    {
        Custom = 0,
        Type = 1,
        Import = 2,
        Function = 3,
        Table = 4,
        Memory = 5,
        Global = 6,
        Export = 7,
        Start = 8,
        Element = 9,
        Code = 10,
        Data = 11,
        DataCount = 12,
        Tag = 13,
    }

    public static class PlaceholderValues
    {
        // Wasm function signature for (func (params i32) (result i32))
        public static WasmFuncType CreateWasmFunc_i32_i32()
        {
            return new WasmFuncType(
                paramTypes: new([WasmValueType.I32]),
                returnTypes: new([WasmValueType.I32])
            );
        }
    }

    public abstract class WasmImportType : IWasmEncodable
    {
        public readonly WasmExternalKind Kind;
        public abstract int Encode(Span<byte> buffer);
        public abstract int EncodeSize();
        public WasmImportType(WasmExternalKind kind)
        {
            Kind = kind;
        }
        public abstract int EncodeRelocationCount();
        public abstract int EncodeRelocations(Span<Relocation> buffer);
    }

    public enum WasmExternalKind : byte
    {
        Function = 0x00,
        Table = 0x01,
        Memory = 0x02,
        Global = 0x03,
        Tag = 0x04,
        Count = 0x05 // Not actually part of the spec; used for counting kinds
    }

    /// <summary>
    /// WebAssembly export descriptor kinds per the specification.
    /// </summary>
    internal enum WasmExportKind : byte
    {
        Function = 0x00,
        Table = 0x01,
        Memory = 0x02,
        Global = 0x03,
    }

    internal sealed class WasmFunctionImportType : WasmImportType
    {
        private readonly int _typeIndex;

        public WasmFunctionImportType(int typeIndex) : base(WasmExternalKind.Function)
        {
            _typeIndex = typeIndex;
        }

        public override int Encode(Span<byte> buffer) => DwarfHelper.WriteULEB128(buffer, (ulong)_typeIndex);
        public override int EncodeSize() => (int)DwarfHelper.SizeOfULEB128((ulong)_typeIndex);
        public override int EncodeRelocationCount() => 0;
        public override int EncodeRelocations(Span<Relocation> buffer) => 0;
    }

    public class WasmGlobalImportType : WasmImportType
    {
        private readonly WasmValueType _valueType;
        private readonly WasmMutabilityType _mutability;

        public WasmGlobalImportType(WasmValueType valueType, WasmMutabilityType mutability) : base (WasmExternalKind.Global)
        {
            _valueType = valueType;
            _mutability = mutability;
        }

        public override int Encode(Span<byte> buffer)
        {
            buffer[0] = (byte)_valueType;
            buffer[1] = (byte)_mutability;
            return 2;
        }

        public override int EncodeSize() => 2;
        public override int EncodeRelocationCount() => 0;
        public override int EncodeRelocations(Span<Relocation> buffer) => 0;
    }

    public class WasmTableImportType : WasmImportType
    {
        private readonly WasmLimitType _limitType;

        public WasmTableImportType(WasmLimitType limitType = WasmLimitType.HasMin) : base (WasmExternalKind.Table)
        {
            Debug.Assert(limitType is WasmLimitType.HasMin or WasmLimitType.HasMin64);
            _limitType = limitType;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = 0;
            buffer[pos++] = (byte)0x70; // element type: funcref
            buffer[pos++] = (byte)_limitType; // table limits: flags (min-only, with 64-bit indices for a table64)
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), 1); // Requires 1 table entry
            return pos;
        }

        public override int EncodeSize() => 2 + (int)DwarfHelper.SizeOfULEB128(1); // The 2 is the element type and table limit flags
        public override int EncodeRelocationCount() => 0;
        public override int EncodeRelocations(Span<Relocation> buffer) => 0;
    }

    public enum WasmLimitType : byte
    {
        HasMin = 0x00,
        HasMinAndMax = 0x01,
        HasMinAndMaxShared = 0x03,
        HasMin64 = 0x04,
        HasMinAndMax64 = 0x05,
    }

    public class WasmMemoryImportType : WasmImportType
    {
        private readonly WasmLimitType _limitType;
        private readonly uint _min;
        private readonly uint? _max;

        private bool HasMaximum => _limitType is WasmLimitType.HasMinAndMax or WasmLimitType.HasMinAndMaxShared or WasmLimitType.HasMinAndMax64;

        public WasmMemoryImportType(WasmLimitType limitType, uint min, uint? max = null) : base(WasmExternalKind.Memory)
        {
            _limitType = limitType;
            if (HasMaximum != max.HasValue)
            {
                throw new ArgumentException(HasMaximum ? "A maximum is required for the specified memory limits."
                    : "A maximum cannot be specified for these memory limits.", nameof(max));
            }
            if (max is uint maximum && min > maximum)
                throw new ArgumentOutOfRangeException(nameof(min), min, "Minimum memory pages cannot exceed maximum memory pages.");

            _min = min;
            _max = max;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = 0;
            buffer[pos++] = (byte)_limitType;
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), _min);
            if (HasMaximum)
            {
                pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), _max!.Value);
            }
            return pos;
        }

        public override int EncodeSize()
        {
            uint size = 1 + DwarfHelper.SizeOfULEB128(_min);
            if (HasMaximum)
            {
                size += DwarfHelper.SizeOfULEB128(_max!.Value);
            }
            return (int)size;
        }

        public override int EncodeRelocationCount() => 0;
        public override int EncodeRelocations(Span<Relocation> buffer) => 0;
    }

    public class WasmTagImportType : WasmImportType
    {
        // Exception tag attribute: 0 means an exception tag.
        private const byte ExceptionAttribute = 0x00;

        private readonly int _typeIndex;

        public WasmTagImportType(int typeIndex) : base(WasmExternalKind.Tag)
        {
            _typeIndex = typeIndex;
        }

        public override int Encode(Span<byte> buffer)
        {
            buffer[0] = ExceptionAttribute;

            return 1 + DwarfHelper.WriteULEB128(buffer.Slice(1), (ulong)_typeIndex);
        }

        public override int EncodeSize() => 1 + (int)DwarfHelper.SizeOfULEB128((ulong)_typeIndex);
        public override int EncodeRelocationCount() => 0;
        public override int EncodeRelocations(Span<Relocation> buffer) => 0;
    }

    public class WasmImport : IWasmEncodable
    {
        public readonly string Module;
        public readonly string Name;
        public  WasmExternalKind Kind => Import.Kind;
        public readonly int? Index;
        public readonly WasmImportType Import;

        public WasmImport(string module, string name, WasmImportType import, int? index = null)
        {
            Module = module;
            Name = name;
            Import = import;
            Index = index;
        }

        public int Encode(Span<byte> buffer) => Import.Encode(buffer);
        public int EncodeSize() => Import.EncodeSize();
        public int EncodeRelocationCount() => Import.EncodeRelocationCount();
        public int EncodeRelocations(Span<Relocation> buffer) => Import.EncodeRelocations(buffer);
    }

    public class WasmGlobal : IWasmEncodable
    {
        public readonly int Index;
        public readonly string Name;
        private readonly WasmValueType _valueType;
        private readonly WasmMutabilityType _mutability;
        private readonly WasmInstructionGroup _initExpr;

        public WasmGlobal(int index, string name, WasmValueType valueType, WasmMutabilityType mutability, WasmInstructionGroup initExpr)
        {
            Index = index;
            Name = name;
            _valueType = valueType;
            _mutability = mutability;
            _initExpr = initExpr;
        }

        public int Encode(Span<byte> buffer)
        {
            buffer[0] = (byte)_valueType;
            buffer[1] = (byte)_mutability;
            return 2 + _initExpr.Encode(buffer.Slice(2));
        }

        public int EncodeRelocationCount() => 0;
        public int EncodeRelocations(Span<Relocation> buffer) => 0;
        public int EncodeSize() => 2 + _initExpr.EncodeSize();
    }
}
