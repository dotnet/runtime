// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysis.Wasm;
using Internal.JitInterface;

// This namespace implements encodings for certain Wasm expressions (instructions)
// which are used in the object writer.
// For now, these instructions are only used for constructing constant expressions
// to calculate placements for data segments based on imported globals.
namespace ILCompiler.ObjectWriter.WasmInstructions
{
    // Represents a Wasm function body in the code section.
    public class WasmFunctionBody : IWasmEncodable
    {
        public readonly WasmFuncType Signature;
        private readonly WasmInstructionGroup _body;
        private readonly byte[] _locals;

        private static readonly byte[] s_emptyLocals = new byte[1];

        public WasmFunctionBody(WasmFuncType signature, WasmExpr[] instructions) : this(signature, Array.Empty<WasmValueType>(), instructions)
        {
        }

        public WasmFunctionBody(WasmFuncType signature, WasmValueType[] locals, WasmExpr[] instructions)
        {
            Signature = signature;

            if (locals.Length == 0)
            {
                _locals = s_emptyLocals;
            }
            else
            {
                ArrayBufferWriter<byte> localWriter = new ArrayBufferWriter<byte>();

                WasmValueType currentLocalType = locals[0];
                ulong localChunks = 0;
                ulong localsOfCurrentType = 1;
                for (int i = 1; i < locals.Length; i++)
                {
                    if (locals[i] == currentLocalType)
                    {
                        localsOfCurrentType++;
                    }
                    else
                    {
                        WriteLocalType(localWriter, localsOfCurrentType, currentLocalType);
                        localChunks++;
                        localsOfCurrentType = 1;
                        currentLocalType = locals[i];
                    }
                }
                WriteLocalType(localWriter, localsOfCurrentType, currentLocalType);
                localChunks++;

                // Now we've written the local data, and know the count of locals chunks
                // Build the actual locals
                _locals = new byte[DwarfHelper.SizeOfULEB128(localChunks) + localWriter.WrittenSpan.Length];
                int pos = DwarfHelper.WriteULEB128(_locals.AsSpan(), localChunks);
                localWriter.WrittenSpan.CopyTo(_locals.AsSpan(pos));


                static void WriteLocalType(ArrayBufferWriter<byte> writer, ulong localCount, WasmValueType localType)
                {
                    DwarfHelper.WriteULEB128(writer, (ulong)localCount);
                    byte localTypeByte = (byte)localType;
                    writer.Write(new ReadOnlySpan<byte>(ref localTypeByte));
                }
            }

            _body = new WasmInstructionGroup(instructions);
        }

        private int BodyContentSize()
        {
            // local declarations + instruction group (instructions + end opcode)
            return _locals.Length + _body.EncodeSize();
        }

        public int EncodeSize()
        {
            int bodySize = BodyContentSize();
            int sizePrefixLength = (int)DwarfHelper.SizeOfULEB128((ulong)bodySize);
            return sizePrefixLength + bodySize;
        }

        public int Encode(Span<byte> buffer)
        {
            int contentSize = BodyContentSize();
            int pos = DwarfHelper.WriteULEB128(buffer, (ulong)contentSize);
            _locals.CopyTo(buffer.Slice(pos));
            pos += _locals.Length;
            pos += _body.Encode(buffer.Slice(pos));

            return pos;
        }

        public int EncodeRelocationCount()
        {
            return _body.EncodeRelocationCount();
        }

        public int EncodeRelocations(Span<Relocation> buffer)
        {
            uint bodySize = (uint)BodyContentSize();
            int bodySizePrefixLength = (int)DwarfHelper.SizeOfULEB128(bodySize);
            int relocsEncoded = _body.EncodeRelocations(buffer);
            WasmExpr.OffsetRelocationsByOffset(buffer.Slice(0, relocsEncoded), bodySizePrefixLength + _locals.Length);
            return relocsEncoded;
        }
    }
    public enum WasmExprKind
    {
        Unreachable = 0x00,
        Block = 0x02,
        Loop = 0x03,
        If = 0x04,
        Else = 0x05,
        End = 0x0B,
        Br = 0x0C,
        BrIf = 0x0D,
        Return = 0x0F,
        Call = 0x10,
        CallIndirect = 0x11,
        ReturnCall = 0x12,
        ReturnCallIndirect = 0x13,
        LocalGet = 0x20,
        LocalSet = 0x21,
        LocalTee = 0x22,
        GlobalGet = 0x23,
        GlobalSet = 0x24,
        I32Const = 0x41,
        I64Const = 0x42,
        I32Eqz = 0x45,
        I32Eq = 0x46,
        I32Ne = 0x47,
        I32Ge_s = 0x4E,
        I32Add = 0x6A,
        I32Sub = 0x6B,
        I32And = 0x71,
        I64Eqz = 0x50,
        I64Eq = 0x51,
        I64Add = 0x7C,
        I64Sub = 0x7D,
        I64ExtendI32_s = 0xAC,
        I64ExtendI32_u = 0xAD,
        I32WrapI64 = 0xA7,
        I32Load = 0x28,
        I64Load = 0x29,
        F32Load = 0x2A,
        F64Load = 0x2B,
        I32Load16_u = 0x2F,
        I64Load16_u = 0x33,
        I32Store = 0x36,
        I64Store = 0x37,
        F32Store = 0x38,
        F64Store = 0x39,
        I32Store8 = 0x3A,
        RefNull = 0xD0,
        // Variable length instructions — not directly cast to a byte, instead the prefix byte is set in the upper 8 bits of the enum, and the lower 24 bits are the extended variable length opcode
        MemoryInit = unchecked((int)0xFC000008),
        DataDrop = unchecked((int)0xFC000009),
        MemoryCopy = unchecked((int)0xFC00000A),
        MemoryFill = unchecked((int)0xFC00000B),
        TableInit = unchecked((int)0xFC00000C),
        TableGrow = unchecked((int)0xFC00000F),
        V128Load = unchecked((int)0xFD000000),
        V128Store = unchecked((int)0xFD00000B),
    }

    public static class WasmExprKindExtensions
    {
        public static bool IsConstExpr(this WasmExprKind kind)
        {
            return kind == WasmExprKind.I32Const || kind == WasmExprKind.I64Const;
        }

        public static bool IsBinaryExpr(this WasmExprKind kind)
        {
            switch (kind)
            {
                case WasmExprKind.I32Add:
                case WasmExprKind.I32Sub:
                case WasmExprKind.I32Ge_s:
                case WasmExprKind.I32Eq:
                case WasmExprKind.I32Ne:
                case WasmExprKind.I32And:
                case WasmExprKind.I64Eq:
                case WasmExprKind.I64Add:
                case WasmExprKind.I64Sub:
                    return true;

                default:
                    return false;
            }
        }

        public static bool IsLocalVarExpr(this WasmExprKind kind)
        {
            switch (kind)
            {
                case WasmExprKind.LocalGet:
                case WasmExprKind.LocalSet:
                case WasmExprKind.LocalTee:
                    return true;

                default:
                    return false;
            }
        }

        public static bool IsGlobalVarExpr(this WasmExprKind kind)
        {
            return kind == WasmExprKind.GlobalGet || kind == WasmExprKind.GlobalSet;
        }

        public static bool IsMemoryExpr(this WasmExprKind kind)
        {
            return kind == WasmExprKind.MemoryInit || kind == WasmExprKind.MemoryCopy || kind == WasmExprKind.MemoryFill;
        }
        public static bool IsVariableLengthInstruction(this WasmExprKind kind)
        {
            return ((int)kind & 0xFF000000) != 0x00;
        }
    }

    // Represents a group of Wasm instructions (expressions) which
    // form a complete expression ending with the 'end' opcode.
    public class WasmInstructionGroup : IWasmEncodable
    {
        private readonly WasmExpr[] _wasmExprs;
        public WasmInstructionGroup(WasmExpr[] wasmExprs)
        {
            _wasmExprs = wasmExprs;
        }

        public int Encode(Span<byte> buffer)
        {
            int pos = 0;
            foreach (var expr in _wasmExprs)
            {
#if DEBUG
                int encodeSizeExpected = expr.EncodeSize();
                int adjustSize = expr.Encode(buffer.Slice(pos, encodeSizeExpected));
                Debug.Assert(adjustSize == encodeSizeExpected);
                pos += adjustSize;
#else
                pos += expr.Encode(buffer.Slice(pos));
#endif
            }
            buffer[pos++] = 0x0B; // end opcode
            return pos;
        }

        public int EncodeSize()
        {
            int size = 0;
            foreach (var expr in _wasmExprs)
            {
                size += expr.EncodeSize();
            }
            // plus one for the end opcode
            return size + 1;
        }

        public int EncodeRelocationCount()
        {
            int count = 0;
            foreach (var expr in _wasmExprs)
            {
                count += expr.EncodeRelocationCount();
            }
            return count;
        }
        public int EncodeRelocations(Span<Relocation> buffer)
        {
            int offset = 0;
            int totalRelocsEncoded = 0;
            foreach (var expr in _wasmExprs)
            {
                int relocsEncoded = expr.EncodeRelocations(buffer.Slice(totalRelocsEncoded));
                Debug.Assert(relocsEncoded == expr.EncodeRelocationCount());
                WasmExpr.OffsetRelocationsByOffset(buffer.Slice(totalRelocsEncoded, relocsEncoded), offset);

                totalRelocsEncoded += relocsEncoded;
                offset += expr.EncodeSize();
            }
            return totalRelocsEncoded;
        }
    }

    public abstract class WasmExpr : IWasmEncodable
    {
        private WasmExprKind _kind;
        public WasmExpr(WasmExprKind kind)
        {
            _kind = kind;
        }

        public virtual int EncodeSize() => _kind.IsVariableLengthInstruction() ? 1 + (int)DwarfHelper.SizeOfULEB128(((uint)_kind) & 0xFFFFFF) : 1;
        public virtual int Encode(Span<byte> buffer)
        {
            if (_kind.IsVariableLengthInstruction())
            {
                buffer[0] = (byte)((uint)_kind >> 24);
                return 1 + DwarfHelper.WriteULEB128(buffer.Slice(1), ((uint)_kind) & 0xFFFFFF);
            }
            else
            {
                buffer[0] = (byte)_kind;
                return 1;
            }
        }
        public virtual int EncodeRelocationCount() => 0;
        public virtual int EncodeRelocations(Span<Relocation> buffer)
        {
            Debug.Assert(buffer.Length >= EncodeRelocationCount());
            return 0;
        }

        public static void OffsetRelocationsByOffset(Span<Relocation> buffer, int offset)
        {
            for (int i = 0; i < buffer.Length; i++)
            {
                Relocation r = buffer[i];
                buffer[i] = new Relocation(r.RelocType, r.Offset + offset, r.Target);
            }
        }
    }

    internal readonly struct WasmEncodableULong : IWasmEncodable
    {
        private readonly ulong _value;
        public WasmEncodableULong(ulong value)
        {
            _value = value;
        }
        public int EncodeSize()
        {
            return (int)DwarfHelper.SizeOfULEB128(_value);
        }
        public int Encode(Span<byte> buffer)
        {
            return DwarfHelper.WriteULEB128(buffer, _value);
        }
        public int EncodeRelocationCount() => 0;
        public int EncodeRelocations(Span<Relocation> buffer) => 0;
    }

    internal readonly struct WasmEncodableSymbol : IWasmEncodable
    {
        private readonly ISymbolNode _symbol;
        private readonly RelocType _relocType;

        public WasmEncodableSymbol(ISymbolNode symbol, RelocType relocType)
        {
            _symbol = symbol;
            _relocType = relocType;
        }

        public int EncodeSize()
        {
            return Relocation.GetSize(_relocType);
        }

        public int Encode(Span<byte> buffer)
        {
            // The actual value is not encoded into the buffer, instead a relocation is emitted for the symbol
            int relocSize = Relocation.GetSize(_relocType);
            Debug.Assert(buffer.Length >= relocSize);
            switch (_relocType)
            {
                case RelocType.WASM_FUNCTION_INDEX_LEB:
                case RelocType.WASM_MEMORY_ADDR_LEB:
                case RelocType.WASM_MEMORY_ADDR_REL_LEB:
                case RelocType.WASM_TYPE_INDEX_LEB:
                case RelocType.WASM_GLOBAL_INDEX_LEB:
                case RelocType.WASM_CLR_RESTORE_CONTEXT_EXCEPTION_TAG_LEB:
                    DwarfHelper.WritePaddedULEB128(buffer.Slice(0, relocSize), 0);
                    break;

                case RelocType.WASM_TABLE_INDEX_SLEB:
                case RelocType.WASM_MEMORY_ADDR_SLEB:
                case RelocType.WASM_MEMORY_ADDR_REL_SLEB:
                case RelocType.WASM_MEMORY_ADDR_SLEB64:
                case RelocType.WASM_TABLE_INDEX_SLEB64:
                    DwarfHelper.WritePaddedSLEB128(buffer.Slice(0, relocSize), 0);
                    break;

                default:
                    throw new Exception($"Unknown WASM reloc type : {_relocType}");
            }
            return relocSize;
        }

        public int EncodeRelocationCount() => 1;

        public int EncodeRelocations(Span<Relocation> buffer)
        {
            buffer[0] = new Relocation(_relocType, 0, _symbol);
            return 1;
        }
    }

    internal sealed class WasmMemoryArgInstruction<TOffset> : WasmExpr where TOffset : IWasmEncodable
    {
        private readonly uint _align;
        private readonly TOffset _offset;

        public WasmMemoryArgInstruction(WasmExprKind kind, uint align, TOffset offset) : base(kind)
        {
            switch (align)
            {
                case 1: _align = 0; break;
                case 2: _align = 1; break;
                case 4: _align = 2; break;
                case 8: _align = 3; break;
                case 16: _align = 4; break;
                default:
                    throw new Exception();
            }
            _offset = offset;
        }

        public override int EncodeSize()
        {
            int valSize = (int)DwarfHelper.SizeOfULEB128(_align) + _offset.EncodeSize();
            return base.EncodeSize() + (int)valSize;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), _align);
            pos += _offset.Encode(buffer.Slice(pos));
            return pos;
        }
        public override int EncodeRelocationCount() => _offset.EncodeRelocationCount();
        public override int EncodeRelocations(Span<Relocation> buffer)
        {
            int relocsEncoded = _offset.EncodeRelocations(buffer);
            if (relocsEncoded > 0)
                WasmExpr.OffsetRelocationsByOffset(buffer.Slice(0, relocsEncoded), base.EncodeSize() + (int)DwarfHelper.SizeOfULEB128(_align));
            return relocsEncoded;
        }
    }

    // Represents a constant expression (e.g., (i32.const <value>))
    internal sealed class WasmConstExpr : WasmExpr
    {
        private readonly long ConstValue;

        public WasmConstExpr(WasmExprKind kind, long value) : base(kind)
        {
            if (kind == WasmExprKind.I32Const)
            {
                ArgumentOutOfRangeException.ThrowIfGreaterThan(value, int.MaxValue);
                ArgumentOutOfRangeException.ThrowIfLessThan(value, int.MinValue);
            }

            ConstValue = value;
        }

        public override int EncodeSize()
        {
            uint valSize = DwarfHelper.SizeOfSLEB128(ConstValue);
            return base.EncodeSize() + (int)valSize;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            pos += DwarfHelper.WriteSLEB128(buffer.Slice(pos), ConstValue);

            return pos;
        }
    }

    internal sealed class WasmPaddedI32ConstExpr : WasmExpr
    {
        private readonly int _value;

        public WasmPaddedI32ConstExpr(int value) : base(WasmExprKind.I32Const)
        {
            _value = value;
        }

        public override int EncodeSize() => base.EncodeSize() + Relocation.WASM_PADDED_RELOC_SIZE_32;

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            DwarfHelper.WritePaddedSLEB128(buffer.Slice(pos, Relocation.WASM_PADDED_RELOC_SIZE_32), _value);
            return pos + Relocation.WASM_PADDED_RELOC_SIZE_32;
        }
    }

    internal sealed class WasmIndirectCallInstruction : WasmExpr
    {
        private ISymbolNode _type;
        private uint _tableIndex;

        public WasmIndirectCallInstruction(WasmExprKind kind, ISymbolNode type, uint tableIndex) : base(kind)
        {
            _type = type;
            _tableIndex = tableIndex;
        }

        public override int EncodeSize()
        {
            uint tableSize = DwarfHelper.SizeOfULEB128(_tableIndex);
            return base.EncodeSize() + Relocation.GetSize(RelocType.WASM_TYPE_INDEX_LEB) + (int)tableSize;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            int relocSize = Relocation.GetSize(RelocType.WASM_TYPE_INDEX_LEB);
            DwarfHelper.WritePaddedULEB128(buffer.Slice(pos, relocSize), 0);
            pos += relocSize;
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), _tableIndex);

            return pos;
        }

        public override int EncodeRelocationCount() => 1;
        public override int EncodeRelocations(Span<Relocation> buffer)
        {
            buffer[0] = new Relocation(RelocType.WASM_TYPE_INDEX_LEB, base.EncodeSize(), _type);
            return 1;
        }
    }

    internal sealed class WasmLEBConstantReloc : WasmExpr
    {
        private readonly WasmEncodableSymbol _symbol;

        public WasmLEBConstantReloc(WasmExprKind kind, ISymbolNode symbol, RelocType relocType) : base(kind)
        {
            _symbol = new WasmEncodableSymbol(symbol, relocType);
        }
        public override int EncodeSize() => base.EncodeSize() + _symbol.EncodeSize();
        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            pos += _symbol.Encode(buffer.Slice(pos));
            return pos;
        }

        public override int EncodeRelocationCount() => _symbol.EncodeRelocationCount();
        public override int EncodeRelocations(Span<Relocation> buffer)
        {
            int relocsEncoded = _symbol.EncodeRelocations(buffer);
            if (relocsEncoded > 0)
                WasmExpr.OffsetRelocationsByOffset(buffer.Slice(0, relocsEncoded), base.EncodeSize());
            return relocsEncoded;
        }
    }

    // Represents a local variable expression (e.g., (local.get <index>))
    internal sealed class WasmLocalVarExpr : WasmExpr
    {
        public readonly int LocalIndex;
        public WasmLocalVarExpr(WasmExprKind kind, int localIndex) : base(kind)
        {
            Debug.Assert(localIndex >= 0);
            Debug.Assert(kind.IsLocalVarExpr());
            LocalIndex = localIndex;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), (uint)LocalIndex);

            return pos;
        }

        public override int EncodeSize()
        {
            return base.EncodeSize() + (int)DwarfHelper.SizeOfULEB128((uint)LocalIndex);
        }
    }

    // Represents a global variable expression (e.g., (global.get <index))
    internal sealed class WasmGlobalVarExpr : WasmExpr
    {
        public readonly int GlobalIndex;
        public WasmGlobalVarExpr(WasmExprKind kind, int globalIndex) : base(kind)
        {
            Debug.Assert(globalIndex >= 0);
            Debug.Assert(kind.IsGlobalVarExpr());
            GlobalIndex = globalIndex;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), (uint)GlobalIndex);
            return pos;
        }

        public override int EncodeSize()
        {
            return base.EncodeSize() + (int)DwarfHelper.SizeOfULEB128((uint)GlobalIndex);
        }
    }

    // Represents a binary expression (e.g., i32.add)
    internal sealed class WasmBinaryExpr : WasmExpr
    {
        public WasmBinaryExpr(WasmExprKind kind) : base(kind)
        {
            Debug.Assert(kind.IsBinaryExpr());
        }

        // base class defaults are sufficient as the base class encodes just the opcode
    }

    internal sealed class WasmUnaryExpr : WasmExpr
    {
        public WasmUnaryExpr(WasmExprKind kind) : base(kind)
        {
        }
        // base class defaults are sufficient as the base class encodes just the opcode
    }

    // Represents a memory.copy expression.
    // Binary encoding: 0xFC prefix + u32(10) sub-opcode + u32(dstMemoryIndex) + u32(srcMemoryIndex)
    // Stack operands: (dst: i32, src: i32, len: i32) -> ()
    internal sealed class WasmMemoryCopyExpr : WasmExpr
    {
        public readonly int DstMemoryIndex;
        public readonly int SrcMemoryIndex;

        public WasmMemoryCopyExpr(int dstMemoryIndex = 0, int srcMemoryIndex = 0) : base(WasmExprKind.MemoryCopy)
        {
            Debug.Assert(dstMemoryIndex >= 0);
            Debug.Assert(srcMemoryIndex >= 0);
            DstMemoryIndex = dstMemoryIndex;
            SrcMemoryIndex = srcMemoryIndex;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), (uint)DstMemoryIndex);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), (uint)SrcMemoryIndex);

            return pos;
        }

        public override int EncodeSize()
        {
            return base.EncodeSize()
                + (int)DwarfHelper.SizeOfULEB128((uint)DstMemoryIndex)
                + (int)DwarfHelper.SizeOfULEB128((uint)SrcMemoryIndex);
        }
    }

    // Represents a memory.fill expression.
    // Binary encoding: 0xFC prefix + u32(11) sub-opcode + u32(memoryIndex)
    // Stack operands: (dst: i32, val: i32, len: i32) -> ()
    internal sealed class WasmMemoryFillExpr : WasmExpr
    {
        public readonly int MemoryIndex;

        public WasmMemoryFillExpr(int memoryIndex = 0) : base(WasmExprKind.MemoryFill)
        {
            Debug.Assert(memoryIndex >= 0);
            MemoryIndex = memoryIndex;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), (uint)MemoryIndex);

            return pos;
        }

        public override int EncodeSize()
        {
            return base.EncodeSize()
                + (int)DwarfHelper.SizeOfULEB128((uint)MemoryIndex);
        }
    }

    // Represents a memory.init expression.
    internal sealed class WasmMemoryInitExpr : WasmExpr
    {
        public readonly int DataSegmentIndex;
        public readonly int MemoryIndex;

        public WasmMemoryInitExpr(int dataSegmentIndex, int memoryIndex = 0) : base(WasmExprKind.MemoryInit)
        {
            Debug.Assert(dataSegmentIndex >= 0);
            Debug.Assert(memoryIndex >= 0);
            DataSegmentIndex = dataSegmentIndex;
            MemoryIndex = memoryIndex;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), (uint)DataSegmentIndex);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), (uint)MemoryIndex);

            return pos;
        }

        public override int EncodeSize()
        {
            return base.EncodeSize()
                + (int)DwarfHelper.SizeOfULEB128((uint)DataSegmentIndex)
                + (int)DwarfHelper.SizeOfULEB128((uint)MemoryIndex);
        }
    }

    internal sealed class WasmDataDropExpr(uint dataSegmentIndex) : WasmExpr(WasmExprKind.DataDrop)
    {
        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            return pos + DwarfHelper.WriteULEB128(buffer.Slice(pos), dataSegmentIndex);
        }

        public override int EncodeSize() => base.EncodeSize() + (int)DwarfHelper.SizeOfULEB128(dataSegmentIndex);
    }

    // Represents a table.init expression.
    // Binary encoding: 0xFC prefix + u32(12) sub-opcode + u32(elemidx) + u32(tableidx)
    internal sealed class WasmTableInitExpr : WasmExpr
    {
        public readonly int ElemIndex;
        public readonly int TableIndex;

        public WasmTableInitExpr(int elemIndex, int tableIndex) : base(WasmExprKind.TableInit)
        {
            Debug.Assert(tableIndex >= 0);
            Debug.Assert(elemIndex >= 0);
            ElemIndex = elemIndex;
            TableIndex = tableIndex;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), (uint)ElemIndex);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), (uint)TableIndex);

            return pos;
        }

        public override int EncodeSize()
        {
            return base.EncodeSize()
                + (int)DwarfHelper.SizeOfULEB128((uint)TableIndex)
                + (int)DwarfHelper.SizeOfULEB128((uint)ElemIndex);
        }
    }

    internal sealed class WasmTableGrowExpr : WasmExpr
    {
        public readonly uint TableIndex;

        public WasmTableGrowExpr(uint tableIndex) : base(WasmExprKind.TableGrow)
        {
            TableIndex = tableIndex;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), TableIndex);
            return pos;
        }
        public override int EncodeSize()
        {
            return base.EncodeSize() + (int)DwarfHelper.SizeOfULEB128(TableIndex);
        }
    }

    internal enum WasmAbsHeapType : byte
    {
        Func = 0x70,
    }

    internal sealed class WasmRefNullExpr : WasmExpr
    {
        private WasmAbsHeapType absheaptype;

        public WasmRefNullExpr(WasmAbsHeapType heapType) : base(WasmExprKind.RefNull)
        {
            absheaptype = heapType;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            buffer[pos++] = (byte)absheaptype;
            return pos;
        }
        public override int EncodeSize()
        {
            return base.EncodeSize() + 1;
        }
    }

    internal enum WasmBlockType : byte
    {
        Empty = 0x40,
        I32 = 0x7F,
        I64 = 0x7E,
        F32 = 0x7D,
        F64 = 0x7C,
        V128 = 0x7B,
    }
    internal sealed class WasmBlockStartExpr : WasmExpr
    {
        private WasmBlockType BlockType;
        public WasmBlockStartExpr(WasmExprKind kind, WasmBlockType blockType) : base(kind)
        {
            BlockType = blockType;
        }
        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            buffer[pos++] = (byte)BlockType;
            return pos;
        }
        public override int EncodeSize()
        {
            return base.EncodeSize() + 1;
        }
    }

    // ************************************************
    // Simple DSL wrapper for creating Wasm expressions
    // ************************************************
    internal static class Local
    {
        public static WasmExpr Get(int index)
        {
            return new WasmLocalVarExpr(WasmExprKind.LocalGet, index);
        }
        public static WasmExpr Set(int index)
        {
            return new WasmLocalVarExpr(WasmExprKind.LocalSet, index);
        }
        public static WasmExpr Tee(int index)
        {
            return new WasmLocalVarExpr(WasmExprKind.LocalTee, index);
        }
    }

    internal static class Global
    {
        public static WasmExpr Get(int index)
        {
            return new WasmGlobalVarExpr(WasmExprKind.GlobalGet, index);
        }
        public static WasmExpr Set(int index)
        {
            return new WasmGlobalVarExpr(WasmExprKind.GlobalSet, index);
        }
    }

    internal static class I32
    {
        public static WasmExpr Const(long value)
        {
            return new WasmConstExpr(WasmExprKind.I32Const, value);
        }
        public static WasmExpr PaddedConst(int value)
        {
            return new WasmPaddedI32ConstExpr(value);
        }
        public static WasmExpr ConstRVA(ISymbolNode symbolNode)
        {
            return new WasmLEBConstantReloc(WasmExprKind.I32Const, symbolNode, RelocType.WASM_MEMORY_ADDR_REL_SLEB);
        }

        public static WasmExpr Add => new WasmBinaryExpr(WasmExprKind.I32Add);
        public static WasmExpr Sub => new WasmBinaryExpr(WasmExprKind.I32Sub);

        // Adds a constant to the i32 on top of the stack. A zero is omitted, and since "x + c" is "x - (-c)",
        // whichever form encodes the constant in fewer SLEB128 bytes is used (e.g. "x - (-64)" rather than "x + 64").
        public static void AddConst(List<WasmExpr> expressions, int value)
        {
            if (value == 0)
            {
                return;
            }

            if ((value > 0) && (DwarfHelper.SizeOfSLEB128(-(long)value) < DwarfHelper.SizeOfSLEB128(value)))
            {
                expressions.Add(Const(-value));
                expressions.Add(Sub);
            }
            else
            {
                expressions.Add(Const(value));
                expressions.Add(Add);
            }
        }

        // Subtracts a constant from the i32 on top of the stack, with the same choices as AddConst.
        public static void SubConst(List<WasmExpr> expressions, int value)
        {
            if (value == int.MinValue)
            {
                expressions.Add(Const(value));
                expressions.Add(Sub);
                return;
            }

            AddConst(expressions, -value);
        }
        public static WasmExpr Eqz => new WasmUnaryExpr(WasmExprKind.I32Eqz);
        public static WasmExpr Ge_s => new WasmBinaryExpr(WasmExprKind.I32Ge_s);
        public static WasmExpr WrapI64 => new WasmUnaryExpr(WasmExprKind.I32WrapI64);
        public static WasmExpr Load(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.I32Load, 4, new WasmEncodableULong(offset));
        public static WasmExpr Load16_u(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.I32Load16_u, 2, new WasmEncodableULong(offset));
        public static WasmExpr LoadWithRVAOffset(ISymbolNode symbolNode) => new WasmMemoryArgInstruction<WasmEncodableSymbol>(WasmExprKind.I32Load, 4, new WasmEncodableSymbol(symbolNode, RelocType.WASM_MEMORY_ADDR_REL_LEB));
        public static WasmExpr Store(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.I32Store, 4, new WasmEncodableULong(offset));
        public static WasmExpr Store8(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.I32Store8, 1, new WasmEncodableULong(offset));
    }

    internal static class I64
    {
        public static WasmExpr Const(long value)
        {
            return new WasmConstExpr(WasmExprKind.I64Const, value);
        }
        public static WasmExpr Add => new WasmBinaryExpr(WasmExprKind.I64Add);
        public static WasmExpr Sub => new WasmBinaryExpr(WasmExprKind.I64Sub);
        public static WasmExpr Eq => new WasmBinaryExpr(WasmExprKind.I64Eq);
        public static WasmExpr Eqz => new WasmUnaryExpr(WasmExprKind.I64Eqz);
        public static WasmExpr Load(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.I64Load, 8, new WasmEncodableULong(offset));
        public static WasmExpr Load16_u(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.I64Load16_u, 2, new WasmEncodableULong(offset));
        public static WasmExpr LoadWithRVAOffset(ISymbolNode symbolNode) => new WasmMemoryArgInstruction<WasmEncodableSymbol>(WasmExprKind.I64Load, 8, new WasmEncodableSymbol(symbolNode, RelocType.WASM_MEMORY_ADDR_REL_LEB));
        public static WasmExpr Store(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.I64Store, 8, new WasmEncodableULong(offset));

        // Adds a constant to the i64 on top of the stack, with the same choices as I32.AddConst.
        public static void AddConst(List<WasmExpr> expressions, long value)
        {
            if (value == 0)
            {
                return;
            }

            if ((value > 0) && (DwarfHelper.SizeOfSLEB128(-value) < DwarfHelper.SizeOfSLEB128(value)))
            {
                expressions.Add(Const(-value));
                expressions.Add(Sub);
            }
            else
            {
                expressions.Add(Const(value));
                expressions.Add(Add);
            }
        }

        // Subtracts a constant from the i64 on top of the stack, with the same choices as AddConst.
        public static void SubConst(List<WasmExpr> expressions, long value)
        {
            if (value == long.MinValue)
            {
                expressions.Add(Const(value));
                expressions.Add(Sub);
                return;
            }

            AddConst(expressions, -value);
        }
    }

    /// <summary>
    /// Pointer-width instructions for the target: i32 on Wasm32 and i64 on Wasm64.
    /// </summary>
    internal readonly struct WasmTargetPtr
    {
        public WasmTargetPtr(int pointerSize)
        {
            Debug.Assert(pointerSize is 4 or 8);
            Is64Bit = pointerSize == 8;
        }

        public bool Is64Bit { get; }
        public int Size => Is64Bit ? 8 : 4;
        public WasmValueType Type => Is64Bit ? WasmValueType.I64 : WasmValueType.I32;
        public CorInfoWasmType CorInfoType => Is64Bit ? CorInfoWasmType.CORINFO_WASM_TYPE_I64 : CorInfoWasmType.CORINFO_WASM_TYPE_I32;
        public WasmExprKind ConstKind => Is64Bit ? WasmExprKind.I64Const : WasmExprKind.I32Const;

        public WasmExpr Const(long value) => Is64Bit ? I64.Const(value) : I32.Const(value);
        public WasmExpr Add => Is64Bit ? I64.Add : I32.Add;
        public WasmExpr Sub => Is64Bit ? I64.Sub : I32.Sub;

        /// <summary>Adds a constant to the pointer on top of the stack; see I32.AddConst.</summary>
        public void AddConst(List<WasmExpr> expressions, int value)
        {
            if (Is64Bit)
                I64.AddConst(expressions, value);
            else
                I32.AddConst(expressions, value);
        }

        /// <summary>Subtracts a constant from the pointer on top of the stack; see I32.SubConst.</summary>
        public void SubConst(List<WasmExpr> expressions, int value)
        {
            if (Is64Bit)
                I64.SubConst(expressions, value);
            else
                I32.SubConst(expressions, value);
        }
        public WasmExpr Eqz => Is64Bit ? I64.Eqz : I32.Eqz;
        public WasmExpr Load(ulong offset) => Is64Bit ? I64.Load(offset) : I32.Load(offset);
        public WasmExpr LoadWithRVAOffset(ISymbolNode symbolNode) => Is64Bit ? I64.LoadWithRVAOffset(symbolNode) : I32.LoadWithRVAOffset(symbolNode);
        public WasmExpr Store(ulong offset) => Is64Bit ? I64.Store(offset) : I32.Store(offset);

        /// <summary>Loads a 16-bit unsigned value, zero-extended to pointer width.</summary>
        public WasmExpr Load16_u(ulong offset) => Is64Bit ? I64.Load16_u(offset) : I32.Load16_u(offset);
    }

    internal static class F32
    {
        public static WasmExpr Load(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.F32Load, 4, new WasmEncodableULong(offset));
        public static WasmExpr Store(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.F32Store, 4, new WasmEncodableULong(offset));
    }

    internal static class F64
    {
        public static WasmExpr Load(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.F64Load, 8, new WasmEncodableULong(offset));
        public static WasmExpr Store(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.F64Store, 8, new WasmEncodableULong(offset));
    }

    internal static class V128
    {
        public static WasmExpr Load(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.V128Load, 16, new WasmEncodableULong(offset));
        public static WasmExpr Store(ulong offset) => new WasmMemoryArgInstruction<WasmEncodableULong>(WasmExprKind.V128Store, 16, new WasmEncodableULong(offset));
    }

    internal static class Memory
    {
        public static WasmExpr Copy(int dstMemoryIndex = 0, int srcMemoryIndex = 0)
        {
            return new WasmMemoryCopyExpr(dstMemoryIndex, srcMemoryIndex);
        }

        public static WasmExpr Fill(int memoryIndex = 0)
        {
            return new WasmMemoryFillExpr(memoryIndex);
        }

        public static WasmExpr Init(int dataSegmentIndex, int memoryIndex = 0)
        {
            return new WasmMemoryInitExpr(dataSegmentIndex, memoryIndex);
        }

        public static WasmExpr DropData(uint dataSegmentIndex) => new WasmDataDropExpr(dataSegmentIndex);

        public static WasmExpr Load(WasmValueType type, ulong offset) => type switch
        {
            WasmValueType.I32 => I32.Load(offset),
            WasmValueType.I64 => I64.Load(offset),
            WasmValueType.F32 => F32.Load(offset),
            WasmValueType.F64 => F64.Load(offset),
            WasmValueType.V128 => V128.Load(offset),
            _ => throw new UnreachableException(),
        };

        public static WasmExpr Store(WasmValueType type, ulong offset) => type switch
        {
            WasmValueType.I32 => I32.Store(offset),
            WasmValueType.I64 => I64.Store(offset),
            WasmValueType.F32 => F32.Store(offset),
            WasmValueType.F64 => F64.Store(offset),
            WasmValueType.V128 => V128.Store(offset),
            _ => throw new UnreachableException(),
        };
    }
    internal static class ControlFlow
    {
        public static WasmExpr Unreachable => new WasmUnaryExpr(WasmExprKind.Unreachable);
        public static WasmExpr Call(ISymbolNode target) => new WasmLEBConstantReloc(WasmExprKind.Call, target, RelocType.WASM_FUNCTION_INDEX_LEB);
        public static WasmExpr ReturnCall(ISymbolNode target) => new WasmLEBConstantReloc(WasmExprKind.ReturnCall, target, RelocType.WASM_FUNCTION_INDEX_LEB);
        public static WasmExpr CallIndirect(ISymbolNode funcType, uint tableIndex) => new WasmIndirectCallInstruction(WasmExprKind.CallIndirect, funcType, tableIndex);
    }
    internal static class Table
    {
        public static WasmExpr Grow(uint tableIndex) => new WasmTableGrowExpr(tableIndex);
        public static WasmExpr Init(int elemSegmentIndex, int tableIndex = 0) => new WasmTableInitExpr(elemSegmentIndex, tableIndex);
    }
    internal static class Ref
    {
        public static WasmExpr NullFuncRef => new WasmRefNullExpr(WasmAbsHeapType.Func);
    }
    internal static class Block
    {
        public static WasmExpr Begin(WasmBlockType blockType) => new WasmBlockStartExpr(WasmExprKind.Block, blockType);
        public static WasmExpr Loop(WasmBlockType blockType) => new WasmBlockStartExpr(WasmExprKind.Loop, blockType);
        public static WasmExpr If(WasmBlockType blockType) => new WasmBlockStartExpr(WasmExprKind.If, blockType);
        public static WasmExpr Else => new WasmUnaryExpr(WasmExprKind.Else);
        public static WasmExpr End => new WasmUnaryExpr(WasmExprKind.End);
    }

    // Represents a branch to an enclosing label (e.g., (br <depth>))
    internal sealed class WasmBranchExpr : WasmExpr
    {
        private readonly uint _labelDepth;

        public WasmBranchExpr(WasmExprKind kind, uint labelDepth) : base(kind)
        {
            Debug.Assert(kind is WasmExprKind.Br or WasmExprKind.BrIf);
            _labelDepth = labelDepth;
        }

        public override int Encode(Span<byte> buffer)
        {
            int pos = base.Encode(buffer);
            pos += DwarfHelper.WriteULEB128(buffer.Slice(pos), _labelDepth);
            return pos;
        }

        public override int EncodeSize() => base.EncodeSize() + (int)DwarfHelper.SizeOfULEB128(_labelDepth);
    }

    /// <summary>
    /// Instructions for relocatable objects, where addresses and indices are resolved by the linker.
    /// </summary>
    internal static class Linked
    {
        public static WasmExpr GlobalGet(ISymbolNode global) => new WasmLEBConstantReloc(WasmExprKind.GlobalGet, global, RelocType.WASM_GLOBAL_INDEX_LEB);
        public static WasmExpr GlobalSet(ISymbolNode global) => new WasmLEBConstantReloc(WasmExprKind.GlobalSet, global, RelocType.WASM_GLOBAL_INDEX_LEB);
        public static WasmExpr I32ConstAddress(ISymbolNode data) => new WasmLEBConstantReloc(WasmExprKind.I32Const, data, RelocType.WASM_MEMORY_ADDR_SLEB);
        public static WasmExpr I32ConstTableIndex(ISymbolNode function) => new WasmLEBConstantReloc(WasmExprKind.I32Const, function, RelocType.WASM_TABLE_INDEX_SLEB);
        public static WasmExpr I64ConstAddress(ISymbolNode data) => new WasmLEBConstantReloc(WasmExprKind.I64Const, data, RelocType.WASM_MEMORY_ADDR_SLEB64);
        public static WasmExpr I64ConstTableIndex(ISymbolNode function) => new WasmLEBConstantReloc(WasmExprKind.I64Const, function, RelocType.WASM_TABLE_INDEX_SLEB64);
        public static WasmExpr Br(uint labelDepth) => new WasmBranchExpr(WasmExprKind.Br, labelDepth);
        public static WasmExpr BrIf(uint labelDepth) => new WasmBranchExpr(WasmExprKind.BrIf, labelDepth);
        public static WasmExpr Return => new WasmUnaryExpr(WasmExprKind.Return);
        public static WasmExpr I32Eq => new WasmBinaryExpr(WasmExprKind.I32Eq);
        public static WasmExpr I32Ne => new WasmBinaryExpr(WasmExprKind.I32Ne);
        public static WasmExpr I32And => new WasmBinaryExpr(WasmExprKind.I32And);
        public static WasmExpr I64ExtendI32_s => new WasmUnaryExpr(WasmExprKind.I64ExtendI32_s);
        public static WasmExpr I64ExtendI32_u => new WasmUnaryExpr(WasmExprKind.I64ExtendI32_u);
    }
}
