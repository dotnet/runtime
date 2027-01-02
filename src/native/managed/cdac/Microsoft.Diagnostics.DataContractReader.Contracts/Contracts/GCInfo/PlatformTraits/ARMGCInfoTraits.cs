// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

namespace Microsoft.Diagnostics.DataContractReader.Contracts.GCInfoHelpers;

internal sealed class ARMGCInfoTraits : IGCInfoTraits
{
    public static bool UsesStackPointerAsAmbientSP => true;

    public static uint DenormalizeStackBaseRegister(uint reg) => (reg ^ 7u) + 4;
    public static uint DenormalizeCodeLength(uint len) => len << 1;
    public static uint NormalizeCodeLength(uint len) => len >> 1;
    public static uint DenormalizeCodeOffset(uint offset) => offset << 1;
    public static uint NormalizeCodeOffset(uint offset) => offset >> 1;
    public static int DenormalizeStackSlot(int x) => x << 2;
    public static uint DenormalizeSizeOfStackArea(uint size) => size << 2;

    public static int GENERICS_INST_CONTEXT_STACK_SLOT_ENCBASE => 5;

    public static int GS_COOKIE_STACK_SLOT_ENCBASE => 5;
    public static int CODE_LENGTH_ENCBASE => 7;

    public static int STACK_BASE_REGISTER_ENCBASE => 1;
    public static int SIZE_OF_STACK_AREA_ENCBASE => 3;
    public static int SIZE_OF_EDIT_AND_CONTINUE_PRESERVED_AREA_ENCBASE => 3;
    public static int SIZE_OF_EDIT_AND_CONTINUE_FIXED_STACK_FRAME_ENCBASE => 0;
    public static int REVERSE_PINVOKE_FRAME_ENCBASE => 5;
    public static int NUM_REGISTERS_ENCBASE => 2;
    public static int NUM_STACK_SLOTS_ENCBASE => 3;
    public static int NUM_UNTRACKED_SLOTS_ENCBASE => 3;
    public static int NORM_PROLOG_SIZE_ENCBASE => 5;
    public static int NORM_EPILOG_SIZE_ENCBASE => 3;
    public static int INTERRUPTIBLE_RANGE_DELTA1_ENCBASE => 4;
    public static int INTERRUPTIBLE_RANGE_DELTA2_ENCBASE => 6;
    public static int REGISTER_ENCBASE => 2;
    public static int REGISTER_DELTA_ENCBASE => 1;
    public static int REGISTER_BITS => 4;
    public static int STACK_SLOT_ENCBASE => 6;
    public static int STACK_SLOT_DELTA_ENCBASE => 4;
    public static int NUM_SAFE_POINTS_ENCBASE => 3;
    public static int NUM_INTERRUPTIBLE_RANGES_ENCBASE => 2;

    public static bool HAS_FIXED_STACK_PARAMETER_SCRATCH_AREA => true;

    public static int SIZE_OF_RETURN_KIND_IN_FAT_HEADER => 2;
    public static int PSP_SYM_STACK_SLOT_ENCBASE => 5;
    public static int SECURITY_OBJECT_STACK_SLOT_ENCBASE => 5;

    // Preserved (non-scratch): r4-r11 (and r14/LR is special)
    // Scratch: r0-r3, r12, r14
    public static bool IsScratchRegister(uint regNum) => regNum <= 3 || regNum == 12 || regNum == 14;
}
