// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Microsoft.Diagnostics.DataContractReader.ExecutionManagerHelpers;

namespace Microsoft.Diagnostics.DataContractReader.Contracts.StackWalkHelpers.Wasm;

/// <summary>
/// Information the WASM ReadyToRun unwinder needs about R2R function-table entries.
/// Mirrors the <c>ExecutionManager</c> APIs used by the native WASM stack walk in
/// <c>src/coreclr/vm/wasm/helpers.cpp</c> (<c>GetWasmVirtualIPFromFunctionTableIndex</c>) plus
/// access to the per-function unwind data from which the fixed frame size is decoded.
/// </summary>
internal interface IWasmR2RInfo
{
    /// <summary>
    /// Returns the base virtual IP represented by a frame identity. Returns false, or a base of 0,
    /// when the identity does not map to a known R2R function. Also returns its unwind blob.
    /// </summary>
    bool TryGetVirtualIPBase(ulong frameIdentity, out ulong baseVirtualIP, out TargetPointer unwindDataAddress);

    /// <summary>
    /// Returns the address of the WASM unwind blob for the function containing
    /// <paramref name="controlPC"/>. The blob contains a ULEB128 interleaving the frame size and virtual IP count.
    /// </summary>
    bool TryGetUnwindData(TargetCodePointer controlPC, out TargetPointer unwindDataAddress);
}

/// <summary>
/// Walks CoreCLR WASM ReadyToRun frames over the managed linear stack (<c>$sp</c>), mirroring
/// the native implementation in <c>src/coreclr/vm/wasm/helpers.cpp</c>. The frame offsets and
/// sentinels below are defined in <c>src/coreclr/vm/wasm/callhelpers.hpp</c>, and the calling
/// convention is documented in <c>docs/design/coreclr/botr/clr-abi.md</c>.
/// </summary>
/// <remarks>
/// Each R2R frame base stores its pointer-sized frame identity at offset 0 and its 32-bit
/// function-local virtual IP (divided by 2) in the next pointer-sized slot, unless its unwind
/// extent implies the sole IP is 1.
/// A frame whose first word is
/// <see cref="StackWalkIndirectToFramePointer"/> is a <c>localloc</c> frame whose real base
/// pointer is stored one pointer-sized slot later. A frame whose first word is
/// <see cref="TerminateR2RStackWalk"/> is not R2R code (an interpreter transition or the stack
/// top), at which point R2R walking stops and the caller falls back to the explicit Frame chain
/// / interpreter frame chain.
/// </remarks>
internal sealed class WasmUnwinder
{
    // Sp values at or below the lowest linear-memory page carry nothing meaningful.
    private const ulong LinearStackFloor = 0x1000;

    // WASM_STACKFRAME_FUNCTION_INDEX_OFFSET: tagged frame identity (UINT_PTR). The sentinels below
    // are compared as the 32-bit word native reads (int32_t).
    private const ulong FrameIdentityOffset = 0;

    // STACK_WALK_INDIRECT_TO_FRAMEPOINTER: this slot is not the frame base; the real base
    // pointer follows one pointer-sized slot later (localloc frames).
    private const uint StackWalkIndirectToFramePointer = 0;

    // TERMINATE_R2R_STACK_WALK: this frame is not R2R-generated managed code.
    private const uint TerminateR2RStackWalk = 1;

    private const uint FrameIdentityTagMask = 3;
    private const uint EstablishingFrameTag = 2;
    private const int MaxEstablishingFrameDepth = 4096;

    private readonly Target _target;
    private readonly IWasmR2RInfo _r2rInfo;
    private readonly ulong _pointerSize;

    public WasmUnwinder(Target target, IWasmR2RInfo r2rInfo)
    {
        _target = target;
        _r2rInfo = r2rInfo;
        _pointerSize = (ulong)target.PointerSize;
    }

    // WASM_STACKFRAME_VIRTUALIP_OFFSET (TARGET_POINTER_SIZE): function-local virtual IP / 2 (always 32-bit).
    private ulong VirtualIpOffset => _pointerSize;

    private ulong ReadFrameIdentity(ulong frame) => _target.ReadPointer(frame + FrameIdentityOffset).Value;

    // Native tests a UINT_PTR identity with static_cast<INT_PTR>.
    private bool IsNegativeIdentity(ulong frameIdentity)
        => _pointerSize == sizeof(ulong) ? (long)frameIdentity < 0 : (int)(uint)frameIdentity < 0;

    /// <summary>
    /// Advances a WASM context by one ReadyToRun frame over the managed linear stack. When the caller
    /// is not R2R code (an interpreter transition, native code above a reverse P/Invoke, or the stack
    /// top), StackPointer is the caller's SP and the IP and FP are null; the walker continues through
    /// the explicit Frame chain / interpreter frame chain.
    /// </summary>
    internal void UnwindContext<TContext>(ref TContext context) where TContext : struct, IPlatformContext
    {
        TargetPointer sp = context.StackPointer;
        if (TryUnwindOneFrame(ref sp, context.InstructionPointer, out TargetCodePointer ip))
        {
            context.StackPointer = sp;
            context.InstructionPointer = ip;
            // Native WasmUnwindStackFrame recomputes the caller's frame pointer from its stack pointer;
            // funclets report the establishing method's frame base (GetWasmFramePointerFromStackPointer).
            context.FramePointer = ip != TargetCodePointer.Null && TryGetLogicalFramePointer(sp, out TargetPointer fp)
                ? fp
                : TargetPointer.Null;
        }
        else
        {
            context.StackPointer = TargetPointer.Null;
            context.InstructionPointer = TargetCodePointer.Null;
            context.FramePointer = TargetPointer.Null;
        }
    }

    /// <summary>
    /// Resolves the R2R frame base for a stack pointer, mirroring
    /// <c>GetWasmFramePointerFromStackPointer_Internal</c>. Returns false when there is no R2R
    /// frame at <paramref name="sp"/> (below the linear-stack floor, or a
    /// <see cref="TerminateR2RStackWalk"/> marker).
    /// </summary>
    public bool TryGetFramePointer(TargetPointer sp, out TargetPointer frameBase)
    {
        frameBase = TargetPointer.Null;
        if (sp.Value <= LinearStackFloor)
            return false;

        ulong current = sp.Value;
        if (_target.Read<uint>(current + FrameIdentityOffset) == StackWalkIndirectToFramePointer)
        {
            current = _target.ReadPointer(current + _pointerSize).Value;
            // Re-apply the linear-stack floor after following the localloc indirection: a null or
            // out-of-range saved frame pointer is not a valid frame base.
            if (current <= LinearStackFloor)
                return false;
        }

        if (_target.Read<uint>(current + FrameIdentityOffset) == TerminateR2RStackWalk)
            return false;

        frameBase = new TargetPointer(current);
        return true;
    }

    /// <summary>
    /// Resolves any establishing-frame identity tags to the root method frame.
    /// </summary>
    private bool TryGetEstablishingFramePointer(TargetPointer frameBase, out TargetPointer establishingFrame)
    {
        establishingFrame = frameBase;
        for (int i = 0; i < MaxEstablishingFrameDepth; i++)
        {
            ulong identity = ReadFrameIdentity(establishingFrame.Value);
            if ((identity & FrameIdentityTagMask) != EstablishingFrameTag)
                return true;

            ulong next = identity - EstablishingFrameTag;
            if (next <= establishingFrame.Value)
            {
                establishingFrame = TargetPointer.Null;
                return false;
            }

            establishingFrame = new TargetPointer(next);
        }

        establishingFrame = TargetPointer.Null;
        return false;
    }

    /// <summary>
    /// Computes the current R2R virtual IP for a stack pointer, mirroring
    /// <c>GetWasmVirtualIPFromStackPointer</c>. Returns <see cref="TargetCodePointer.Null"/> when
    /// there is no R2R frame or the function index does not map to a known base virtual IP.
    /// </summary>
    public TargetCodePointer GetVirtualIP(TargetPointer sp)
    {
        if (!TryGetFramePointer(sp, out TargetPointer frameBase))
            return TargetCodePointer.Null;

        if (!TryGetEstablishingFramePointer(frameBase, out TargetPointer establishingFrame))
            return TargetCodePointer.Null;

        ulong frameIdentity = ReadFrameIdentity(establishingFrame.Value);
        if (!_r2rInfo.TryGetVirtualIPBase(frameIdentity, out ulong baseVirtualIP, out TargetPointer unwindData) || baseVirtualIP == 0)
            return TargetCodePointer.Null;

        DecodeUnwindData(unwindData, out _, out uint virtualIPCount);
        // A count of 4 covers only the prolog and the sole observable IP, whose store is elided.
        uint functionLocalVirtualIP = virtualIPCount == 4 ? 2 : _target.Read<uint>(frameBase.Value + VirtualIpOffset) * 2;

        return new TargetCodePointer(baseVirtualIP + functionLocalVirtualIP);
    }

    /// <summary>
    /// Advances <paramref name="sp"/> by one R2R frame and produces the caller's virtual IP,
    /// mirroring <c>WasmUnwindStackFrameCore</c>. Returns false when the R2R walk cannot advance
    /// (no R2R frame at <paramref name="sp"/>, missing unwind data, or a zero frame size), in
    /// which case <paramref name="sp"/> is set to <see cref="TargetPointer.Null"/>. Otherwise
    /// <paramref name="sp"/> is the caller's stack pointer, and <paramref name="ip"/> is null when
    /// the caller is not ReadyToRun code.
    /// </summary>
    public bool TryUnwindOneFrame(ref TargetPointer sp, TargetCodePointer controlPC, out TargetCodePointer ip)
    {
        ip = TargetCodePointer.Null;
        if (!TryGetFramePointer(sp, out TargetPointer frameBase))
        {
            sp = TargetPointer.Null;
            return false;
        }

        if (!_r2rInfo.TryGetUnwindData(controlPC, out TargetPointer unwindData))
        {
            sp = TargetPointer.Null;
            return false;
        }

        ulong frameIdentity = ReadFrameIdentity(frameBase.Value);
        DecodeUnwindData(unwindData, out uint frameSize, out _);
        if (frameSize == 0)
        {
            // A zero frame size makes no progress; terminate rather than risk an unbounded walk.
            sp = TargetPointer.Null;
            return false;
        }

        sp = new TargetPointer(frameBase.Value + frameSize);
        if ((frameIdentity & 1) != 0 && !IsNegativeIdentity(frameIdentity))
        {
            // Positive odd identities are reverse P/Invoke roots. Their caller is native, so
            // preserve the caller SP for the Frame-chain walk but do not interpret it as an R2R
            // shadow frame.
            return true;
        }

        // A null IP means the caller is not R2R code (an interpreter transition or the stack top).
        // Like native, keep the caller's SP so the walk continues through the Frame chain.
        ip = GetVirtualIP(sp);

        return true;
    }

    /// <summary>
    /// Returns the logical (establishing) frame pointer for the frame at <paramref name="sp"/>,
    /// mirroring <c>GetWasmFramePointerFromStackPointer</c> in
    /// <c>src/coreclr/vm/wasm/helpers.cpp</c>.
    /// </summary>
    /// <remarks>
    /// For a method's root function this is its own frame base. A funclet stores its establishing
    /// frame pointer tagged with <see cref="EstablishingFrameTag"/>.
    /// </remarks>
    public bool TryGetLogicalFramePointer(TargetPointer sp, out TargetPointer framePointer)
    {
        framePointer = TargetPointer.Null;

        return TryGetFramePointer(sp, out TargetPointer frameBase)
            && TryGetEstablishingFramePointer(frameBase, out framePointer);
    }

    // Mirrors the native DecodeWasmUnwindInfo: the frame size (16-byte units) and virtual IP count
    // (2-IP units) are interleaved in one uint64 ULEB128 value.
    private void DecodeUnwindData(TargetPointer unwindData, out uint frameSize, out uint virtualIPCount)
    {
        ulong encoded = UnwindDataSize.ReadWasmUnwindData(_target, unwindData, out _);
        frameSize = (uint)((encoded & 0xF) | (((encoded >> 8) & 0xF) << 4) |
                           (((encoded >> 16) & 0xFFFF) << 8)) * 16;
        virtualIPCount = (uint)(((encoded >> 4) & 0xF) | (((encoded >> 12) & 0xF) << 4) |
                                (((encoded >> 32) & 0xFFFF) << 8)) * 2;
    }
}
