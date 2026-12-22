// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"
#ifdef _MSC_VER
#pragma hdrstop
#endif

using RegNumUnderlyingType                               = regNumberSmall;
static const RegNumUnderlyingType WASM_REG_TYPE_BITS     = 3;
static const RegNumUnderlyingType WASM_REG_REL_BITS      = 1;
static const RegNumUnderlyingType WASM_REG_TYPE_SHIFT    = 8 * sizeof(RegNumUnderlyingType) - WASM_REG_TYPE_BITS;
static const RegNumUnderlyingType WASM_REG_REL_SHIFT     = WASM_REG_TYPE_SHIFT - WASM_REG_REL_BITS;
static const RegNumUnderlyingType WASM_REG_TYPE_MASK     = ~0u << WASM_REG_TYPE_SHIFT;
static const RegNumUnderlyingType WASM_REG_REL_MASK      = ((1u << WASM_REG_REL_BITS) - 1) << WASM_REG_REL_SHIFT;
static const unsigned             WASM_LOCAL_INDEX_LIMIT = WASM_REG_REL_MASK - 1;

static_assert(sizeof(RegNumUnderlyingType) >= sizeof(unsigned));
static_assert(((static_cast<RegNumUnderlyingType>(WasmValueType::Count) - 1) >> WASM_REG_TYPE_BITS) == 0);

//------------------------------------------------------------------------
// MakeWasmReg: Create a register number representing a WASM local.
//
// Arguments:
//    index - The index of the WASM local
//    type  - Its type
//    isRelative - Whether the index is relative to some base (default: false)
//
// Return Value:
//    'regNumber' representing a tuple of '(index, type)'.
//
regNumber MakeWasmReg(unsigned index, WasmValueType type, bool isRelative)
{
    assert((WasmValueType::Invalid < type) && (type < WasmValueType::Count));

    // WASM engines have a much smaller limit on the number of locals (50K) than this.
    if ((index & WASM_REG_TYPE_MASK) != 0)
    {
        noway_assert(!"WASM local index exceeds maximum limit");
        IMPL_LIMITATION("Too many locals");
    }
    RegNumUnderlyingType regValue = index | (isRelative ? (1u << WASM_REG_REL_SHIFT) : 0) |
                                    (static_cast<RegNumUnderlyingType>(type) << WASM_REG_TYPE_SHIFT);
    return static_cast<regNumber>(regValue);
}

//------------------------------------------------------------------------
// MakeWasmReg: Create a register number representing a WASM local.
//
// Arguments:
//    index - The index of the WASM local
//    type  - Its type, must be directly mappable to the WASM type system
//    isRelative - Whether the index is relative to a base (default: false)
//
// Return Value:
//    'regNumber' representing a tuple of '(index, type)'.
//
// Notes:
//    isRelative is only used by the wasm register allocator to indicate whether a local
//    is relative to an index base. This is because we don't know the exact final counts of locals while allocating.
//    It has no effect on the actual encoding of the register number outside the allocator.
regNumber MakeWasmReg(unsigned index, var_types type, bool isRelative)
{
    WasmValueType wasmType = TypeToWasmValueType(type);
    return MakeWasmReg(index, wasmType, isRelative);
}

//------------------------------------------------------------------------
// TypeToWasmValueType: Convert a 'var_types' value to a 'WasmValueType' value.
//
// Arguments:
//    type - The input type, must be directly mappable to the WASM type system
//
// Return Value:
//    The WASM type corresponding to 'type'.
//
WasmValueType TypeToWasmValueType(var_types type)
{
    // clang-format off
    static const WasmValueType s_mapping[] = {
        WasmValueType::Invalid, // TYP_UNDEF,
        WasmValueType::Invalid, // TYP_VOID,
        WasmValueType::Invalid, // TYP_BYTE,
        WasmValueType::Invalid, // TYP_UBYTE,
        WasmValueType::Invalid, // TYP_SHORT,
        WasmValueType::Invalid, // TYP_USHORT,
        WasmValueType::I32,     // TYP_INT,
        WasmValueType::Invalid, // TYP_UINT,
        WasmValueType::I64,     // TYP_LONG,
        WasmValueType::Invalid, // TYP_ULONG,
        WasmValueType::F32,     // TYP_FLOAT,
        WasmValueType::F64,     // TYP_DOUBLE,
        WasmValueType::I,       // TYP_REF,
        WasmValueType::I,       // TYP_BYREF,
        WasmValueType::Invalid, // TYP_STRUCT,
        WasmValueType::V128,    // TYP_SIMD8,
        WasmValueType::V128,    // TYP_SIMD12
        WasmValueType::V128,    // TYP_SIMD16
        WasmValueType::Invalid, // TYP_UNKNOWN
    };
    static_assert(ArrLen(s_mapping) == TYP_COUNT);
    // clang-format on

    WasmValueType wasmType = s_mapping[type];
    assert(wasmType != WasmValueType::Invalid);
    return wasmType;
}

//------------------------------------------------------------------------
// ActualTypeToWasmValueType: Convert a 'var_types' value to a 'WasmValueType' value.
//
// A more direct way to do "TypeToWasmValueType(genActualType(type))".
//
// Arguments:
//    type - The input type
//
// Return Value:
//    The WASM type corresponding to 'type' (small types are mapped to I32).
//
WasmValueType ActualTypeToWasmValueType(var_types type)
{
    // clang-format off
    static const WasmValueType s_mapping[] = {
        WasmValueType::Invalid, // TYP_UNDEF,
        WasmValueType::Invalid, // TYP_VOID,
        WasmValueType::I32,     // TYP_BYTE,
        WasmValueType::I32,     // TYP_UBYTE,
        WasmValueType::I32,     // TYP_SHORT,
        WasmValueType::I32,     // TYP_USHORT,
        WasmValueType::I32,     // TYP_INT,
        WasmValueType::Invalid, // TYP_UINT,
        WasmValueType::I64,     // TYP_LONG,
        WasmValueType::Invalid, // TYP_ULONG,
        WasmValueType::F32,     // TYP_FLOAT,
        WasmValueType::F64,     // TYP_DOUBLE,
        WasmValueType::I,       // TYP_REF,
        WasmValueType::I,       // TYP_BYREF,
        WasmValueType::Invalid, // TYP_STRUCT,
        WasmValueType::V128,    // TYP_SIMD8,
        WasmValueType::V128,    // TYP_SIMD12
        WasmValueType::V128,    // TYP_SIMD16
        WasmValueType::Invalid, // TYP_UNKNOWN
    };
    static_assert(ArrLen(s_mapping) == TYP_COUNT);
    // clang-format on

    WasmValueType wasmType = s_mapping[type];
    assert(wasmType != WasmValueType::Invalid);
    return wasmType;
}

const char* WasmValueTypeName(WasmValueType type)
{
    // clang-format off
    static const char* const WasmValueTypeNames[] = {
        "Invalid",
        "i32",
        "i64",
        "f32",
        "f64",
        "v128",
        "exnref",
    };
    static_assert(ArrLen(WasmValueTypeNames) == static_cast<unsigned>(WasmValueType::Count));
    // clang-format on

    assert(WasmValueType::Invalid <= type && type < WasmValueType::Count);
    return WasmValueTypeNames[static_cast<unsigned>(type)];
}

//------------------------------------------------------------------------
// UnpackWasmReg: Extract the WASM local's index and type out of a register
//
// Arguments:
//    reg   - The register number representing '(index, type)'
//    pType - Optional [out] parameter for the type
//
// Return Value:
//    The index represented by 'reg'.
//
unsigned UnpackWasmReg(regNumber reg, WasmValueType* pType)
{
    RegNumUnderlyingType regValue = static_cast<RegNumUnderlyingType>(reg);
    if (pType != nullptr)
    {
        *pType = static_cast<WasmValueType>(regValue >> WASM_REG_TYPE_SHIFT);
    }
    return regValue & ~WASM_REG_TYPE_MASK & ~WASM_REG_REL_MASK;
}

//------------------------------------------------------------------------
// genIsRelativeReg: Check if a register represents a relative WASM local
//  (i.e., one relative to some base index.)
//
// Arguments:
//    reg   - The register number representing '(index, type)'
//
// Return Value:
//    true if the register is relative to some base index, false otherwise.
//
// Notes:
//    A relative register has the WASM_REG_REL_MASK bit set in its underlying value. This flag
//    is only used by the wasm register allocator when it is creating new locals that don't
//    have a known base index at the time of creation.
bool genIsRelativeReg(regNumber reg)
{
    RegNumUnderlyingType regValue = static_cast<RegNumUnderlyingType>(reg);
    return (regValue & WASM_REG_REL_MASK) != 0;
}

//------------------------------------------------------------------------
// ResolveRegOffset: Resolve a relative register to an absolute one
// by adding a base offset.
//
// Arguments:
//    reg    - The register number representing '(index, type)'
//    offset - The offset to apply to the index
//
// Return Value:
//    A new register representing the adjusted index, with the `relative` flag cleared.
//
regNumber ResolveRegOffset(regNumber reg, unsigned offset)
{
    assert(genIsRelativeReg(reg));
    WasmValueType type;
    unsigned      index = UnpackWasmReg(reg, &type);
    index += offset;
    return MakeWasmReg(index & ~WASM_REG_REL_MASK, type, false);
}

//------------------------------------------------------------------------
// WasmRegToIndex: Extract the WASM local's index out of a register
//
// Arguments:
//    reg   - The register number representing '(index, type)'
//
// Return Value:
//    The index represented by 'reg'.
//
unsigned WasmRegToIndex(regNumber reg)
{
    WasmValueType wasmType;
    unsigned      index = UnpackWasmReg(reg, &wasmType);
    assert((WasmValueType::Invalid < wasmType) && (wasmType < WasmValueType::Count));
    return index;
}

unsigned WasmRegToRelativeIndex(regNumber reg)
{
    unsigned index = WasmRegToIndex(reg);
    return index & ~WASM_REG_REL_MASK;
}

//------------------------------------------------------------------------
// WasmRegToType: Extract the WASM local's type out of a register
//
// Arguments:
//    reg   - The register number representing '(index, type)'
//
// Return Value:
//    The type represented by 'reg'.
//
WasmValueType WasmRegToType(regNumber reg)
{
    WasmValueType wasmType;
    UnpackWasmReg(reg, &wasmType);
    assert((WasmValueType::Invalid < wasmType) && (wasmType < WasmValueType::Count));
    return wasmType;
}

bool genIsValidReg(regNumber reg)
{
    WasmValueType wasmType;
    UnpackWasmReg(reg, &wasmType);
    return (WasmValueType::Invalid < wasmType) && (wasmType < WasmValueType::Count);
}

bool genIsValidIntReg(regNumber reg)
{
    WasmValueType type;
    UnpackWasmReg(reg, &type);
    return (type == WasmValueType::I32) || (type == WasmValueType::I64);
}

bool genIsValidIntOrFakeReg(regNumber reg)
{
    return genIsValidIntReg(reg);
}

bool genIsValidFloatReg(regNumber reg)
{
    WasmValueType type;
    UnpackWasmReg(reg, &type);
    return (type == WasmValueType::F32) || (type == WasmValueType::F64) || (type == WasmValueType::V128);
}

const char* getRegName(regNumber reg)
{
    if (reg == REG_NA)
    {
        return "NA";
    }

    if (reg == REG_STK)
    {
        return "STK";
    }

    // TODO-Wasm: remove this hardcoded list workaround by refactoring this API.
    // clang-format off
    static const char* const s_names[] = {
        "$0",  "$1",  "$2",  "$3",  "$4",  "$5",  "$6",  "$7",  "$8",  "$9",
        "$10", "$11", "$12", "$13", "$14", "$15", "$16", "$17", "$18", "$19",
    };
    // clang-format on

    unsigned index = UnpackWasmReg(reg);
    if (index < ArrLen(s_names))
    {
        return s_names[index];
    }

    return "$<too large to print>";
}
