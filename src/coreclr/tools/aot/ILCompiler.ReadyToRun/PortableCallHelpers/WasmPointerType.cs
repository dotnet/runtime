// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysis.Wasm;
using ILCompiler.ObjectWriter;
using ILCompiler.ObjectWriter.WasmInstructions;
using Internal.TypeSystem;

namespace ILCompiler.PortableCallHelpers
{
    /// <summary>
    /// The wasm value type and instructions for a pointer-sized value (a pointer, <c>size_t</c> or
    /// <c>PCODE</c>) on the target, so the call helper tables follow its pointer size.
    /// </summary>
    internal sealed class WasmPointerType
    {
        public WasmPointerType(TargetDetails target)
        {
            Size = target.PointerSize;
            ValueType = Size switch
            {
                4 => WasmValueType.I32,
                8 => WasmValueType.I64,
                _ => throw new NotSupportedException($"Unsupported wasm pointer size {Size}."),
            };
        }

        /// <summary>The size of a pointer, in bytes.</summary>
        public int Size { get; }

        public WasmValueType ValueType { get; }

        private bool Is64Bit => ValueType == WasmValueType.I64;

        public WasmExpr Const(long value) => Is64Bit ? I64.Const(value) : I32.Const(value);

        public WasmExpr Add => Is64Bit ? I64.Add : I32.Add;

        public WasmExpr Sub => Is64Bit ? I64.Sub : I32.Sub;

        public WasmExpr Eq => Is64Bit ? I64.Eq : Linked.I32Eq;

        /// <summary>Tests a pointer for null, leaving an <c>i32</c> condition.</summary>
        public WasmExpr Eqz => Is64Bit ? I64.Eqz : I32.Eqz;

        /// <summary>Turns a pointer into the <c>i32</c> condition <c>br_if</c> and <c>if</c> take: nonzero when it isn't null.</summary>
        public WasmExpr[] IsNotNull => Is64Bit ? [I64.Eqz, I32.Eqz] : [];

        public WasmExpr Load(ulong offset) => Memory.Load(ValueType, offset);

        public WasmExpr Store(ulong offset) => Memory.Store(ValueType, offset);

        /// <summary>The address of <paramref name="data"/>, relocated by the linker.</summary>
        public WasmExpr ConstAddress(ISymbolNode data)
            => Is64Bit ? throw NotSupported() : Linked.I32ConstAddress(data);

        /// <summary>The table index of <paramref name="function"/>, which is its function pointer, relocated by the linker.</summary>
        public WasmExpr ConstTableIndex(ISymbolNode function)
            => Is64Bit ? throw NotSupported() : Linked.I32ConstTableIndex(function);

        private static NotSupportedException NotSupported()
            => new NotSupportedException("Relocated 64-bit wasm constants are not supported yet.");
    }
}
