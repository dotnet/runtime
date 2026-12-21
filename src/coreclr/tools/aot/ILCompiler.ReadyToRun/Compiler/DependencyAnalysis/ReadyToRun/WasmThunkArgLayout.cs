// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using ILCompiler.DependencyAnalysis.Wasm;
using ILCompiler.ObjectWriter.WasmInstructions;
using Internal.CallingConvention;
using Internal.JitInterface;
using Internal.TypeSystem;

namespace ILCompiler.DependencyAnalysis.ReadyToRun;

/// <summary>
/// Values the Wasm thunks share with the VM and the interpreter.
/// </summary>
internal static class WasmThunkConstants
{
    /// <summary>TERMINATE_R2R_STACK_WALK: the frame pointer value that ends an R2R stack walk.</summary>
    public const int TerminateR2RStackWalk = 1;

    /// <summary>INTERP_STACK_SLOT_SIZE: the size of an interpreter argument slot.</summary>
    public const int InterpStackSlotSize = 8;

    /// <summary>The alignment of the shadow stack pointer.</summary>
    public const int StackAlignment = 16;
}

internal enum WasmThunkArgKind
{
    This,
    RetBuf,
    // The signature encodes the generic context like any pointer-sized argument, so it is only recognizable
    // when the async continuation follows it; otherwise it occupies the first argument slot either way.
    GenericContext,
    AsyncContinuation,
    Argument,
}

/// <summary>
/// An argument of a Wasm thunk: the Wasm parameters it arrives in and its slot in the argument area.
/// </summary>
internal readonly struct WasmThunkArg
{
    public WasmThunkArg(WasmThunkArgKind kind, int offset, int wasmParamIndex, int wasmParamCount, WasmValueType wasmType, int indirectStructSize)
    {
        Kind = kind;
        Offset = offset;
        WasmParamIndex = wasmParamIndex;
        WasmParamCount = wasmParamCount;
        WasmType = wasmType;
        IndirectStructSize = indirectStructSize;
    }

    public WasmThunkArgKind Kind { get; }

    /// <summary>Offset from the TransitionBlock base, or <see cref="TransitionBlock.InvalidOffset"/> for the return buffer.</summary>
    public int Offset { get; }

    /// <summary>Index of the first Wasm parameter in the thunk's function type.</summary>
    public int WasmParamIndex { get; }

    /// <summary>Number of Wasm parameters; 0 for an empty struct, more than 1 for a multi-slot value.</summary>
    public int WasmParamCount { get; }

    /// <summary>Type of each Wasm parameter.</summary>
    public WasmValueType WasmType { get; }

    /// <summary>Size of a struct passed by reference, otherwise 0.</summary>
    public int IndirectStructSize { get; }

    public bool IsIndirectStruct => IndirectStructSize != 0;
    public bool IsEmptyStruct => WasmParamCount == 0;
    public bool IsMultiSlot => WasmParamCount > 1;
}

/// <summary>
/// Maps each element of a Wasm signature, in Wasm parameter order, to its location in the
/// ArgIterator argument area.
/// </summary>
/// <remarks>
/// A managed signature takes the leading <c>$sp</c> and the trailing portable entry point; an
/// unmanaged (native) signature is only the lowered parameters, with any return buffer first.
/// </remarks>
internal sealed class WasmThunkArgLayout
{
    public TransitionBlock TransitionBlock { get; }

    /// <summary>The target's pointer type, used for addresses into linear memory.</summary>
    public WasmPointerType Pointer { get; }
    public int SizeOfFrameArgumentArray { get; }
    public WasmThunkArg[] Args { get; }

    /// <summary>True for a native signature, which has neither <c>$sp</c> nor the portable entry point.</summary>
    public bool IsUnmanaged { get; }

    /// <summary>The Wasm parameter of the portable entry point; -1 for an unmanaged signature.</summary>
    public int PortableEntrypointParamIndex { get; }

    public static bool IsUnmanagedSignature(WasmSignature wasmSignature)
        => !wasmSignature.SignatureString.EndsWith('p');

    public WasmThunkArgLayout(WasmSignature wasmSignature, TypeSystemContext context)
    {
        (MethodSignature signature, ArgIterator<TypeHandle> argit, TransitionBlock transitionBlock) = BuildArgIterator(wasmSignature, context);
        TransitionBlock = transitionBlock;
        Pointer = new WasmPointerType(context.Target);
        SizeOfFrameArgumentArray = argit.SizeOfFrameArgumentArray();
        IsUnmanaged = IsUnmanagedSignature(wasmSignature);

        string sig = wasmSignature.SignatureString;
        WasmResultType wasmParams = wasmSignature.FuncType.Params;
        List<WasmThunkArg> args = new List<WasmThunkArg>();
        int wasmParamIndex = IsUnmanaged ? 0 : 1; // 0 is $sp in a managed signature

        void AddHiddenArg(WasmThunkArgKind kind, int offset)
        {
            args.Add(new WasmThunkArg(kind, offset, wasmParamIndex, 1, wasmParams.Types[wasmParamIndex], 0));
            wasmParamIndex++;
        }

        int pos = 0;
        bool hasRetBuf = sig[pos] == 'S';
        if (hasRetBuf)
        {
            WasmLowering.ParseStructSize(sig, ref pos);
        }
        else
        {
            pos++;
        }

        // A managed signature always ends in 'p', so only an unmanaged one can run out here.
        char Peek(int offset = 0) => (pos + offset < sig.Length) ? sig[pos + offset] : '\0';

        if (Peek() == 'T')
        {
            Debug.Assert(argit.HasThis);
            AddHiddenArg(WasmThunkArgKind.This, transitionBlock.ThisOffset);
            pos++;
        }

        if (hasRetBuf)
        {
            AddHiddenArg(WasmThunkArgKind.RetBuf, TransitionBlock.InvalidOffset);
        }

        if (argit.HasParamType)
        {
            Debug.Assert(sig[pos] == ((context.Target.PointerSize == 4) ? 'i' : 'l'));
            AddHiddenArg(WasmThunkArgKind.GenericContext, argit.GetParamTypeArgOffset());
            pos++;
        }

        if (Peek() == 'a')
        {
            Debug.Assert(argit.HasAsyncContinuation);
            AddHiddenArg(WasmThunkArgKind.AsyncContinuation, argit.GetAsyncContinuationArgOffset());
            pos++;
        }

        for (int i = 0; Peek() is not ('p' or '\0'); i++)
        {
            int offset = argit.GetNextOffset();
            TypeDesc type = signature[i];
            bool isIndirectStruct = WasmLowering.CurrentArgLowersValueTypeToPassAsByref(argit);
            char c = sig[pos];

            int indirectStructSize = 0;
            int wasmParamCount = 1;
            if (c == 'e')
            {
                Debug.Assert(WasmLowering.IsEmptyStruct(type));
                wasmParamCount = 0;
                pos++;
            }
            else if (c is 'S' or 'A')
            {
                indirectStructSize = WasmLowering.ParseStructSize(sig, ref pos);
                Debug.Assert(indirectStructSize == type.GetElementSize().AsInt);
            }
            else if ((c is 'l' or 'V') && char.IsDigit(Peek(1)))
            {
                wasmParamCount = sig[pos + 1] - '0';
                Debug.Assert(WasmLowering.TryGetMultiSegmentLayout(type, out WasmValueType slotType, out int slotCount) &&
                    (slotType == wasmParams.Types[wasmParamIndex]) && (slotCount == wasmParamCount));
                pos += 2;
            }
            else
            {
                pos++;
            }

            Debug.Assert(isIndirectStruct == (indirectStructSize != 0));
            WasmValueType wasmType = (wasmParamCount != 0) ? wasmParams.Types[wasmParamIndex] : default;
            args.Add(new WasmThunkArg(WasmThunkArgKind.Argument, offset, wasmParamIndex, wasmParamCount, wasmType, indirectStructSize));
            wasmParamIndex += wasmParamCount;
        }

        Debug.Assert(argit.GetNextOffset() == TransitionBlock.InvalidOffset);
        int trailingParams = IsUnmanaged ? 0 : 1;
        Debug.Assert((pos == sig.Length - trailingParams) && (wasmParamIndex == wasmParams.Types.Length - trailingParams),
            $"Wasm thunk argument layout does not cover the parameters of '{sig}'");

        Args = args.ToArray();
        PortableEntrypointParamIndex = IsUnmanaged ? -1 : wasmParamIndex;
    }

    /// <summary>
    /// Stores the thunk's arguments, as the interpreter reads them, into the argument area. Each argument
    /// lands at <paramref name="baseAddress"/> plus its ArgIterator offset plus <paramref name="offsetAdjustment"/>.
    /// </summary>
    /// <returns>The Wasm parameter of the return buffer, if the signature has one.</returns>
    public int? EmitArgumentSpill(List<WasmExpr> expressions, Func<WasmExpr> baseAddress, int offsetAdjustment)
    {
        int? retBufParamIndex = null;
        foreach (WasmThunkArg arg in Args)
        {
            if (arg.Kind == WasmThunkArgKind.RetBuf)
            {
                retBufParamIndex = arg.WasmParamIndex;
                continue;
            }

            int currentOffset = arg.Offset + offsetAdjustment;
            Debug.Assert(currentOffset >= 0);

            if (arg.IsEmptyStruct)
            {
                expressions.Add(baseAddress());
                expressions.Add(I32.Const(0));
                expressions.Add(I32.Store((ulong)currentOffset));
            }
            else if (arg.IsIndirectStruct)
            {
                // Indirect struct — copy the exact contents from the incoming pointer
                int structSize = arg.IndirectStructSize;

                // memory.copy: (dst, src, len) -> ()
                expressions.Add(baseAddress());
                Pointer.AddConst(expressions, currentOffset);
                expressions.Add(Local.Get(arg.WasmParamIndex));
                expressions.Add(Pointer.Const(structSize));
                expressions.Add(Memory.Copy());

                // Pad remaining bytes to alignment boundary with zeros
                int alignment = structSize <= 4 ? 4 : 8;
                int padding = AlignmentHelper.AlignUp(structSize, alignment) - structSize;
                if (padding > 0)
                {
                    // memory.fill: (dst, val, len) -> ()
                    expressions.Add(baseAddress());
                    Pointer.AddConst(expressions, currentOffset + structSize);
                    expressions.Add(I32.Const(0));
                    expressions.Add(Pointer.Const(padding));
                    expressions.Add(Memory.Fill());
                }
            }
            else
            {
                // Scalars, hidden arguments, and each slot of a multi-slot value.
                int slotSize = arg.IsMultiSlot ? WasmLowering.GetMultiSegmentSlotSize(arg.WasmType) : 0;
                for (int slot = 0; slot < arg.WasmParamCount; slot++)
                {
                    expressions.Add(baseAddress());
                    expressions.Add(Local.Get(arg.WasmParamIndex + slot));
                    expressions.Add(Memory.Store(arg.WasmType, (ulong)(currentOffset + (slot * slotSize))));
                }
            }
        }

        return retBufParamIndex;
    }

    /// <summary>
    /// The size of the buffer a thunk lends the interpreter for a result of <paramref name="returnType"/>.
    /// </summary>
    public static int ReturnBufferSize(WasmValueType returnType) => returnType == WasmValueType.V128 ? 16 : 8;

    /// <summary>
    /// Zeroes the buffer the interpreter returns a value into, so a result narrower than its Wasm type
    /// reads back with zeroed upper bytes.
    /// </summary>
    public void EmitZeroReturnBuffer(List<WasmExpr> expressions, Func<WasmExpr> baseAddress, int offset, int size)
    {
        if (size <= 8)
        {
            expressions.Add(baseAddress());
            expressions.Add(I64.Const(0));
            expressions.Add(I64.Store((ulong)offset));
        }
        else
        {
            expressions.Add(baseAddress());
            Pointer.AddConst(expressions, offset);
            expressions.Add(I32.Const(0));
            expressions.Add(Pointer.Const(size));
            expressions.Add(Memory.Fill());
        }
    }

    /// <summary>
    /// Builds the ArgIterator for a Wasm thunk from its Wasm signature.
    /// </summary>
    private static (MethodSignature, ArgIterator<TypeHandle>, TransitionBlock) BuildArgIterator(WasmSignature wasmSignature, TypeSystemContext context)
    {
        MethodSignature signature = WasmLowering.RaiseSignature(wasmSignature, context);
        bool isAsyncCall = wasmSignature.SignatureString.Contains('a');
        bool hasGenericContext = WasmLowering.HasGenericContextBeforeAsync(wasmSignature, context);
        if (hasGenericContext)
        {
            // RaiseSignature returns the generic context as the first parameter; lay it out as the hidden
            // instantiation argument instead, so it precedes the async continuation.
            TypeDesc[] parameters = new TypeDesc[signature.Length - 1];
            for (int i = 0; i < parameters.Length; i++)
            {
                parameters[i] = signature[i + 1];
            }

            signature = new MethodSignature(signature.Flags, signature.GenericParameterCount, signature.ReturnType, parameters);
        }

        (ArgIterator<TypeHandle> argit, TransitionBlock transitionBlock) = GCRefMapBuilder.BuildArgIterator(signature, context,
            methodRequiresInstArg: hasGenericContext,
            methodIsAsyncCall: isAsyncCall);

        return (signature, argit, transitionBlock);
    }

}
