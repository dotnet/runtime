// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Microsoft.Diagnostics.DataContractReader.Data;
using static Microsoft.Diagnostics.DataContractReader.Contracts.StackWalkHelpers.AMD64Context;

namespace Microsoft.Diagnostics.DataContractReader.Contracts.StackWalkHelpers;

internal class AMD64FrameHandler(Target target, ContextHolder<AMD64Context> contextHolder) : BaseFrameHandler(target, contextHolder), IPlatformFrameHandler
{
    private readonly ContextHolder<AMD64Context> _holder = contextHolder;

    public override void HandleInlinedCallFrame(InlinedCallFrame inlinedCallFrame)
    {
        base.HandleInlinedCallFrame(inlinedCallFrame);

        Data.Frame? next = GetNextFrame(inlinedCallFrame.Address);
        if (next is not null && _frameHelpers.GetFrameType(next.Identifier) == FrameType.InterpreterFrame)
        {
            if (_target.Contracts.RuntimeInfo.GetTargetOperatingSystem() == RuntimeInfoOperatingSystem.Windows)
            {
                _holder.Context.Rcx = next.Address.Value;
            }
            else
            {
                _holder.Context.Rdi = next.Address.Value;
            }
        }
    }

    public void HandleHijackFrame(HijackFrame frame)
    {
        _holder.InstructionPointer = frame.ReturnAddress;

        if (_target.Contracts.TryGetContractVersion<IStackWalk>(out string? version) && version == "c1")
        {
            HijackArgsAMD64 legacyArgs = _target.ProcessedData.GetOrAdd<Data.HijackArgsAMD64>(frame.HijackArgsPtr);
            if (legacyArgs.Rsp is TargetPointer rsp)
            {
                // Windows case, Rsp is passed directly
                _holder.StackPointer = rsp;
            }
            else
            {
                // Non-Windows case, the stack pointer is the address immediately following HijacksArgs
                _holder.StackPointer = frame.HijackArgsPtr + Data.HijackArgs.GetSize(_target);
            }

            Data.CalleeSavedRegisters calleeSavedRegisters = _target.ProcessedData.GetOrAdd<Data.CalleeSavedRegisters>(legacyArgs.CalleeSavedRegisters);
            UpdateFromRegisterDict(calleeSavedRegisters.Registers);
            return;
        }

        // HijackArgs holds one field per saved nonvolatile register and ends with the return address,
        // so the stack pointer is the address immediately following it.
        HijackArgs args = _target.ProcessedData.GetOrAdd<Data.HijackArgs>(frame.HijackArgsPtr);
        _holder.StackPointer = frame.HijackArgsPtr + Data.HijackArgs.GetSize(_target);
        UpdateFromRegisterDict(args.Registers);
    }

    public override void HandleFaultingExceptionFrame(FaultingExceptionFrame frame)
    {
        base.HandleFaultingExceptionFrame(frame);

        // Clear the CONTEXT_XSTATE, since the AMD64Context contains just plain CONTEXT structure
        // that does not support holding any extended state.
        _holder.Context.ContextFlags &= ~(uint)(ContextFlagsValues.CONTEXT_XSTATE & ContextFlagsValues.CONTEXT_AREA_MASK);
    }
}
