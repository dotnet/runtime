// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XX                                                                           XX
XX                           ValueNum                                        XX
XX                                                                           XX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX
*/

#include "jitpch.h"
#ifdef _MSC_VER
#pragma hdrstop
#endif

#include <inttypes.h>
#include "valuenum.h"
#include "ssaconfig.h"

// We need to use target-specific NaN values when statically compute expressions.
// Otherwise, cross crossgen (e.g. x86_arm) would have different binary outputs
// from native crossgen (i.e. arm_arm) when the NaN got "embedded" into code.
//
// For example, when placing NaN value in r3 register
// x86_arm crossgen would emit
//   movw    r3, 0x00
//   movt    r3, 0xfff8
// while arm_arm crossgen (and JIT) output is
//   movw    r3, 0x00
//   movt    r3, 0x7ff8

struct FloatTraits
{
    //------------------------------------------------------------------------
    // NaN: Return target-specific float NaN value
    //
    // Notes:
    //    "Default" NaN value returned by expression 0.0f / 0.0f on x86/x64 has
    //    different binary representation (0xffc00000) than NaN on
    //    ARM32/ARM64/LoongArch64/RISC-V 64/WASM (0x7fc00000).

    static float NaN()
    {
#if defined(TARGET_XARCH)
        unsigned bits = 0xFFC00000u;
#elif defined(TARGET_ARMARCH) || defined(TARGET_LOONGARCH64) || defined(TARGET_RISCV64) || defined(TARGET_WASMARCH)
        // WASM uses the canonical NaN payload, matching ARM.
        unsigned bits = 0x7FC00000u;
#else
#error Unsupported or unset target architecture
#endif
        float result;
        static_assert(sizeof(bits) == sizeof(result), "sizeof(unsigned) must equal sizeof(float)");
        memcpy(&result, &bits, sizeof(result));
        return result;
    }
};

struct DoubleTraits
{
    //------------------------------------------------------------------------
    // NaN: Return target-specific double NaN value
    //
    // Notes:
    //    "Default" NaN value returned by expression 0.0 / 0.0 on x86/x64 has
    //    different binary representation (0xfff8000000000000) than NaN on
    //    ARM32/ARM64/LoongArch64/RISC-V 64/WASM (0x7ff8000000000000).

    static double NaN()
    {
#if defined(TARGET_XARCH)
        unsigned long long bits = 0xFFF8000000000000ull;
#elif defined(TARGET_ARMARCH) || defined(TARGET_LOONGARCH64) || defined(TARGET_RISCV64) || defined(TARGET_WASMARCH)
        // WASM uses the canonical NaN payload, matching ARM.
        unsigned long long bits = 0x7FF8000000000000ull;
#else
#error Unsupported or unset target architecture
#endif
        double result;
        static_assert(sizeof(bits) == sizeof(result), "sizeof(unsigned long long) must equal sizeof(double)");
        memcpy(&result, &bits, sizeof(result));
        return result;
    }
};

//------------------------------------------------------------------------
// FpAdd: Computes value1 + value2
//
// Return Value:
//    TFpTraits::NaN() - If target is ARM32/ARM64/LoongArch64/RISC-V 64/WASM and result value is NaN
//    value1 + value2  - Otherwise
//
// Notes:
//    See FloatTraits::NaN() and DoubleTraits::NaN() notes.

template <typename TFp, typename TFpTraits>
TFp FpAdd(TFp value1, TFp value2)
{
#if defined(TARGET_ARMARCH) || defined(TARGET_LOONGARCH64) || defined(TARGET_RISCV64) || defined(TARGET_WASMARCH)
    // If [value1] is negative infinity and [value2] is positive infinity
    //   the result is NaN.
    // If [value1] is positive infinity and [value2] is negative infinity
    //   the result is NaN.

    if (!FloatingPointUtils::isFinite(value1) && !FloatingPointUtils::isFinite(value2))
    {
        if (value1 < 0 && value2 > 0)
        {
            return TFpTraits::NaN();
        }

        if (value1 > 0 && value2 < 0)
        {
            return TFpTraits::NaN();
        }
    }
#endif // TARGET_ARMARCH || TARGET_LOONGARCH64 || TARGET_RISCV64 || TARGET_WASMARCH

    return value1 + value2;
}

//------------------------------------------------------------------------
// FpSub: Computes value1 - value2
//
// Return Value:
//    TFpTraits::NaN() - If target is ARM32/ARM64/LoongArch64/RISC-V 64/WASM and result value is NaN
//    value1 - value2  - Otherwise
//
// Notes:
//    See FloatTraits::NaN() and DoubleTraits::NaN() notes.

template <typename TFp, typename TFpTraits>
TFp FpSub(TFp value1, TFp value2)
{
#if defined(TARGET_ARMARCH) || defined(TARGET_LOONGARCH64) || defined(TARGET_RISCV64) || defined(TARGET_WASMARCH)
    // If [value1] is positive infinity and [value2] is positive infinity
    //   the result is NaN.
    // If [value1] is negative infinity and [value2] is negative infinity
    //   the result is NaN.

    if (!FloatingPointUtils::isFinite(value1) && !FloatingPointUtils::isFinite(value2))
    {
        if (value1 > 0 && value2 > 0)
        {
            return TFpTraits::NaN();
        }

        if (value1 < 0 && value2 < 0)
        {
            return TFpTraits::NaN();
        }
    }
#endif // TARGET_ARMARCH || TARGET_LOONGARCH64 || TARGET_RISCV64 || TARGET_WASMARCH

    return value1 - value2;
}

//------------------------------------------------------------------------
// FpMul: Computes value1 * value2
//
// Return Value:
//    TFpTraits::NaN() - If target is ARM32/ARM64/LoongArch64/RISC-V 64/WASM and result value is NaN
//    value1 * value2  - Otherwise
//
// Notes:
//    See FloatTraits::NaN() and DoubleTraits::NaN() notes.

template <typename TFp, typename TFpTraits>
TFp FpMul(TFp value1, TFp value2)
{
#if defined(TARGET_ARMARCH) || defined(TARGET_LOONGARCH64) || defined(TARGET_RISCV64) || defined(TARGET_WASMARCH)
    // From the ECMA standard:
    //
    // If [value1] is zero and [value2] is infinity
    //   the result is NaN.
    // If [value1] is infinity and [value2] is zero
    //   the result is NaN.

    if (value1 == 0 && !FloatingPointUtils::isFinite(value2) && !FloatingPointUtils::isNaN(value2))
    {
        return TFpTraits::NaN();
    }
    if (!FloatingPointUtils::isFinite(value1) && !FloatingPointUtils::isNaN(value1) && value2 == 0)
    {
        return TFpTraits::NaN();
    }
#endif // TARGET_ARMARCH || TARGET_LOONGARCH64 || TARGET_RISCV64 || TARGET_WASMARCH

    return value1 * value2;
}

//------------------------------------------------------------------------
// FpDiv: Computes value1 / value2
//
// Return Value:
//    TFpTraits::NaN() - If target is ARM32/ARM64/LoongArch64/RISC-V 64/WASM and result value is NaN
//    value1 / value2  - Otherwise
//
// Notes:
//    See FloatTraits::NaN() and DoubleTraits::NaN() notes.

template <typename TFp, typename TFpTraits>
TFp FpDiv(TFp dividend, TFp divisor)
{
#if defined(TARGET_ARMARCH) || defined(TARGET_LOONGARCH64) || defined(TARGET_RISCV64) || defined(TARGET_WASMARCH)
    // From the ECMA standard:
    //
    // If [dividend] is zero and [divisor] is zero
    //   the result is NaN.
    // If [dividend] is infinity and [divisor] is infinity
    //   the result is NaN.

    if (dividend == 0 && divisor == 0)
    {
        return TFpTraits::NaN();
    }
    else if (!FloatingPointUtils::isFinite(dividend) && !FloatingPointUtils::isNaN(dividend) &&
             !FloatingPointUtils::isFinite(divisor) && !FloatingPointUtils::isNaN(divisor))
    {
        return TFpTraits::NaN();
    }
#endif // TARGET_ARMARCH || TARGET_LOONGARCH64 || TARGET_RISCV64 || TARGET_WASMARCH

    return dividend / divisor;
}

template <typename TFp, typename TFpTraits>
TFp FpRem(TFp dividend, TFp divisor)
{
    // From the ECMA standard:
    //
    // If [divisor] is zero or [dividend] is infinity
    //   the result is NaN.
    // If [divisor] is infinity,
    //   the result is [dividend]

    if (divisor == 0 || !FloatingPointUtils::isFinite(dividend))
    {
        return TFpTraits::NaN();
    }
    else if (!FloatingPointUtils::isFinite(divisor) && !FloatingPointUtils::isNaN(divisor))
    {
        return dividend;
    }

    return (TFp)fmod((double)dividend, (double)divisor);
}

//--------------------------------------------------------------------------------
// GetVNFuncForNode: Given a GenTree node, this returns the proper VNFunc to use
// for ValueNumbering
//
// Arguments:
//    node - The GenTree node that we need the VNFunc for.
//
// Return Value:
//    The VNFunc to use for this GenTree node
//
// Notes:
//    Some opers have their semantics affected by GTF flags so they need to be
//    replaced by special VNFunc values:
//      - relops are affected by GTF_UNSIGNED/GTF_RELOP_NAN_UN
//      - ADD/SUB/MUL are affected by GTF_OVERFLOW and GTF_UNSIGNED
//
VNFunc GetVNFuncForNode(GenTree* node)
{
    static const VNFunc relopUnFuncs[]{VNF_LT_UN, VNF_LE_UN, VNF_GE_UN, VNF_GT_UN};
    static_assert(GT_LE - GT_LT == 1);
    static_assert(GT_GE - GT_LT == 2);
    static_assert(GT_GT - GT_LT == 3);

    static const VNFunc binopOvfFuncs[]{VNF_ADD_OVF, VNF_SUB_OVF, VNF_MUL_OVF};
    static const VNFunc binopUnOvfFuncs[]{VNF_ADD_UN_OVF, VNF_SUB_UN_OVF, VNF_MUL_UN_OVF};
    static_assert(GT_SUB - GT_ADD == 1);
    static_assert(GT_MUL - GT_ADD == 2);

    switch (node->OperGet())
    {
        case GT_EQ:
            if (varTypeIsFloating(node->gtGetOp1()))
            {
                assert(varTypeIsFloating(node->gtGetOp2()));
                assert((node->gtFlags & GTF_RELOP_NAN_UN) == 0);
            }
            break;

        case GT_NE:
            if (varTypeIsFloating(node->gtGetOp1()))
            {
                assert(varTypeIsFloating(node->gtGetOp2()));
                assert((node->gtFlags & GTF_RELOP_NAN_UN) != 0);
            }
            break;

        case GT_LT:
        case GT_LE:
        case GT_GT:
        case GT_GE:
            if (varTypeIsFloating(node->gtGetOp1()))
            {
                assert(varTypeIsFloating(node->gtGetOp2()));
                if ((node->gtFlags & GTF_RELOP_NAN_UN) != 0)
                {
                    return relopUnFuncs[node->OperGet() - GT_LT];
                }
            }
            else
            {
                assert(varTypeIsIntegralOrI(node->gtGetOp1()));
                assert(varTypeIsIntegralOrI(node->gtGetOp2()));
                if (node->IsUnsigned())
                {
                    return relopUnFuncs[node->OperGet() - GT_LT];
                }
            }
            break;

        case GT_ADD:
        case GT_SUB:
        case GT_MUL:
            if (varTypeIsIntegralOrI(node->gtGetOp1()) && node->gtOverflow())
            {
                assert(varTypeIsIntegralOrI(node->gtGetOp2()));
                if (node->IsUnsigned())
                {
                    return binopUnOvfFuncs[node->OperGet() - GT_ADD];
                }
                else
                {
                    return binopOvfFuncs[node->OperGet() - GT_ADD];
                }
            }
            break;

#ifdef FEATURE_HW_INTRINSICS
        case GT_HWINTRINSIC:
            return VNFunc(VNF_HWI_FIRST + (node->AsHWIntrinsic()->GetHWIntrinsicId() - NI_HW_INTRINSIC_START - 1));
#endif // FEATURE_HW_INTRINSICS

        case GT_CAST:
            // GT_CAST can overflow but it has special handling and it should not appear here.
            unreached();

        default:
            // Make sure we don't miss an onverflow oper, if a new one is ever added.
            assert(!GenTree::OperMayOverflow(node->OperGet()));
            break;
    }

    return VNFunc(node->OperGet());
}

bool ValueNumStore::VNFuncIsOverflowArithmetic(VNFunc vnf)
{
    static_assert(VNF_ADD_OVF + 1 == VNF_SUB_OVF);
    static_assert(VNF_SUB_OVF + 1 == VNF_MUL_OVF);
    static_assert(VNF_MUL_OVF + 1 == VNF_ADD_UN_OVF);
    static_assert(VNF_ADD_UN_OVF + 1 == VNF_SUB_UN_OVF);
    static_assert(VNF_SUB_UN_OVF + 1 == VNF_MUL_UN_OVF);

    return VNF_ADD_OVF <= vnf && vnf <= VNF_MUL_UN_OVF;
}

bool ValueNumStore::VNFuncIsNumericCast(VNFunc vnf)
{
    return (vnf == VNF_Cast) || (vnf == VNF_CastOvf);
}

unsigned ValueNumStore::VNFuncArity(VNFunc vnf)
{
    // Read the bit field out of the table...
    return (s_vnfOpAttribs[vnf] & VNFOA_ArityMask) >> VNFOA_ArityShift;
}

template <>
bool ValueNumStore::IsOverflowIntDiv(int v0, int v1)
{
    return (v1 == -1) && (v0 == INT32_MIN);
}

template <>
bool ValueNumStore::IsOverflowIntDiv(INT64 v0, INT64 v1)
{
    return (v1 == -1) && (v0 == INT64_MIN);
}

template <typename T>
bool ValueNumStore::IsOverflowIntDiv(T v0, T v1)
{
    return false;
}

template <>
bool ValueNumStore::IsIntZero(int v)
{
    return v == 0;
}
template <>
bool ValueNumStore::IsIntZero(unsigned v)
{
    return v == 0;
}
template <>
bool ValueNumStore::IsIntZero(INT64 v)
{
    return v == 0;
}
template <>
bool ValueNumStore::IsIntZero(UINT64 v)
{
    return v == 0;
}
template <typename T>
bool ValueNumStore::IsIntZero(T v)
{
    return false;
}

ValueNumStore::ValueNumStore(Compiler* comp, CompAllocator alloc)
    : m_compiler(comp)
    , m_alloc(alloc)
    , m_nextChunkBase(0)
    , m_fixedPointMapSels(alloc, 8)
    , m_checkedBoundVNs(alloc)
    , m_checkedBoundIndexVNs(alloc)
    , m_chunks(alloc, 8)
    , m_intCnsMap(nullptr)
    , m_longCnsMap(nullptr)
    , m_handleMap(nullptr)
    , m_embeddedToCompileTimeHandleMap(alloc)
    , m_fieldAddressToFieldSeqMap(alloc)
    , m_floatCnsMap(nullptr)
    , m_doubleCnsMap(nullptr)
    , m_byrefCnsMap(nullptr)
#if defined(FEATURE_SIMD)
    , m_simd8CnsMap(nullptr)
    , m_simd12CnsMap(nullptr)
    , m_simd16CnsMap(nullptr)
#if defined(TARGET_XARCH)
    , m_simd32CnsMap(nullptr)
    , m_simd64CnsMap(nullptr)
#elif defined(TARGET_ARM64)
    , m_simdScalableCnsMap(nullptr)
#endif // TARGET_XARCH
#if defined(FEATURE_MASKED_HW_INTRINSICS)
    , m_simdMaskCnsMap(nullptr)
#endif // FEATURE_MASKED_HW_INTRINSICS
#endif // FEATURE_SIMD
    , m_VNFunc0Map(nullptr)
    , m_VNFunc1Map(nullptr)
    , m_VNFunc2Map(nullptr)
    , m_VNFunc3Map(nullptr)
    , m_VNFunc4Map(nullptr)
#ifdef DEBUG
    , m_numMapSels(0)
#endif
{
    // We have no current allocation chunks.
    for (unsigned i = 0; i < TYP_COUNT; i++)
    {
        for (unsigned j = CEA_Const; j <= CEA_Count; j++)
        {
            m_curAllocChunk[i][j] = NoChunk;
        }
    }

    for (unsigned i = 0; i < SmallIntConstNum; i++)
    {
        m_VNsForSmallIntConsts[i] = NoVN;
    }
    // We will reserve chunk 0 to hold some special constants.
    Chunk* specialConstChunk = new (m_alloc) Chunk(m_alloc, &m_nextChunkBase, TYP_REF, CEA_Const);
    specialConstChunk->m_numUsed += SRC_NumSpecialRefConsts;
    ChunkNum cn = m_chunks.Push(specialConstChunk);
    assert(cn == 0);

    m_mapSelectBudget = (int)JitConfig.JitVNMapSelBudget(); // We cast the unsigned DWORD to a signed int.

    // This value must be non-negative and non-zero, reset the value to DEFAULT_MAP_SELECT_BUDGET if it isn't.
    if (m_mapSelectBudget <= 0)
    {
        m_mapSelectBudget = DEFAULT_MAP_SELECT_BUDGET;
    }

#ifdef DEBUG
    if (comp->compStressCompile(Compiler::STRESS_VN_BUDGET, 50))
    {
        // Bias toward smaller budgets as we want to stress returning
        // unexpectedly opaque results.
        //
        CLRRandom* random = comp->m_inlineStrategy->GetRandom(comp->info.compMethodHash());
        double     p      = random->NextDouble();

        if (p <= 0.5)
        {
            m_mapSelectBudget = random->Next(0, 5);
        }
        else
        {
            int limit         = random->Next(1, DEFAULT_MAP_SELECT_BUDGET + 1);
            m_mapSelectBudget = random->Next(0, limit);
        }

        JITDUMP("VN Stress: setting select budget to %u\n", m_mapSelectBudget);
    }
#endif
}

//
// Unary EvalOp
//

template <typename T>
T ValueNumStore::EvalOp(VNFunc vnf, T v0)
{
    genTreeOps oper = genTreeOps(vnf);

    // Here we handle unary ops that are the same for all types.
    switch (oper)
    {
        case GT_NEG:
            // Note that GT_NEG is the only valid unary floating point operation
            return -v0;

        default:
            break;
    }

    // Otherwise must be handled by the type specific method
    return EvalOpSpecialized(vnf, v0);
}

template <>
double ValueNumStore::EvalOpSpecialized<double>(VNFunc vnf, double v0)
{
    // Here we handle specialized double unary ops.
    noway_assert(!"EvalOpSpecialized<double> - unary");
    return 0.0;
}

template <>
float ValueNumStore::EvalOpSpecialized<float>(VNFunc vnf, float v0)
{
    // Here we handle specialized float unary ops.
    noway_assert(!"EvalOpSpecialized<float> - unary");
    return 0.0f;
}

template <typename T>
T ValueNumStore::EvalOpSpecialized(VNFunc vnf, T v0)
{
    if (vnf < VNF_Boundary)
    {
        genTreeOps oper = genTreeOps(vnf);

        switch (oper)
        {
            case GT_NEG:
                return -v0;

            case GT_NOT:
                return ~v0;

            case GT_BSWAP16:
            {
                UINT16 v0_unsigned = UINT16(v0);

                v0_unsigned = ((v0_unsigned >> 8) & 0xFF) | ((v0_unsigned << 8) & 0xFF00);
                return T(v0_unsigned);
            }

            case GT_BSWAP:
                if (sizeof(T) == 4)
                {
                    UINT32 v0_unsigned = UINT32(v0);

                    v0_unsigned = ((v0_unsigned >> 24) & 0xFF) | ((v0_unsigned >> 8) & 0xFF00) |
                                  ((v0_unsigned << 8) & 0xFF0000) | ((v0_unsigned << 24) & 0xFF000000);
                    return T(v0_unsigned);
                }
                else if (sizeof(T) == 8)
                {
                    UINT64 v0_unsigned = UINT64(v0);

                    v0_unsigned = ((v0_unsigned >> 56) & 0xFF) | ((v0_unsigned >> 40) & 0xFF00) |
                                  ((v0_unsigned >> 24) & 0xFF0000) | ((v0_unsigned >> 8) & 0xFF000000) |
                                  ((v0_unsigned << 8) & 0xFF00000000) | ((v0_unsigned << 24) & 0xFF0000000000) |
                                  ((v0_unsigned << 40) & 0xFF000000000000) | ((v0_unsigned << 56) & 0xFF00000000000000);
                    return T(v0_unsigned);
                }
                else
                {
                    break; // unknown primitive
                }

            default:
                break;
        }
    }

    noway_assert(!"Unhandled operation in EvalOpSpecialized<T> - unary");
    return v0;
}

//
// Binary EvalOp
//

template <typename T>
T ValueNumStore::EvalOp(VNFunc vnf, T v0, T v1)
{
    // Here we handle the binary ops that are the same for all types.

    // Currently there are none (due to floating point NaN representations)

    // Otherwise must be handled by the type specific method
    return EvalOpSpecialized(vnf, v0, v1);
}

template <>
double ValueNumStore::EvalOpSpecialized<double>(VNFunc vnf, double v0, double v1)
{
    // Here we handle specialized double binary ops.
    if (vnf < VNF_Boundary)
    {
        genTreeOps oper = genTreeOps(vnf);

        // Here we handle
        switch (oper)
        {
            case GT_ADD:
                return FpAdd<double, DoubleTraits>(v0, v1);
            case GT_SUB:
                return FpSub<double, DoubleTraits>(v0, v1);
            case GT_MUL:
                return FpMul<double, DoubleTraits>(v0, v1);
            case GT_DIV:
                return FpDiv<double, DoubleTraits>(v0, v1);
            case GT_MOD:
                return FpRem<double, DoubleTraits>(v0, v1);

            default:
                // For any other value of 'oper', we will assert below
                break;
        }
    }

    noway_assert(!"EvalOpSpecialized<double> - binary");
    return v0;
}

template <>
float ValueNumStore::EvalOpSpecialized<float>(VNFunc vnf, float v0, float v1)
{
    // Here we handle specialized float binary ops.
    if (vnf < VNF_Boundary)
    {
        genTreeOps oper = genTreeOps(vnf);

        // Here we handle
        switch (oper)
        {
            case GT_ADD:
                return FpAdd<float, FloatTraits>(v0, v1);
            case GT_SUB:
                return FpSub<float, FloatTraits>(v0, v1);
            case GT_MUL:
                return FpMul<float, FloatTraits>(v0, v1);
            case GT_DIV:
                return FpDiv<float, FloatTraits>(v0, v1);
            case GT_MOD:
                return FpRem<float, FloatTraits>(v0, v1);

            default:
                // For any other value of 'oper', we will assert below
                break;
        }
    }
    assert(!"EvalOpSpecialized<float> - binary");
    return v0;
}

template <typename T>
T ValueNumStore::EvalOpSpecialized(VNFunc vnf, T v0, T v1)
{
    typedef typename std::make_unsigned<T>::type UT;

    assert((sizeof(T) == 4) || (sizeof(T) == 8));

    // Here we handle binary ops that are the same for all integer types
    if (vnf < VNF_Boundary)
    {
        genTreeOps oper = genTreeOps(vnf);

        switch (oper)
        {
            case GT_ADD:
                return v0 + v1;
            case GT_SUB:
                return v0 - v1;
            case GT_MUL:
                return v0 * v1;

            case GT_DIV:
                assert(IsIntZero(v1) == false);
                assert(IsOverflowIntDiv(v0, v1) == false);
                return v0 / v1;

            case GT_MOD:
                assert(IsIntZero(v1) == false);
                assert(IsOverflowIntDiv(v0, v1) == false);
                return v0 % v1;

            case GT_UDIV:
                assert(IsIntZero(v1) == false);
                return T(UT(v0) / UT(v1));

            case GT_UMOD:
                assert(IsIntZero(v1) == false);
                return T(UT(v0) % UT(v1));

            case GT_AND:
                return v0 & v1;
            case GT_OR:
                return v0 | v1;
            case GT_XOR:
                return v0 ^ v1;

            case GT_LSH:
                if (sizeof(T) == 8)
                {
                    return v0 << (v1 & 0x3F);
                }
                else
                {
                    return v0 << v1;
                }
            case GT_RSH:
                if (sizeof(T) == 8)
                {
                    return v0 >> (v1 & 0x3F);
                }
                else
                {
                    return v0 >> v1;
                }
            case GT_RSZ:
                if (sizeof(T) == 8)
                {
                    return UINT64(v0) >> (v1 & 0x3F);
                }
                else
                {
                    return UINT32(v0) >> v1;
                }
            case GT_ROL:
                if (sizeof(T) == 8)
                {
                    return (v0 << v1) | (UINT64(v0) >> (64 - v1));
                }
                else
                {
                    return (v0 << v1) | (UINT32(v0) >> (32 - v1));
                }

            case GT_ROR:
                if (sizeof(T) == 8)
                {
                    return (v0 << (64 - v1)) | (UINT64(v0) >> v1);
                }
                else
                {
                    return (v0 << (32 - v1)) | (UINT32(v0) >> v1);
                }

            default:
                // For any other value of 'oper', we will assert below
                break;
        }
    }
    else // must be a VNF_ function
    {
        switch (vnf)
        {
            // Here we handle those that are the same for all integer types.
            case VNF_ADD_OVF:
            case VNF_ADD_UN_OVF:
                assert(!CheckedOps::AddOverflows(v0, v1, vnf == VNF_ADD_UN_OVF));
                return v0 + v1;

            case VNF_SUB_OVF:
            case VNF_SUB_UN_OVF:
                assert(!CheckedOps::SubOverflows(v0, v1, vnf == VNF_SUB_UN_OVF));
                return v0 - v1;

            case VNF_MUL_OVF:
            case VNF_MUL_UN_OVF:
                assert(!CheckedOps::MulOverflows(v0, v1, vnf == VNF_MUL_UN_OVF));
                return v0 * v1;

            default:
                // For any other value of 'vnf', we will assert below
                break;
        }
    }

    noway_assert(!"Unhandled operation in EvalOpSpecialized<T> - binary");
    return v0;
}

template <>
int ValueNumStore::EvalComparison<double>(VNFunc vnf, double v0, double v1)
{
    // Here we handle specialized double comparisons.

    // We must check for a NaN argument as they they need special handling
    bool hasNanArg = (FloatingPointUtils::isNaN(v0) || FloatingPointUtils::isNaN(v1));

    if (vnf < VNF_Boundary)
    {
        genTreeOps oper = genTreeOps(vnf);

        if (hasNanArg)
        {
            // return false in all cases except for GT_NE;
            return (oper == GT_NE);
        }

        switch (oper)
        {
            case GT_EQ:
                return v0 == v1;
            case GT_NE:
                return v0 != v1;
            case GT_GT:
                return v0 > v1;
            case GT_GE:
                return v0 >= v1;
            case GT_LT:
                return v0 < v1;
            case GT_LE:
                return v0 <= v1;
            default:
                // For any other value of 'oper', we will assert below
                break;
        }
    }
    else // must be a VNF_ function
    {
        if (hasNanArg)
        {
            // unordered comparisons with NaNs always return true
            return true;
        }

        switch (vnf)
        {
            case VNF_GT_UN:
                return v0 > v1;
            case VNF_GE_UN:
                return v0 >= v1;
            case VNF_LT_UN:
                return v0 < v1;
            case VNF_LE_UN:
                return v0 <= v1;
            default:
                // For any other value of 'vnf', we will assert below
                break;
        }
    }
    noway_assert(!"Unhandled operation in EvalComparison<double>");
    return 0;
}

template <>
int ValueNumStore::EvalComparison<float>(VNFunc vnf, float v0, float v1)
{
    // Here we handle specialized float comparisons.

    // We must check for a NaN argument as they they need special handling
    bool hasNanArg = (FloatingPointUtils::isNaN(v0) || FloatingPointUtils::isNaN(v1));

    if (vnf < VNF_Boundary)
    {
        genTreeOps oper = genTreeOps(vnf);

        if (hasNanArg)
        {
            // return false in all cases except for GT_NE;
            return (oper == GT_NE);
        }

        switch (oper)
        {
            case GT_EQ:
                return v0 == v1;
            case GT_NE:
                return v0 != v1;
            case GT_GT:
                return v0 > v1;
            case GT_GE:
                return v0 >= v1;
            case GT_LT:
                return v0 < v1;
            case GT_LE:
                return v0 <= v1;
            default:
                // For any other value of 'oper', we will assert below
                break;
        }
    }
    else // must be a VNF_ function
    {
        if (hasNanArg)
        {
            // unordered comparisons with NaNs always return true
            return true;
        }

        switch (vnf)
        {
            case VNF_GT_UN:
                return v0 > v1;
            case VNF_GE_UN:
                return v0 >= v1;
            case VNF_LT_UN:
                return v0 < v1;
            case VNF_LE_UN:
                return v0 <= v1;
            default:
                // For any other value of 'vnf', we will assert below
                break;
        }
    }
    noway_assert(!"Unhandled operation in EvalComparison<float>");
    return 0;
}

template <typename T>
int ValueNumStore::EvalComparison(VNFunc vnf, T v0, T v1)
{
    typedef typename std::make_unsigned<T>::type UT;

    // Here we handle the compare ops that are the same for all integer types.
    if (vnf < VNF_Boundary)
    {
        genTreeOps oper = genTreeOps(vnf);
        switch (oper)
        {
            case GT_EQ:
                return v0 == v1;
            case GT_NE:
                return v0 != v1;
            case GT_GT:
                return v0 > v1;
            case GT_GE:
                return v0 >= v1;
            case GT_LT:
                return v0 < v1;
            case GT_LE:
                return v0 <= v1;
            default:
                // For any other value of 'oper', we will assert below
                break;
        }
    }
    else // must be a VNF_ function
    {
        switch (vnf)
        {
            case VNF_GT_UN:
                return T(UT(v0) > UT(v1));
            case VNF_GE_UN:
                return T(UT(v0) >= UT(v1));
            case VNF_LT_UN:
                return T(UT(v0) < UT(v1));
            case VNF_LE_UN:
                return T(UT(v0) <= UT(v1));
            default:
                // For any other value of 'vnf', we will assert below
                break;
        }
    }
    noway_assert(!"Unhandled operation in EvalComparison<T>");
    return 0;
}

// Create a ValueNum for an exception set singleton for 'x'
//
ValueNum ValueNumStore::VNExcSetSingleton(ValueNum x)
{
    return VNForFuncNoFolding(TYP_REF, VNF_ExcSetCons, x, VNForEmptyExcSet());
}
// Create a ValueNumPair for an exception set singleton for 'xp'
//
ValueNumPair ValueNumStore::VNPExcSetSingleton(ValueNumPair xp)
{
    return ValueNumPair(VNExcSetSingleton(xp.GetLiberal()), VNExcSetSingleton(xp.GetConservative()));
}

//-------------------------------------------------------------------------------------------
// VNCheckAscending: - Helper method used to verify that elements in an exception set list
//                     are sorted in ascending order.  This method only checks that the
//                     next value in the list has a greater value number than 'item'.
//
// Arguments:
//    item           - The previous item visited in the exception set that we are iterating
//    xs1            - The tail portion of the exception set that we are iterating.
//
// Return Value:
//                   - Returns true when the next value is greater than 'item'
//                   - or when we have an empty list remaining.
//
// Note:  - Duplicates items aren't allowed in an exception set
//          Used to verify that exception sets are in ascending order when processing them.
//
bool ValueNumStore::VNCheckAscending(ValueNum item, ValueNum xs1)
{
    if (xs1 == VNForEmptyExcSet())
    {
        return true;
    }
    else
    {
        VNFuncApp funcXs1;
        bool      b1 = GetVNFunc(xs1, &funcXs1);
        assert(b1 && funcXs1.FuncIs(VNF_ExcSetCons)); // Precondition: xs1 is an exception set.

        return (item < funcXs1.GetArg(0));
    }
}

//-------------------------------------------------------------------------------------------
// VNExcSetUnion: - Given two exception sets, performs a set Union operation
//                  and returns the value number for the combined exception set.
//
// Arguments:     - The arguments must be applications of VNF_ExcSetCons or the empty set
//    xs0         - The value number of the first exception set
//    xs1         - The value number of the second exception set
//
// Return Value:  - The value number of the combined exception set
//
// Note: - Checks and relies upon the invariant that exceptions sets
//          1. Have no duplicate values
//          2. all elements in an exception set are in sorted order.
//
ValueNum ValueNumStore::VNExcSetUnion(ValueNum xs0, ValueNum xs1)
{
    if (xs0 == VNForEmptyExcSet())
    {
        return xs1;
    }
    else if (xs1 == VNForEmptyExcSet())
    {
        return xs0;
    }
    else
    {
        VNFuncApp funcXs0;
        bool      b0 = GetVNFunc(xs0, &funcXs0);
        assert(b0 && funcXs0.FuncIs(VNF_ExcSetCons)); // Precondition: xs0 is an exception set.
        VNFuncApp funcXs1;
        bool      b1 = GetVNFunc(xs1, &funcXs1);
        assert(b1 && funcXs1.FuncIs(VNF_ExcSetCons)); // Precondition: xs1 is an exception set.
        ValueNum res = NoVN;
        if (funcXs0.GetArg(0) < funcXs1.GetArg(0))
        {
            assert(VNCheckAscending(funcXs0.GetArg(0), funcXs0.GetArg(1)));

            // add the lower one (from xs0) to the result, advance xs0
            res = VNForFuncNoFolding(TYP_REF, VNF_ExcSetCons, funcXs0.GetArg(0), VNExcSetUnion(funcXs0.GetArg(1), xs1));
        }
        else if (funcXs0.GetArg(0) == funcXs1.GetArg(0))
        {
            assert(VNCheckAscending(funcXs0.GetArg(0), funcXs0.GetArg(1)));
            assert(VNCheckAscending(funcXs1.GetArg(0), funcXs1.GetArg(1)));

            // Equal elements; add one (from xs0) to the result, advance both sets
            res = VNForFuncNoFolding(TYP_REF, VNF_ExcSetCons, funcXs0.GetArg(0),
                                     VNExcSetUnion(funcXs0.GetArg(1), funcXs1.GetArg(1)));
        }
        else
        {
            assert(funcXs0.GetArg(0) > funcXs1.GetArg(0));
            assert(VNCheckAscending(funcXs1.GetArg(0), funcXs1.GetArg(1)));

            // add the lower one (from xs1) to the result, advance xs1
            res = VNForFuncNoFolding(TYP_REF, VNF_ExcSetCons, funcXs1.GetArg(0), VNExcSetUnion(xs0, funcXs1.GetArg(1)));
        }

        return res;
    }
}

//--------------------------------------------------------------------------------
// VNPExcSetUnion: - Returns a Value Number Pair that represents the set union
//                   for both parts.
//                   (see VNExcSetUnion for more details)
//
// Notes:   - This method is used to form a Value Number Pair when we
//            want both the Liberal and Conservative Value Numbers
//
ValueNumPair ValueNumStore::VNPExcSetUnion(ValueNumPair xs0vnp, ValueNumPair xs1vnp)
{
    return ValueNumPair(VNExcSetUnion(xs0vnp.GetLiberal(), xs1vnp.GetLiberal()),
                        VNExcSetUnion(xs0vnp.GetConservative(), xs1vnp.GetConservative()));
}

//-------------------------------------------------------------------------------------------
// VNExcSetIntersection: - Given two exception sets, performs a set Intersection operation
//                         and returns the value number for this exception set.
//
// Arguments:     - The arguments must be applications of VNF_ExcSetCons or the empty set
//    xs0         - The value number of the first exception set
//    xs1         - The value number of the second exception set
//
// Return Value:  - The value number of the new exception set.
//                  if the e are no values in common then VNForEmptyExcSet() is returned.
//
// Note: - Checks and relies upon the invariant that exceptions sets
//          1. Have no duplicate values
//          2. all elements in an exception set are in sorted order.
//
ValueNum ValueNumStore::VNExcSetIntersection(ValueNum xs0, ValueNum xs1)
{
    if ((xs0 == VNForEmptyExcSet()) || (xs1 == VNForEmptyExcSet()))
    {
        return VNForEmptyExcSet();
    }
    else
    {
        VNFuncApp funcXs0;
        bool      b0 = GetVNFunc(xs0, &funcXs0);
        assert(b0 && funcXs0.FuncIs(VNF_ExcSetCons)); // Precondition: xs0 is an exception set.
        VNFuncApp funcXs1;
        bool      b1 = GetVNFunc(xs1, &funcXs1);
        assert(b1 && funcXs1.FuncIs(VNF_ExcSetCons)); // Precondition: xs1 is an exception set.
        ValueNum res = NoVN;

        if (funcXs0.GetArg(0) < funcXs1.GetArg(0))
        {
            assert(VNCheckAscending(funcXs0.GetArg(0), funcXs0.GetArg(1)));
            res = VNExcSetIntersection(funcXs0.GetArg(1), xs1);
        }
        else if (funcXs0.GetArg(0) == funcXs1.GetArg(0))
        {
            assert(VNCheckAscending(funcXs0.GetArg(0), funcXs0.GetArg(1)));
            assert(VNCheckAscending(funcXs1.GetArg(0), funcXs1.GetArg(1)));

            // Equal elements; Add it to the result.
            res = VNForFunc(TYP_REF, VNF_ExcSetCons, funcXs0.GetArg(0),
                            VNExcSetIntersection(funcXs0.GetArg(1), funcXs1.GetArg(1)));
        }
        else
        {
            assert(funcXs0.GetArg(0) > funcXs1.GetArg(0));
            assert(VNCheckAscending(funcXs1.GetArg(0), funcXs1.GetArg(1)));
            res = VNExcSetIntersection(xs0, funcXs1.GetArg(1));
        }

        return res;
    }
}

//--------------------------------------------------------------------------------
// VNPExcSetIntersection: - Returns a Value Number Pair that represents the set
//                 intersection for both parts.
//                 (see VNExcSetIntersection for more details)
//
// Notes:   - This method is used to form a Value Number Pair when we
//            want both the Liberal and Conservative Value Numbers
//
ValueNumPair ValueNumStore::VNPExcSetIntersection(ValueNumPair xs0vnp, ValueNumPair xs1vnp)
{
    return ValueNumPair(VNExcSetIntersection(xs0vnp.GetLiberal(), xs1vnp.GetLiberal()),
                        VNExcSetIntersection(xs0vnp.GetConservative(), xs1vnp.GetConservative()));
}

//----------------------------------------------------------------------------------------
// VNExcIsSubset     - Given two exception sets, returns true when vnCandidateSet is a
//                     subset of vnFullSet
//
// Arguments:        - The arguments must be applications of VNF_ExcSetCons or the empty set
//    vnFullSet      - The value number of the 'full' exception set
//    vnCandidateSet - The value number of the 'candidate' exception set
//
// Return Value:     - Returns true if every singleton ExcSet value in the vnCandidateSet
//                     is also present in the vnFullSet.
//
// Note: - Checks and relies upon the invariant that exceptions sets
//          1. Have no duplicate values
//          2. all elements in an exception set are in sorted order.
//
bool ValueNumStore::VNExcIsSubset(ValueNum vnFullSet, ValueNum vnCandidateSet)
{
    if (vnCandidateSet == VNForEmptyExcSet())
    {
        return true;
    }
    else if ((vnFullSet == VNForEmptyExcSet()) || (vnFullSet == ValueNumStore::NoVN))
    {
        return false;
    }

    VNFuncApp funcXsFull;
    bool      b0 = GetVNFunc(vnFullSet, &funcXsFull);
    assert(b0 && funcXsFull.FuncIs(VNF_ExcSetCons)); // Precondition: vnFullSet is an exception set.
    VNFuncApp funcXsCand;
    bool      b1 = GetVNFunc(vnCandidateSet, &funcXsCand);
    assert(b1 && funcXsCand.FuncIs(VNF_ExcSetCons)); // Precondition: vnCandidateSet is an exception set.

    ValueNum vnFullSetPrev = VNForNull();
    ValueNum vnCandSetPrev = VNForNull();

    ValueNum vnFullSetRemainder = funcXsFull.GetArg(1);
    ValueNum vnCandSetRemainder = funcXsCand.GetArg(1);

    while (true)
    {
        ValueNum vnFullSetItem = funcXsFull.GetArg(0);
        ValueNum vnCandSetItem = funcXsCand.GetArg(0);

        // Enforce that both sets are sorted by increasing ValueNumbers
        //
        assert(vnFullSetItem > vnFullSetPrev);
        assert(vnCandSetItem >= vnCandSetPrev); // equal when we didn't advance the candidate set

        if (vnFullSetItem > vnCandSetItem)
        {
            // The Full set does not contain the vnCandSetItem
            return false;
        }
        // now we must have (vnFullSetItem <= vnCandSetItem)

        // When we have a matching value we advance the candidate set
        //
        if (vnFullSetItem == vnCandSetItem)
        {
            // Have we finished matching?
            //
            if (vnCandSetRemainder == VNForEmptyExcSet())
            {
                // We matched every item in the candidate set'
                //
                return true;
            }

            // Advance the candidate set
            //
            b1 = GetVNFunc(vnCandSetRemainder, &funcXsCand);
            assert(b1 && funcXsCand.FuncIs(VNF_ExcSetCons)); // Precondition: vnCandSetRemainder is an exception
                                                             // set.
            vnCandSetRemainder = funcXsCand.GetArg(1);
        }

        if (vnFullSetRemainder == VNForEmptyExcSet())
        {
            // No more items are left in the full exception set
            return false;
        }

        //
        // We will advance the full set
        //
        b0 = GetVNFunc(vnFullSetRemainder, &funcXsFull);
        assert(b0 && funcXsFull.FuncIs(VNF_ExcSetCons)); // Precondition: vnFullSetRemainder is an exception set.
        vnFullSetRemainder = funcXsFull.GetArg(1);

        vnFullSetPrev = vnFullSetItem;
        vnCandSetPrev = vnCandSetItem;
    }
}

//----------------------------------------------------------------------------------------
// VNPExcIsSubset     - Given two exception sets, returns true when both the liberal and
//                      conservative value numbers of vnpCandidateSet represent subsets of
//                      the corresponding numbers in vnpFullSet (see VNExcIsSubset).
//
bool ValueNumStore::VNPExcIsSubset(ValueNumPair vnpFullSet, ValueNumPair vnpCandidateSet)
{
    return VNExcIsSubset(vnpFullSet.GetLiberal(), vnpCandidateSet.GetLiberal()) &&
           VNExcIsSubset(vnpFullSet.GetConservative(), vnpCandidateSet.GetConservative());
}

//-------------------------------------------------------------------------------------
// VNUnpackExc: - Given a ValueNum 'vnWx, return via write back parameters both
//                the normal and the exception set components.
//
// Arguments:
//    vnWx        - A value number, it may have an exception set
//    pvn         - a write back pointer to the normal value portion of 'vnWx'
//    pvnx        - a write back pointer for the exception set portion of 'vnWx'
//
// Return Values: - This method signature is void but returns two values using
//                  the write back parameters.
//
// Note: When 'vnWx' does not have an exception set, the original value is the
//       normal value and is written to 'pvn' and VNForEmptyExcSet() is
//       written to 'pvnx'.
//       When we have an exception set 'vnWx' will be a VN func with m_func
//       equal to VNF_ValWithExc.
//
void ValueNumStore::VNUnpackExc(ValueNum vnWx, ValueNum* pvn, ValueNum* pvnx)
{
    assert(vnWx != NoVN);
    if (!IsVNBinFunc(vnWx, VNF_ValWithExc, pvn, pvnx))
    {
        *pvn  = vnWx;
        *pvnx = VNForEmptyExcSet();
    }
}

//-------------------------------------------------------------------------------------
// VNPUnpackExc: - Given a ValueNumPair 'vnpWx, return via write back parameters
//                 both the normal and the exception set components.
//                 (see VNUnpackExc for more details)
//
// Notes:   - This method is used to form a Value Number Pair when we
//            want both the Liberal and Conservative Value Numbers
//
void ValueNumStore::VNPUnpackExc(ValueNumPair vnpWx, ValueNumPair* pvnp, ValueNumPair* pvnpx)
{
    VNUnpackExc(vnpWx.GetLiberal(), pvnp->GetLiberalAddr(), pvnpx->GetLiberalAddr());
    VNUnpackExc(vnpWx.GetConservative(), pvnp->GetConservativeAddr(), pvnpx->GetConservativeAddr());
}

//-------------------------------------------------------------------------------------
// VNUnionExcSet: - Given a ValueNum 'vnWx' and a current 'vnExcSet', return an
//                  exception set of the Union of both exception sets.
//
// Arguments:
//    vnWx        - A value number, it may have an exception set
//    vnExcSet    - The value number for the current exception set
//
// Return Values: - The value number of the Union of the exception set of 'vnWx'
//                  with the current 'vnExcSet'.
//
// Note: When 'vnWx' does not have an exception set, 'vnExcSet' is returned.
//
ValueNum ValueNumStore::VNUnionExcSet(ValueNum vnWx, ValueNum vnExcSet)
{
    assert(vnWx != NoVN);
    ValueNum excVN;
    if (IsVNBinFunc(vnWx, VNF_ValWithExc, nullptr, &excVN))
    {
        vnExcSet = VNExcSetUnion(excVN, vnExcSet);
    }
    return vnExcSet;
}

//-------------------------------------------------------------------------------------
// VNPUnionExcSet: - Given a ValueNum 'vnWx' and a current 'excSet', return an
//                   exception set of the Union of both exception sets.
//                   (see VNUnionExcSet for more details)
//
// Notes:   - This method is used to form a Value Number Pair when we
//            want both the Liberal and Conservative Value Numbers
//
ValueNumPair ValueNumStore::VNPUnionExcSet(ValueNumPair vnpWx, ValueNumPair vnpExcSet)
{
    return ValueNumPair(VNUnionExcSet(vnpWx.GetLiberal(), vnpExcSet.GetLiberal()),
                        VNUnionExcSet(vnpWx.GetConservative(), vnpExcSet.GetConservative()));
}

//--------------------------------------------------------------------------------
// VNNormalValue: - Returns a Value Number that represents the result for the
//                  normal (non-exceptional) evaluation for the expression.
//
// Arguments:
//    vn         - The Value Number for the expression, including any excSet.
//                 This excSet is an optional item and represents the set of
//                 possible exceptions for the expression.
//
// Return Value:
//               - The Value Number for the expression without the exception set.
//                 This can be the original 'vn', when there are no exceptions.
//
// Notes:        - Whenever we have an exception set the Value Number will be
//                 a VN func with VNF_ValWithExc.
//                 This VN func has the normal value as m_args[0]
//
ValueNum ValueNumStore::VNNormalValue(ValueNum vn)
{
    ValueNum normalVN;
    if (IsVNBinFunc(vn, VNF_ValWithExc, &normalVN))
    {
        return normalVN;
    }
    return vn;
}

//------------------------------------------------------------------------------------
// VNMakeNormalUnique:
//
// Arguments:
//    vn         - The current Value Number for the expression, including any excSet.
//                 This excSet is an optional item and represents the set of
//                 possible exceptions for the expression.
//
// Return Value:
//               - The normal value is set to a new unique VN, while keeping
//                 the excSet (if any)
//
ValueNum ValueNumStore::VNMakeNormalUnique(ValueNum orig)
{
    // First Unpack the existing Norm,Exc for 'elem'
    ValueNum vnOrigNorm;
    ValueNum vnOrigExcSet;
    VNUnpackExc(orig, &vnOrigNorm, &vnOrigExcSet);

    // Replace the normal value with a unique ValueNum
    ValueNum vnUnique = VNForExpr(m_compiler->compCurBB, TypeOfVN(vnOrigNorm));

    // Keep any ExcSet from 'elem'
    return VNWithExc(vnUnique, vnOrigExcSet);
}

//--------------------------------------------------------------------------------
// VNPMakeNormalUniquePair:
//
// Arguments:
//    vnp         - The Value Number Pair for the expression, including any excSet.
//
// Return Value:
//               - The normal values are set to a new unique VNs, while keeping
//                 the excSets (if any)
//
ValueNumPair ValueNumStore::VNPMakeNormalUniquePair(ValueNumPair vnp)
{
    return ValueNumPair(VNMakeNormalUnique(vnp.GetLiberal()), VNMakeNormalUnique(vnp.GetConservative()));
}

//------------------------------------------------------------------------------------
// VNUniqueWithExc:
//
// Arguments:
//    type       - The type for the unique Value Number
//    vnExcSet   - The Value Number for the exception set.
//
// Return Value:
//               - VN representing a "new, unique" value, with
//                 the exceptions contained in "vnExcSet".
//
ValueNum ValueNumStore::VNUniqueWithExc(var_types type, ValueNum vnExcSet)
{
    ValueNum normVN = VNForExpr(m_compiler->compCurBB, type);

    if (vnExcSet == VNForEmptyExcSet())
    {
        return normVN;
    }

#ifdef DEBUG
    VNFuncApp excSetFunc;
    assert(GetVNFunc(vnExcSet, &excSetFunc) && (excSetFunc.FuncIs(VNF_ExcSetCons)));
#endif // DEBUG

    return VNWithExc(normVN, vnExcSet);
}

//------------------------------------------------------------------------------------
// VNPUniqueWithExc:
//
// Arguments:
//    type       - The type for the unique Value Numbers
//    vnExcSet   - The Value Number Pair for the exception set.
//
// Return Value:
//               - VN Pair representing a "new, unique" value (liberal and conservative
//                 values will be equal), with the exceptions contained in "vnpExcSet".
//
// Notes:        - We use the same unique value number both for liberal and conservative
//                 portions of the pair to save memory (it would not be useful to make
//                 them different).
//
ValueNumPair ValueNumStore::VNPUniqueWithExc(var_types type, ValueNumPair vnpExcSet)
{
#ifdef DEBUG
    VNFuncApp excSetFunc;
    assert((GetVNFunc(vnpExcSet.GetLiberal(), &excSetFunc) && (excSetFunc.FuncIs(VNF_ExcSetCons))) ||
           (vnpExcSet.GetLiberal() == VNForEmptyExcSet()));
    assert((GetVNFunc(vnpExcSet.GetConservative(), &excSetFunc) && (excSetFunc.FuncIs(VNF_ExcSetCons))) ||
           (vnpExcSet.GetConservative() == VNForEmptyExcSet()));
#endif // DEBUG

    ValueNum normVN = VNForExpr(m_compiler->compCurBB, type);

    return VNPWithExc(ValueNumPair(normVN, normVN), vnpExcSet);
}

//--------------------------------------------------------------------------------
// VNNormalValue: - Returns a Value Number that represents the result for the
//                  normal (non-exceptional) evaluation for the expression.
//
// Arguments:
//    vnp        - The Value Number Pair for the expression, including any excSet.
//                 This excSet is an optional item and represents the set of
//                 possible exceptions for the expression.
//    vnk        - The ValueNumKind either liberal or conservative
//
// Return Value:
//               - The Value Number for the expression without the exception set.
//                 This can be the original 'vn', when there are no exceptions.
//
// Notes:        - Whenever we have an exception set the Value Number will be
//                 a VN func with VNF_ValWithExc.
//                 This VN func has the normal value as m_args[0]
//
ValueNum ValueNumStore::VNNormalValue(ValueNumPair vnp, ValueNumKind vnk)
{
    return VNNormalValue(vnp.Get(vnk));
}

//--------------------------------------------------------------------------------
// VNPNormalPair: - Returns a Value Number Pair that represents the result for the
//                  normal (non-exceptional) evaluation for the expression.
//                  (see VNNormalValue for more details)
// Arguments:
//    vnp         - The Value Number Pair for the expression, including any excSet.
//
// Notes:         - This method is used to form a Value Number Pair using both
//                  the Liberal and Conservative Value Numbers normal (non-exceptional)
//
ValueNumPair ValueNumStore::VNPNormalPair(ValueNumPair vnp)
{
    return ValueNumPair(VNNormalValue(vnp.GetLiberal()), VNNormalValue(vnp.GetConservative()));
}

//---------------------------------------------------------------------------
// VNExceptionSet: - Returns a Value Number that represents the set of possible
//                   exceptions that could be encountered for the expression.
//
// Arguments:
//    vn         - The Value Number for the expression, including any excSet.
//                 This excSet is an optional item and represents the set of
//                 possible exceptions for the expression.
//
// Return Value:
//               - The Value Number for the set of exceptions of the expression.
//                 If the 'vn' has no exception set then a special Value Number
//                 representing the empty exception set is returned.
//
// Notes:        - Whenever we have an exception set the Value Number will be
//                 a VN func with VNF_ValWithExc.
//                 This VN func has the exception set as m_args[1]
//
ValueNum ValueNumStore::VNExceptionSet(ValueNum vn)
{
    ValueNum excVN;
    if (IsVNBinFunc(vn, VNF_ValWithExc, nullptr, &excVN))
    {
        return excVN;
    }
    return VNForEmptyExcSet();
}

//--------------------------------------------------------------------------------
// VNPExceptionSet:    - Returns a Value Number Pair that represents the set of possible
//                 exceptions that could be encountered for the expression.
//                 (see VNExceptionSet for more details)
//
// Notes:        - This method is used to form a Value Number Pair when we
//                 want both the Liberal and Conservative Value Numbers
//
ValueNumPair ValueNumStore::VNPExceptionSet(ValueNumPair vnp)
{
    return ValueNumPair(VNExceptionSet(vnp.GetLiberal()), VNExceptionSet(vnp.GetConservative()));
}

//---------------------------------------------------------------------------
// VNWithExc:    - Returns a Value Number that also can have both a normal value
//                 as well as am exception set.
//
// Arguments:
//    vn         - The current Value Number for the expression, it may include
//                 an exception set.
//    excSet     - The Value Number representing the new exception set that
//                 is to be added to any exceptions already present in 'vn'
//
// Return Value:
//               - The new Value Number for the combination the two inputs.
//                 If the 'excSet' is the special Value Number representing
//                 the empty exception set then 'vn' is returned.
//
// Notes:        - We use a Set Union operation, 'VNExcSetUnion', to add any
//                 new exception items from  'excSet' to the existing set.
//
ValueNum ValueNumStore::VNWithExc(ValueNum vn, ValueNum excSet)
{
    if (excSet == VNForEmptyExcSet())
    {
        return vn;
    }
    else
    {
        ValueNum vnNorm;
        ValueNum vnX;
        VNUnpackExc(vn, &vnNorm, &vnX);
        return VNForFuncNoFolding(TypeOfVN(vnNorm), VNF_ValWithExc, vnNorm, VNExcSetUnion(vnX, excSet));
    }
}

//--------------------------------------------------------------------------------
// VNPWithExc:   - Returns a Value Number Pair that also can have both a normal value
//                 as well as am exception set.
//                 (see VNWithExc for more details)
//
// Notes:        = This method is used to form a Value Number Pair when we
//                 want both the Liberal and Conservative Value Numbers
//
ValueNumPair ValueNumStore::VNPWithExc(ValueNumPair vnp, ValueNumPair excSetVNP)
{
    return ValueNumPair(VNWithExc(vnp.GetLiberal(), excSetVNP.GetLiberal()),
                        VNWithExc(vnp.GetConservative(), excSetVNP.GetConservative()));
}

bool ValueNumStore::IsKnownNonNull(ValueNum vn)
{
    if (vn == NoVN)
    {
        return false;
    }

    // Ignore corner cases like a SIMD value - SIMD could be a base address of an indirection
    // (e.g. SVE GatherVector, a vector of addresses).
    var_types vnType = TypeOfVN(vn);
    if ((vnType != TYP_I_IMPL) && (vnType != TYP_REF) && (vnType != TYP_BYREF))
    {
        return false;
    }

    target_ssize_t offset;
    PeelOffsets(&vn, &offset);
    if ((offset < 0) || m_compiler->fgIsBigOffset(static_cast<size_t>(offset)))
    {
        return false;
    }

    auto vnVisitor = [this](ValueNum vn) -> VNVisit {
        if (vn != NoVN)
        {
            if (IsVNHandle(vn))
            {
                assert(CoercedConstantValue<size_t>(vn) != 0);
                return VNVisit::Continue;
            }

            VNFuncApp funcApp;
            if (GetVNFunc(vn, &funcApp) && ((s_vnfOpAttribs[funcApp.GetFunc()] & VNFOA_KnownNonNull) != 0))
            {
                return VNVisit::Continue;
            }
        }
        return VNVisit::Abort;
    };
    return VNVisitReachingVNs(vn, vnVisitor) == VNVisit::Continue;
}

ValueNumStore::Chunk::Chunk(CompAllocator alloc, ValueNum* pNextBaseVN, var_types typ, ChunkExtraAttribs attribs)
    : m_defs(nullptr)
    , m_numUsed(0)
    , m_baseVN(*pNextBaseVN)
    , m_typ(typ)
    , m_attribs(attribs)
    , m_funcAppElemSize(0)
{
    // Allocate "m_defs" here, according to the typ/attribs pair.
    switch (attribs)
    {
        case CEA_Const:
            switch (typ)
            {
                case TYP_INT:
                    m_defs = new (alloc) Alloc<TYP_INT>::Type[ChunkSize];
                    break;
                case TYP_FLOAT:
                    m_defs = new (alloc) Alloc<TYP_FLOAT>::Type[ChunkSize];
                    break;
                case TYP_LONG:
                    m_defs = new (alloc) Alloc<TYP_LONG>::Type[ChunkSize];
                    break;
                case TYP_DOUBLE:
                    m_defs = new (alloc) Alloc<TYP_DOUBLE>::Type[ChunkSize];
                    break;
                case TYP_BYREF:
                    m_defs = new (alloc) Alloc<TYP_BYREF>::Type[ChunkSize];
                    break;
                case TYP_REF:
                    // We allocate space for a single REF constant, NULL, so we can access these values uniformly.
                    // Since this value is always the same, we represent it as a static.
                    m_defs = &s_specialRefConsts[0];
                    break; // Nothing to do.

#if defined(FEATURE_SIMD)
                case TYP_SIMD8:
                {
                    m_defs = new (alloc) Alloc<TYP_SIMD8>::Type[ChunkSize];
                    break;
                }

                case TYP_SIMD12:
                {
                    m_defs = new (alloc) Alloc<TYP_SIMD12>::Type[ChunkSize];
                    break;
                }

                case TYP_SIMD16:
                {
                    m_defs = new (alloc) Alloc<TYP_SIMD16>::Type[ChunkSize];
                    break;
                }

#if defined(TARGET_XARCH)
                case TYP_SIMD32:
                {
                    m_defs = new (alloc) Alloc<TYP_SIMD32>::Type[ChunkSize];
                    break;
                }

                case TYP_SIMD64:
                {
                    m_defs = new (alloc) Alloc<TYP_SIMD64>::Type[ChunkSize];
                    break;
                }

#elif defined(TARGET_ARM64)
                case TYP_SIMD:
                {
                    m_defs = new (alloc) Alloc<TYP_SIMD>::Type[ChunkSize];
                    break;
                }

#endif // TARGET_XARCH

#if defined(FEATURE_MASKED_HW_INTRINSICS)
                case TYP_MASK:
                {
                    m_defs = new (alloc) Alloc<TYP_MASK>::Type[ChunkSize];
                    break;
                }
#endif // FEATURE_MASKED_HW_INTRINSICS
#endif // FEATURE_SIMD

                default:
                    assert(false); // Should not reach here.
            }
            break;

        case CEA_Handle:
            m_defs = new (alloc) VNHandle[ChunkSize];
            break;

        case CEA_PhiDef:
            m_defs = new (alloc) VNPhiDef[ChunkSize];
            break;

        case CEA_MemoryPhiDef:
            m_defs = new (alloc) VNMemoryPhiDef[ChunkSize];
            break;

        case CEA_Func0:
            m_defs            = new (alloc) VNFunc[ChunkSize];
            m_funcAppElemSize = sizeof(VNDefFuncAppFlexible) + sizeof(ValueNum) * 0;
            break;

        case CEA_Func1:
            m_funcAppElemSize = sizeof(VNDefFuncAppFlexible) + sizeof(ValueNum) * 1;
            m_defs            = alloc.allocate<char>(m_funcAppElemSize * ChunkSize);
            break;
        case CEA_Func2:
            m_funcAppElemSize = sizeof(VNDefFuncAppFlexible) + sizeof(ValueNum) * 2;
            m_defs            = alloc.allocate<char>(m_funcAppElemSize * ChunkSize);
            break;
        case CEA_Func3:
            m_funcAppElemSize = sizeof(VNDefFuncAppFlexible) + sizeof(ValueNum) * 3;
            m_defs            = alloc.allocate<char>(m_funcAppElemSize * ChunkSize);
            break;
        case CEA_Func4:
            m_funcAppElemSize = sizeof(VNDefFuncAppFlexible) + sizeof(ValueNum) * 4;
            m_defs            = alloc.allocate<char>(m_funcAppElemSize * ChunkSize);
            break;
        default:
            unreached();
    }
    *pNextBaseVN += ChunkSize;
}

ValueNumStore::Chunk* ValueNumStore::GetAllocChunk(var_types typ, ChunkExtraAttribs attribs)
{
    Chunk*   res;
    unsigned index = attribs;
    ChunkNum cn    = m_curAllocChunk[typ][index];
    if (cn != NoChunk)
    {
        res = m_chunks.Get(cn);
        if (res->m_numUsed < ChunkSize)
        {
            return res;
        }
    }
    // Otherwise, must allocate a new one.
    res                         = new (m_alloc) Chunk(m_alloc, &m_nextChunkBase, typ, attribs);
    cn                          = m_chunks.Push(res);
    m_curAllocChunk[typ][index] = cn;
    return res;
}

//------------------------------------------------------------------------
// VnForConst: Return value number for a constant.
//
// Arguments:
//   cnsVal - `T` constant to return a VN for;
//   numMap - VNMap<T> map where `T` type constants should be stored;
//   varType - jit type for the `T`: TYP_INT for int, TYP_LONG for long etc.
//
// Return value:
//    value number for the given constant.
//
// Notes:
//   First try to find an existing VN for `cnsVal` in `numMap`,
//   if it fails then allocate a new `varType` chunk and return that.
//
template <typename T, typename NumMap>
ValueNum ValueNumStore::VnForConst(T cnsVal, NumMap* numMap, var_types varType)
{
    ValueNum* res = numMap->LookupPointerOrAdd(cnsVal, NoVN);
    if (*res == NoVN)
    {
        Chunk*   chunk               = GetAllocChunk(varType, CEA_Const);
        unsigned offsetWithinChunk   = chunk->AllocVN();
        *res                         = chunk->m_baseVN + offsetWithinChunk;
        T* chunkDefs                 = reinterpret_cast<T*>(chunk->m_defs);
        chunkDefs[offsetWithinChunk] = cnsVal;
    }
    return *res;
}

ValueNum ValueNumStore::VNForIntCon(INT32 cnsVal)
{
    if (IsSmallIntConst(cnsVal))
    {
        unsigned ind = cnsVal - SmallIntConstMin;
        ValueNum vn  = m_VNsForSmallIntConsts[ind];
        if (vn != NoVN)
        {
            return vn;
        }
        vn                          = VnForConst(cnsVal, GetIntCnsMap(), TYP_INT);
        m_VNsForSmallIntConsts[ind] = vn;
        return vn;
    }
    else
    {
        return VnForConst(cnsVal, GetIntCnsMap(), TYP_INT);
    }
}

ValueNum ValueNumStore::VNForIntPtrCon(ssize_t cnsVal)
{
#ifdef HOST_64BIT
    return VNForLongCon(cnsVal);
#else  // !HOST_64BIT
    return VNForIntCon(cnsVal);
#endif // !HOST_64BIT
}

ValueNum ValueNumStore::VNForLongCon(INT64 cnsVal)
{
    return VnForConst(cnsVal, GetLongCnsMap(), TYP_LONG);
}

ValueNum ValueNumStore::VNForFloatCon(float cnsVal)
{
    return VnForConst(cnsVal, GetFloatCnsMap(), TYP_FLOAT);
}

ValueNum ValueNumStore::VNForDoubleCon(double cnsVal)
{
    return VnForConst(cnsVal, GetDoubleCnsMap(), TYP_DOUBLE);
}

ValueNum ValueNumStore::VNForByrefCon(target_size_t cnsVal)
{
    return VnForConst(cnsVal, GetByrefCnsMap(), TYP_BYREF);
}

#if defined(FEATURE_SIMD)
ValueNum ValueNumStore::VNForSimd8Con(const simd8_t& cnsVal)
{
    return VnForConst(cnsVal, GetSimd8CnsMap(), TYP_SIMD8);
}

ValueNum ValueNumStore::VNForSimd12Con(const simd12_t& cnsVal)
{
    return VnForConst(cnsVal, GetSimd12CnsMap(), TYP_SIMD12);
}

ValueNum ValueNumStore::VNForSimd16Con(const simd16_t& cnsVal)
{
    return VnForConst(cnsVal, GetSimd16CnsMap(), TYP_SIMD16);
}

#if defined(TARGET_XARCH)
ValueNum ValueNumStore::VNForSimd32Con(const simd32_t& cnsVal)
{
    return VnForConst(cnsVal, GetSimd32CnsMap(), TYP_SIMD32);
}

ValueNum ValueNumStore::VNForSimd64Con(const simd64_t& cnsVal)
{
    return VnForConst(cnsVal, GetSimd64CnsMap(), TYP_SIMD64);
}

#elif defined(TARGET_ARM64)
ValueNum ValueNumStore::VNForSimdScalableCon(const simdscalable_t& cnsVal)
{
    return VnForConst(cnsVal, GetSimdScalableCnsMap(), TYP_SIMD);
}
#endif // TARGET_XARCH

#if defined(FEATURE_MASKED_HW_INTRINSICS)
ValueNum ValueNumStore::VNForSimdMaskCon(const simdmask_t& cnsVal)
{
    return VnForConst(simdmaskvalue_t::FromFixed(cnsVal), GetSimdMaskCnsMap(), TYP_MASK);
}

#if defined(TARGET_ARM64)
ValueNum ValueNumStore::VNForSimdMaskScalableCon(const simdmaskscalable_t& cnsVal)
{
    return VnForConst(simdmaskvalue_t::FromScalable(cnsVal), GetSimdMaskCnsMap(), TYP_MASK);
}
#endif // TARGET_ARM64
#endif // FEATURE_MASKED_HW_INTRINSICS
#endif // FEATURE_SIMD

ValueNum ValueNumStore::VNForGenericCon(var_types typ, uint8_t* cnsVal)
{
    // For now we only support these primitives, we can extend this list to FP, SIMD and structs in future.
    switch (typ)
    {
#define READ_VALUE(typ)                                                                                                \
    typ val = {};                                                                                                      \
    memcpy(&val, cnsVal, sizeof(typ));

        case TYP_UBYTE:
        {
            READ_VALUE(uint8_t);
            return VNForIntCon(val);
        }
        case TYP_BYTE:
        {
            READ_VALUE(int8_t);
            return VNForIntCon(val);
        }
        case TYP_SHORT:
        {
            READ_VALUE(int16_t);
            return VNForIntCon(val);
        }
        case TYP_USHORT:
        {
            READ_VALUE(uint16_t);
            return VNForIntCon(val);
        }
        case TYP_INT:
        {
            READ_VALUE(int32_t);
            return VNForIntCon(val);
        }
        case TYP_UINT:
        {
            READ_VALUE(uint32_t);
            return VNForIntCon(val);
        }
        case TYP_LONG:
        {
            READ_VALUE(int64_t);
            return VNForLongCon(val);
        }
        case TYP_ULONG:
        {
            READ_VALUE(uint64_t);
            return VNForLongCon(val);
        }
        case TYP_FLOAT:
        {
            READ_VALUE(float);
            return VNForFloatCon(val);
        }
        case TYP_DOUBLE:
        {
            READ_VALUE(double);
            return VNForDoubleCon(val);
        }
        case TYP_REF:
        {
            READ_VALUE(ssize_t);
            if (val == 0)
            {
                return VNForNull();
            }
            else
            {
                return VNForHandle(val, GTF_ICON_OBJ_HDL);
            }
        }
#if defined(FEATURE_SIMD)
        case TYP_SIMD8:
        {
            READ_VALUE(simd8_t);
            return VNForSimd8Con(val);
        }
        case TYP_SIMD12:
        {
            READ_VALUE(simd12_t);
            return VNForSimd12Con(val);
        }
        case TYP_SIMD16:
        {
            READ_VALUE(simd16_t);
            return VNForSimd16Con(val);
        }
#if defined(TARGET_XARCH)
        case TYP_SIMD32:
        {
            READ_VALUE(simd32_t);
            return VNForSimd32Con(val);
        }
        case TYP_SIMD64:
        {
            READ_VALUE(simd64_t);
            return VNForSimd64Con(val);
        }
#endif // TARGET_XARCH

#if defined(FEATURE_MASKED_HW_INTRINSICS)
        case TYP_MASK:
        {
            READ_VALUE(simdmask_t);
            return VNForSimdMaskCon(val);
        }
#endif // FEATURE_MASKED_HW_INTRINSICS
#endif // FEATURE_SIMD
        default:
            unreached();
            break;

#undef READ_VALUE
    }
}

ValueNum ValueNumStore::VNForCastOper(var_types castToType, bool srcIsUnsigned)
{
    assert(castToType != TYP_STRUCT);
    INT32 cnsVal = INT32(castToType) << INT32(VCA_BitCount);
    assert((cnsVal & INT32(VCA_ReservedBits)) == 0);

    if (srcIsUnsigned)
    {
        // We record the srcIsUnsigned by or-ing a 0x01
        cnsVal |= INT32(VCA_UnsignedSrc);
    }
    ValueNum result = VNForIntCon(cnsVal);

    return result;
}

//------------------------------------------------------------------------
// VNIgnoreIntToLongCast: Looks through a sign-extending int-to-long cast
//    or converts non-handle long-typed integral constants to int.
//
// Arguments:
//    vn - The value number to inspect.
//
// Return Value:
//    The value number of the original TYP_INT operand if 'vn' is a VNF_Cast
//    that sign-extends a TYP_INT to TYP_LONG; or the value number of a TYP_INT
//    constant if 'vn' is a non-handle TYP_LONG constant that fits in an int; otherwise, 'vn' itself.
//
ValueNum ValueNumStore::VNIgnoreIntToLongCast(ValueNum vn)
{
    if (TypeOfVN(vn) == TYP_LONG)
    {
        ValueNum srcVN, castInfoVN;
        if (IsVNBinFunc(vn, VNF_Cast, &srcVN, &castInfoVN))
        {
            var_types castToType;
            bool      srcIsUnsigned;
            GetCastOperFromVN(castInfoVN, &castToType, &srcIsUnsigned);
            if ((genActualType(castToType) == TYP_LONG) && (TypeOfVN(srcVN) == TYP_INT))
            {
                // A zero-extending cast preserves the sign-extended value only when the source is non-negative.
                if (!srcIsUnsigned || IsVNNeverNegative(srcVN))
                {
                    return srcVN;
                }
            }
        }

        // Also look through any non-handle long-typed integral constant that fits in an int.
        int intCns;
        if (IsVNIntegralConstant(vn, &intCns))
        {
            return VNForIntCon(intCns);
        }
    }
    return vn;
}

void ValueNumStore::GetCastOperFromVN(ValueNum vn, var_types* pCastToType, bool* pSrcIsUnsigned)
{
    assert(pCastToType != nullptr);
    assert(pSrcIsUnsigned != nullptr);
    assert(IsVNInt32Constant(vn));

    int value = GetConstantInt32(vn);
    assert(value >= 0);

    *pSrcIsUnsigned = (value & INT32(VCA_UnsignedSrc)) != 0;
    *pCastToType    = var_types(value >> INT32(VCA_BitCount));

    assert(VNForCastOper(*pCastToType, *pSrcIsUnsigned) == vn);
}

ValueNum ValueNumStore::VNForHandle(ssize_t cnsVal, GenTreeFlags handleFlags)
{
    assert((handleFlags & ~GTF_ICON_HDL_MASK) == 0);

    VNHandle handle;
    VNHandle::Initialize(&handle, cnsVal, handleFlags);
    ValueNum* res = GetHandleMap()->LookupPointerOrAdd(handle, NoVN);
    if (*res != NoVN)
    {
        return *res;
    }

    var_types       type              = Compiler::gtGetTypeForIconFlags(handleFlags);
    Chunk* const    c                 = GetAllocChunk(type, CEA_Handle);
    unsigned const  offsetWithinChunk = c->AllocVN();
    VNHandle* const chunkSlots        = reinterpret_cast<VNHandle*>(c->m_defs);

    chunkSlots[offsetWithinChunk] = handle;
    *res                          = c->m_baseVN + offsetWithinChunk;

    return *res;
}

ValueNum ValueNumStore::VNZeroForType(var_types typ)
{
    switch (typ)
    {
        case TYP_BYTE:
        case TYP_UBYTE:
        case TYP_SHORT:
        case TYP_USHORT:
        case TYP_INT:
        case TYP_UINT:
            return VNForIntCon(0);
        case TYP_LONG:
        case TYP_ULONG:
            return VNForLongCon(0);
        case TYP_FLOAT:
            return VNForFloatCon(0.0f);
        case TYP_DOUBLE:
            return VNForDoubleCon(0.0);
        case TYP_REF:
            return VNForNull();
        case TYP_BYREF:
            return VNForByrefCon(0);

#ifdef FEATURE_SIMD
        case TYP_SIMD8:
        {
            return VNForSimd8Con(simd8_t::Zero());
        }

        case TYP_SIMD12:
        {
            return VNForSimd12Con(simd12_t::Zero());
        }

        case TYP_SIMD16:
        {
            return VNForSimd16Con(simd16_t::Zero());
        }

#if defined(TARGET_XARCH)
        case TYP_SIMD32:
        {
            return VNForSimd32Con(simd32_t::Zero());
        }

        case TYP_SIMD64:
        {
            return VNForSimd64Con(simd64_t::Zero());
        }
#elif defined(TARGET_ARM64)
        case TYP_SIMD:
        {
            return VNForSimdScalableCon(simdscalable_t::Zero());
        }
#endif // TARGET_XARCH

#if defined(FEATURE_MASKED_HW_INTRINSICS)
        case TYP_MASK:
        {
            return VNForSimdMaskCon(simdmask_t::Zero());
        }
#endif // FEATURE_MASKED_HW_INTRINSICS
#endif // FEATURE_SIMD

        // These should be unreached.
        default:
            unreached(); // Should handle all types.
    }
}

ValueNum ValueNumStore::VNForZeroObj(ClassLayout* layout)
{
    assert(layout != nullptr);

    ValueNum layoutVN  = VNForIntPtrCon(reinterpret_cast<ssize_t>(layout));
    ValueNum zeroObjVN = VNForFunc(TYP_STRUCT, VNF_ZeroObj, layoutVN);

    return zeroObjVN;
}

// Returns the value number for one of the given "typ".
// It returns NoVN for a "typ" that has no one value, such as TYP_REF.
ValueNum ValueNumStore::VNOneForType(var_types typ)
{
    switch (typ)
    {
        case TYP_BYTE:
        case TYP_UBYTE:
        case TYP_SHORT:
        case TYP_USHORT:
        case TYP_INT:
        case TYP_UINT:
            return VNForIntCon(1);
        case TYP_LONG:
        case TYP_ULONG:
            return VNForLongCon(1);
        case TYP_FLOAT:
            return VNForFloatCon(1.0f);
        case TYP_DOUBLE:
            return VNForDoubleCon(1.0);

        default:
        {
            assert(!varTypeIsSIMD(typ));
            return NoVN;
        }
    }
}

ValueNum ValueNumStore::VNAllBitsForType(var_types typ, unsigned elementCount)
{
    switch (typ)
    {
        case TYP_INT:
        case TYP_UINT:
        {
            return VNForIntCon(0xFFFFFFFF);
        }

        case TYP_LONG:
        case TYP_ULONG:
        {
            return VNForLongCon(0xFFFFFFFFFFFFFFFF);
        }

#ifdef FEATURE_SIMD
        case TYP_SIMD8:
        {
            return VNForSimd8Con(simd8_t::AllBitsSet());
        }

        case TYP_SIMD12:
        {
            return VNForSimd12Con(simd12_t::AllBitsSet());
        }

        case TYP_SIMD16:
        {
            return VNForSimd16Con(simd16_t::AllBitsSet());
        }

#if defined(TARGET_XARCH)
        case TYP_SIMD32:
        {
            return VNForSimd32Con(simd32_t::AllBitsSet());
        }

        case TYP_SIMD64:
        {
            return VNForSimd64Con(simd64_t::AllBitsSet());
        }

#elif defined(TARGET_ARM64)
        case TYP_SIMD:
        {
            return VNForSimdScalableCon(simdscalable_t::AllBitsSet());
        }
#endif // TARGET_XARCH

#if defined(FEATURE_MASKED_HW_INTRINSICS)
        case TYP_MASK:
        {
#if defined(TARGET_ARM64)
            return VNForSimdMaskScalableCon(simdmaskscalable_t::AllBitsSet());
#else
            return VNForSimdMaskCon(simdmask_t::AllBitsSet(elementCount));
#endif // TARGET_ARM64
        }
#endif // FEATURE_MASKED_HW_INTRINSICS
#endif // FEATURE_SIMD

        default:
        {
            return NoVN;
        }
    }
}

#ifdef FEATURE_SIMD
template <typename TSimd>
TSimd BroadcastConstantToSimd(ValueNumStore* vns, var_types baseType, ValueNum argVN)
{
    assert(vns->IsVNConstant(argVN));
    assert(!varTypeIsSIMD(vns->TypeOfVN(argVN)));

    TSimd result = {};

    switch (baseType)
    {
        case TYP_FLOAT:
        {
            float arg = vns->GetConstantSingle(argVN);
            BroadcastConstantToSimd<TSimd, float>(&result, arg);
            break;
        }

        case TYP_DOUBLE:
        {
            double arg = vns->GetConstantDouble(argVN);
            BroadcastConstantToSimd<TSimd, double>(&result, arg);
            break;
        }

        case TYP_BYTE:
        case TYP_UBYTE:
        {
            uint8_t arg = static_cast<uint8_t>(vns->GetConstantInt32(argVN));
            BroadcastConstantToSimd<TSimd, uint8_t>(&result, arg);
            break;
        }

        case TYP_SHORT:
        case TYP_USHORT:
        {
            uint16_t arg = static_cast<uint16_t>(vns->GetConstantInt32(argVN));
            BroadcastConstantToSimd<TSimd, uint16_t>(&result, arg);
            break;
        }

        case TYP_INT:
        case TYP_UINT:
        {
            uint32_t arg = static_cast<uint32_t>(vns->GetConstantInt32(argVN));
            BroadcastConstantToSimd<TSimd, uint32_t>(&result, arg);
            break;
        }

        case TYP_LONG:
        case TYP_ULONG:
        {
            uint64_t arg = static_cast<uint64_t>(vns->GetConstantInt64(argVN));
            BroadcastConstantToSimd<TSimd, uint64_t>(&result, arg);
            break;
        }

        default:
        {
            unreached();
        }
    }

    return result;
}

#if defined(TARGET_ARM64)
simdscalable_t BroadcastConstantToSimdScalable(ValueNumStore* vns, var_types baseType, ValueNum argVN)
{
    assert(vns->IsVNConstant(argVN));
    assert(!varTypeIsSIMD(vns->TypeOfVN(argVN)));

    simdscalable_t result = {};

    switch (baseType)
    {
        case TYP_FLOAT:
        {
            float arg = vns->GetConstantSingle(argVN);
            BroadcastConstantToSimdScalable<float>(&result, baseType, arg);
            break;
        }

        case TYP_DOUBLE:
        {
            double arg = vns->GetConstantDouble(argVN);
            BroadcastConstantToSimdScalable<double>(&result, baseType, arg);
            break;
        }

        case TYP_BYTE:
        case TYP_UBYTE:
        {
            uint8_t arg = static_cast<uint8_t>(vns->GetConstantInt32(argVN));
            BroadcastConstantToSimdScalable<uint8_t>(&result, baseType, arg);
            break;
        }

        case TYP_SHORT:
        case TYP_USHORT:
        {
            uint16_t arg = static_cast<uint16_t>(vns->GetConstantInt32(argVN));
            BroadcastConstantToSimdScalable<uint16_t>(&result, baseType, arg);
            break;
        }

        case TYP_INT:
        case TYP_UINT:
        {
            uint32_t arg = static_cast<uint32_t>(vns->GetConstantInt32(argVN));
            BroadcastConstantToSimdScalable<uint32_t>(&result, baseType, arg);
            break;
        }

        case TYP_LONG:
        case TYP_ULONG:
        {
            uint64_t arg = static_cast<uint64_t>(vns->GetConstantInt64(argVN));
            BroadcastConstantToSimdScalable<uint64_t>(&result, baseType, arg);
            break;
        }

        default:
        {
            unreached();
        }
    }

    return result;
}
#endif // defined TARGET_ARM64

ValueNum ValueNumStore::VNBroadcastForSimdType(var_types simdType, var_types simdBaseType, ValueNum valVN)
{
    assert(varTypeIsSIMD(simdType));

    switch (simdType)
    {
        case TYP_SIMD8:
        {
            simd8_t result = BroadcastConstantToSimd<simd8_t>(this, simdBaseType, valVN);
            return VNForSimd8Con(result);
        }

        case TYP_SIMD12:
        {
            simd12_t result = BroadcastConstantToSimd<simd12_t>(this, simdBaseType, valVN);
            return VNForSimd12Con(result);
        }

        case TYP_SIMD16:
        {
            simd16_t result = BroadcastConstantToSimd<simd16_t>(this, simdBaseType, valVN);
            return VNForSimd16Con(result);
        }

#if defined(TARGET_XARCH)
        case TYP_SIMD32:
        {
            simd32_t result = BroadcastConstantToSimd<simd32_t>(this, simdBaseType, valVN);
            return VNForSimd32Con(result);
        }

        case TYP_SIMD64:
        {
            simd64_t result = BroadcastConstantToSimd<simd64_t>(this, simdBaseType, valVN);
            return VNForSimd64Con(result);
        }

#elif defined(TARGET_ARM64)
        case TYP_SIMD:
        {
            simdscalable_t result = BroadcastConstantToSimdScalable(this, simdBaseType, valVN);
            return VNForSimdScalableCon(result);
        }

#endif // TARGET_XARCH

        default:
        {
            unreached();
        }
    }
}

ValueNum ValueNumStore::VNOneForSimdType(var_types simdType, var_types simdBaseType)
{
    ValueNum oneVN = VNOneForType(simdBaseType);
    return VNBroadcastForSimdType(simdType, simdBaseType, oneVN);
}

ValueNum ValueNumStore::VNForSimdType(unsigned simdSize, var_types simdBaseType, var_types auxiliaryType)
{
    // Both types fit in a byte. Reserve zero in the upper byte for no auxiliary type,
    // preserving the base-type constant for the common case.
    unsigned encodedTypes = static_cast<unsigned>(simdBaseType);
    if (auxiliaryType != TYP_UNKNOWN)
    {
        encodedTypes |= (static_cast<unsigned>(auxiliaryType) + 1) << SimdTypeBits;
    }

    ValueNum baseTypeVN = VNForIntCon(encodedTypes);
    ValueNum sizeVN     = VNForIntCon(simdSize);
    ValueNum simdTypeVN = VNForFunc(TYP_REF, VNF_SimdType, sizeVN, baseTypeVN);

    return simdTypeVN;
}

bool ValueNumStore::VNIsVectorNaN(var_types simdType, var_types simdBaseType, ValueNum valVN)
{
    assert(varTypeIsSIMD(simdType));

#if defined(TARGET_ARM64)
    if (simdType == TYP_SIMD)
    {
        simdscalable_t scalableVector = GetConstantSimdScalable(valVN);

        if (scalableVector.IsAllBitsSet())
        {
            return true;
        }

        if (scalableVector.IsZero() || (scalableVector.gtSimdScalableKind != SimdScalableRepeated) ||
            (scalableVector.gtSimdScalableBaseType != simdBaseType))
        {
            return false;
        }

        if (simdBaseType == TYP_FLOAT)
        {
            return FloatingPointUtils::isNaN(scalableVector.gtSimdScalableIndexF32[0]);
        }

        assert(simdBaseType == TYP_DOUBLE);
        return FloatingPointUtils::isNaN(scalableVector.gtSimdScalableIndexF64[0]);
    }
#endif // TARGET_ARM64

    simd_t   vector       = GetConstantSimd(valVN);
    uint32_t elementCount = GenTreeVecCon::ElementCount(genTypeSize(simdType), simdBaseType);

    for (uint32_t i = 0; i < elementCount; i++)
    {
        double element = EvaluateGetElementFloating(simdBaseType, vector, i);

        if (!FloatingPointUtils::isNaN(element))
        {
            return false;
        }
    }

    return true;
}

bool ValueNumStore::VNIsVectorNegativeZero(var_types simdType, var_types simdBaseType, ValueNum valVN)
{
    assert(varTypeIsSIMD(simdType));

#if defined(TARGET_ARM64)
    if (simdType == TYP_SIMD)
    {
        simdscalable_t scalableVector = GetConstantSimdScalable(valVN);

        if (scalableVector.IsZero() || scalableVector.IsAllBitsSet() ||
            (scalableVector.gtSimdScalableKind != SimdScalableRepeated) ||
            (scalableVector.gtSimdScalableBaseType != simdBaseType))
        {
            return false;
        }

        if (simdBaseType == TYP_FLOAT)
        {
            return FloatingPointUtils::isNegativeZero(scalableVector.gtSimdScalableIndexF32[0]);
        }

        assert(simdBaseType == TYP_DOUBLE);
        return FloatingPointUtils::isNegativeZero(scalableVector.gtSimdScalableIndexF64[0]);
    }
#endif // TARGET_ARM64

    simd_t   vector       = GetConstantSimd(valVN);
    uint32_t elementCount = GenTreeVecCon::ElementCount(genTypeSize(simdType), simdBaseType);

    for (uint32_t i = 0; i < elementCount; i++)
    {
        double element = EvaluateGetElementFloating(simdBaseType, vector, i);

        if (!FloatingPointUtils::isNegativeZero(element))
        {
            return false;
        }
    }

    return true;
}
#endif // FEATURE_SIMD

class Object* ValueNumStore::s_specialRefConsts[] = {nullptr, nullptr, nullptr};

//----------------------------------------------------------------------------------------
//  VNForFunc  - Returns the ValueNum associated with 'func'
//               There is a one-to-one relationship between the ValueNum and 'func'
//
// Arguments:
//    typ            - The type of the resulting ValueNum produced by 'func'
//    func           - Any nullary VNFunc
//
// Return Value:     - Returns the ValueNum associated with 'func'
//
// Note: - This method only handles Nullary operators (i.e., symbolic constants).
//
ValueNum ValueNumStore::VNForFunc(var_types typ, VNFunc func)
{
    assert(VNFuncArity(func) == 0);

    // Have we already assigned a ValueNum for 'func' ?
    //
    ValueNum* resultVN = GetVNFunc0Map()->LookupPointerOrAdd(func, NoVN);
    if (*resultVN == NoVN)
    {
        // Allocate a new ValueNum for 'func'
        Chunk* const   c                 = GetAllocChunk(typ, CEA_Func0);
        unsigned const offsetWithinChunk = c->AllocVN();
        VNFunc* const  chunkSlots        = reinterpret_cast<VNFunc*>(c->m_defs);

        chunkSlots[offsetWithinChunk] = func;
        *resultVN                     = c->m_baseVN + offsetWithinChunk;
    }
    return *resultVN;
}

//----------------------------------------------------------------------------------------
//  VNForFunc  - Returns the ValueNum associated with 'func'('arg0VN')
//               There is a one-to-one relationship between the ValueNum
//               and 'func'('arg0VN')
//
// Arguments:
//    typ            - The type of the resulting ValueNum produced by 'func'
//    func           - Any unary VNFunc
//    arg0VN         - The ValueNum of the argument to 'func'
//
// Return Value:     - Returns the ValueNum associated with 'func'('arg0VN')
//
// Note: - This method only handles Unary operators
//
ValueNum ValueNumStore::VNForFunc(var_types typ, VNFunc func, ValueNum arg0VN)
{
    assert(func != VNF_MemOpaque);
    assert(arg0VN == VNNormalValue(arg0VN)); // Arguments don't carry exceptions.

    // Have we already assigned a ValueNum for 'func'('arg0VN') ?
    //
    VNDefFuncApp<1> fstruct(func, arg0VN);
    ValueNum*       resultVN = GetVNFunc1Map()->LookupPointerOrAdd(fstruct, NoVN);
    if (*resultVN == NoVN)
    {
        // Check if we can fold GT_ARR_LENGTH on top of a known array (immutable)
        if (func == VNF_ARR_LENGTH)
        {
            // Case 1: ARR_LENGTH(FROZEN_OBJ)
            ValueNum addressVN = VNNormalValue(arg0VN);
            if (IsVNObjHandle(addressVN))
            {
                size_t handle = CoercedConstantValue<size_t>(addressVN);
                int    len    = m_compiler->info.compCompHnd->getArrayOrStringLength((CORINFO_OBJECT_HANDLE)handle);
                if (len >= 0)
                {
                    *resultVN = VNForIntCon(len);
                }
            }

            // Case 2: ARR_LENGTH(static-readonly-field)
            VNFuncApp funcApp;
            if ((*resultVN == NoVN) && GetVNFunc(addressVN, &funcApp) && (funcApp.FuncIs(VNF_InvariantNonNullLoad)))
            {
                ValueNum fieldSeqVN = VNNormalValue(funcApp.GetArg(0));
                if (IsVNHandle(fieldSeqVN, GTF_ICON_FIELD_SEQ))
                {
                    FieldSeq* fieldSeq = FieldSeqVNToFieldSeq(fieldSeqVN);
                    if (fieldSeq != nullptr)
                    {
                        CORINFO_FIELD_HANDLE field = fieldSeq->GetFieldHandle();
                        if (field != NULL)
                        {
                            uint8_t buffer[TARGET_POINTER_SIZE] = {0};
                            if (m_compiler->info.compCompHnd->getStaticFieldContent(field, buffer, TARGET_POINTER_SIZE,
                                                                                    0, false))
                            {
                                // In case of 64bit jit emitting 32bit codegen this handle will be 64bit
                                // value holding 32bit handle with upper half zeroed (hence, "= NULL").
                                // It's done to match the current crossgen/ILC behavior.
                                CORINFO_OBJECT_HANDLE objHandle = NULL;
                                memcpy(&objHandle, buffer, TARGET_POINTER_SIZE);
                                int len = m_compiler->info.compCompHnd->getArrayOrStringLength(objHandle);
                                if (len >= 0)
                                {
                                    *resultVN = VNForIntCon(len);
                                }
                            }
                        }
                    }
                }
            }

            // Case 3: ARR_LENGTH(new T[cns])
            // TODO: Add support for MD arrays
            int knownSize;
            if ((*resultVN == NoVN) && TryGetNewArrSize(addressVN, &knownSize))
            {
                *resultVN = VNForIntCon(knownSize);
            }

            // Case 4: ARR_LENGTH(new T[(long)size]) -> size
            //         ARR_LENGTH(String.FastAllocateString(pMT, (long)size)) -> size
            VNFuncApp newArrFuncApp;
            if (GetVNFunc(arg0VN, &newArrFuncApp) && (newArrFuncApp.FuncIs(VNF_JitNewArr, VNF_StrFastAllocate)))
            {
                ValueNum actualSizeVN = VNIgnoreIntToLongCast(newArrFuncApp.GetArg(1));
                if (TypeOfVN(actualSizeVN) == TYP_INT)
                {
                    *resultVN = actualSizeVN;
                }
            }
        }
        else if (func == VNF_NOT)
        {
            VNFuncApp funcApp;
            if (GetVNFunc(arg0VN, &funcApp))
            {
                // NOT(NOT(x)) ==> x
                //
                if (funcApp.FuncIs(VNF_NOT))
                {
                    *resultVN = funcApp.GetArg(0);
                }
            }
        }

        // Try to perform constant-folding.
        //
        if ((*resultVN == NoVN) && VNEvalCanFoldUnaryFunc(typ, func, arg0VN))
        {
            *resultVN = EvalFuncForConstantArgs(typ, func, arg0VN);
        }

        // Otherwise, Allocate a new ValueNum for 'func'('arg0VN')
        //
        if (*resultVN == NoVN)
        {
            Chunk* const          c                 = GetAllocChunk(typ, CEA_Func1);
            unsigned const        offsetWithinChunk = c->AllocVN();
            VNDefFuncAppFlexible* fapp              = c->PointerToFuncApp(offsetWithinChunk, 1);
            fapp->m_func                            = func;
            fapp->m_args[0]                         = arg0VN;
            *resultVN                               = c->m_baseVN + offsetWithinChunk;
        }
    }

    return *resultVN;
}

//----------------------------------------------------------------------------------------
// VNForCast: Returns VN associated with castclass/isinst
//
// Arguments:
//    func     - Either VNF_CastClass or VNF_IsInstanceOf
//    castToVN - VN of the "Cast to" argument
//    objVN    - VN of the "Cast object" argument
//
// Return Value:
//    ValueNum associated with castclass/isinst
//
ValueNum ValueNumStore::VNForCast(VNFunc func, ValueNum castToVN, ValueNum objVN)
{
    assert((func == VNF_CastClass) || (func == VNF_IsInstanceOf));

    if (objVN == VNForNull())
    {
        // CastClass(cls, null)    -> null
        // IsInstanceOf(cls, null) -> null
        //
        return VNForNull();
    }

    //
    // Fold "CAST(IsInstanceOf(obj, cls), cls)" to "IsInstanceOf(obj, cls)"
    // where CAST is either ISINST or CASTCLASS.
    //
    ValueNum isInstClsVN;
    if (IsVNBinFunc(objVN, VNF_IsInstanceOf, &isInstClsVN) && (isInstClsVN == castToVN))
    {
        // The outer cast is redundant, remove it and preserve its side effects
        // We do ignoreRoot here because the actual cast node never throws any exceptions.
        return objVN;
    }

    // Check if we can fold the cast based on the runtime types of the arguments.
    //
    if (IsVNTypeHandle(castToVN))
    {
        bool                 isExact;
        bool                 isNonNull;
        CORINFO_CLASS_HANDLE castFrom = GetObjectType(objVN, &isExact, &isNonNull);
        CORINFO_CLASS_HANDLE castTo   = NO_CLASS_HANDLE;
        if ((castFrom != NO_CLASS_HANDLE) &&
            EmbeddedHandleMapLookup(ConstantValue<ssize_t>(castToVN), (ssize_t*)&castTo) && (castTo != NO_CLASS_HANDLE))
        {
            TypeCompareState castResult = m_compiler->info.compCompHnd->compareTypesForCast(castFrom, castTo);
            if (castResult == TypeCompareState::Must)
            {
                // IsInstanceOf/CastClass is guaranteed to succeed (we don't need to check for isExact here)
                return objVN;
            }

            if ((castResult == TypeCompareState::MustNot) && isExact && (func == VNF_IsInstanceOf))
            {
                // IsInstanceOf is guaranteed to fail -> return null (we need to check for isExact here)
                return VNForNull();
            }
        }
    }

    if (func == VNF_CastClass)
    {
        // CastClass(cls, obj) -> obj (may throw InvalidCastException)
        //
        ValueNum vnExcSet = VNExcSetSingleton(VNForFuncNoFolding(TYP_REF, VNF_InvalidCastExc, objVN, castToVN));
        return VNWithExc(objVN, vnExcSet);
    }

    // IsInstanceOf(cls, obj) -> either obj or null - we don't know
    //
    assert(func == VNF_IsInstanceOf);
    Chunk* const          c                 = GetAllocChunk(TYP_REF, CEA_Func2);
    unsigned const        offsetWithinChunk = c->AllocVN();
    VNDefFuncAppFlexible* fapp              = c->PointerToFuncApp(offsetWithinChunk, 2);
    fapp->m_func                            = VNF_IsInstanceOf;
    fapp->m_args[0]                         = castToVN;
    fapp->m_args[1]                         = objVN;
    return c->m_baseVN + offsetWithinChunk;
}

//----------------------------------------------------------------------------------------
//  VNForFunc  - Returns the ValueNum associated with 'func'('arg0VN','arg1VN')
//               There is a one-to-one relationship between the ValueNum
//               and 'func'('arg0VN','arg1VN')
//
// Arguments:
//    typ            - The type of the resulting ValueNum produced by 'func'
//    func           - Any binary VNFunc
//    arg0VN         - The ValueNum of the first argument to 'func'
//    arg1VN         - The ValueNum of the second argument to 'func'
//
// Return Value:     - Returns the ValueNum associated with 'func'('arg0VN','arg1VN')
//
// Note: - This method only handles Binary operators
//
ValueNum ValueNumStore::VNForFunc(var_types typ, VNFunc func, ValueNum arg0VN, ValueNum arg1VN)
{
    assert(arg0VN != NoVN && arg1VN != NoVN);
    assert(arg0VN == VNNormalValue(arg0VN)); // Arguments carry no exceptions.
    assert(arg1VN == VNNormalValue(arg1VN)); // Arguments carry no exceptions.

    // Some SIMD functions with variable number of arguments are defined with zero arity
    assert((VNFuncArity(func) == 0) || (VNFuncArity(func) == 2));
    assert(func != VNF_MapSelect); // Precondition: use the special function VNForMapSelect defined for that.

    // Even if the argVNs differ, if both operands runtime types constructed from handles,
    // we can sometimes also fold.
    //
    // The case where the arg VNs are equal is handled by EvalUsingMathIdentity below.
    // This is the VN analog of gtFoldTypeCompare.
    //
    const genTreeOps oper = genTreeOps(func);
    if ((arg0VN != arg1VN) && GenTree::StaticOperIs(oper, GT_EQ, GT_NE))
    {
        ValueNum resultVN = VNEvalFoldTypeCompare(typ, func, arg0VN, arg1VN);
        if (resultVN != NoVN)
        {
            return resultVN;
        }
    }

    // We canonicalize commutative operations.
    // (Perhaps should eventually handle associative/commutative [AC] ops -- but that gets complicated...)
    if (VNFuncIsCommutative(func))
    {
        // Order arg0 arg1 by numerical VN value.
        if (arg0VN > arg1VN)
        {
            std::swap(arg0VN, arg1VN);
        }

        // ... unless one of them is a constant, in which case we want the constant to be arg1
        // NOTE: we don't want to re-order "cns[H] binop cns"
        if (IsVNConstantNonHandle(arg0VN))
        {
            std::swap(arg0VN, arg1VN);
        }
    }

    // Have we already assigned a ValueNum for 'func'('arg0VN','arg1VN') ?
    //
    VNDefFuncApp<2> fstruct(func, arg0VN, arg1VN);

    ValueNum* resultVN = GetVNFunc2Map()->LookupPointerOrAdd(fstruct, NoVN);
    if (*resultVN == NoVN)
    {
        if ((func == VNF_CastClass) || (func == VNF_IsInstanceOf))
        {
            *resultVN = VNForCast(func, arg0VN, arg1VN);
        }
        else
        {
            // When both operands are constants we can usually perform constant-folding,
            // except if the expression will always throw an exception (constant VN-based
            // propagation depends on that).
            //
            bool folded = false;
            if (VNEvalCanFoldBinaryFunc(typ, func, arg0VN, arg1VN) && VNEvalShouldFold(typ, func, arg0VN, arg1VN))
            {
                *resultVN = EvalFuncForConstantArgs(typ, func, arg0VN, arg1VN);
            }

            if (*resultVN != NoVN)
            {
                folded = true;
            }
            else
            {
                *resultVN = EvalUsingMathIdentity(typ, func, arg0VN, arg1VN);
            }

            // Do we have a valid resultVN?
            if ((*resultVN == NoVN) || (!folded && (genActualType(TypeOfVN(*resultVN)) != genActualType(typ))))
            {
                // Otherwise, Allocate a new ValueNum for 'func'('arg0VN','arg1VN')
                //
                Chunk* const          c                 = GetAllocChunk(typ, CEA_Func2);
                unsigned const        offsetWithinChunk = c->AllocVN();
                VNDefFuncAppFlexible* fapp              = c->PointerToFuncApp(offsetWithinChunk, 2);
                fapp->m_func                            = func;
                fapp->m_args[0]                         = arg0VN;
                fapp->m_args[1]                         = arg1VN;
                *resultVN                               = c->m_baseVN + offsetWithinChunk;
            }
        }
    }
    return *resultVN;
}

//----------------------------------------------------------------------------------------
//  VNForFuncNoFolding  - Returns the ValueNum associated with
//                        'func'('arg0VN','arg1VN') without doing any folding.
//
// Arguments:
//    typ            - The type of the resulting ValueNum produced by 'func'
//    func           - Any binary VNFunc
//    arg0VN         - The ValueNum of the first argument to 'func'
//    arg1VN         - The ValueNum of the second argument to 'func'
//
// Return Value:     - Returns the ValueNum associated with 'func'('arg0VN','arg1VN')
//
ValueNum ValueNumStore::VNForFuncNoFolding(var_types typ, VNFunc func, ValueNum arg0VN, ValueNum arg1VN)
{
    assert(arg0VN != NoVN && arg1VN != NoVN);

    // Function arguments carry no exceptions.
    assert(arg0VN == VNNormalValue(arg0VN));
    assert(arg1VN == VNNormalValue(arg1VN));
    assert(VNFuncArity(func) == 2);

    // Have we already assigned a ValueNum for 'func'('arg0VN','arg1VN') ?
    //
    VNDefFuncApp<2> fstruct(func, arg0VN, arg1VN);
    ValueNum*       resultVN = GetVNFunc2Map()->LookupPointerOrAdd(fstruct, NoVN);
    if (*resultVN == NoVN)
    {
        // Otherwise, Allocate a new ValueNum for 'func'('arg0VN','arg1VN')
        //
        Chunk* const          c                 = GetAllocChunk(typ, CEA_Func2);
        unsigned const        offsetWithinChunk = c->AllocVN();
        VNDefFuncAppFlexible* fapp              = c->PointerToFuncApp(offsetWithinChunk, 2);
        fapp->m_func                            = func;
        fapp->m_args[0]                         = arg0VN;
        fapp->m_args[1]                         = arg1VN;
        *resultVN                               = c->m_baseVN + offsetWithinChunk;
    }

    return *resultVN;
}

//----------------------------------------------------------------------------------------
//  VNForFunc  - Returns the ValueNum associated with 'func'('arg0VN','arg1VN','arg2VN')
//               There is a one-to-one relationship between the ValueNum
//               and 'func'('arg0VN','arg1VN','arg2VN')
//
// Arguments:
//    typ            - The type of the resulting ValueNum produced by 'func'
//    func           - Any binary VNFunc
//    arg0VN         - The ValueNum of the first argument to 'func'
//    arg1VN         - The ValueNum of the second argument to 'func'
//    arg2VN         - The ValueNum of the third argument to 'func'
//
// Return Value:     - Returns the ValueNum associated with 'func'('arg0VN','arg1VN','arg1VN)
//
// Note: - This method only handles ternary operations
//
ValueNum ValueNumStore::VNForFunc(var_types typ, VNFunc func, ValueNum arg0VN, ValueNum arg1VN, ValueNum arg2VN)
{
    assert(arg0VN != NoVN);
    assert(arg1VN != NoVN);
    assert(arg2VN != NoVN);
    // Some SIMD functions with variable number of arguments are defined with zero arity
    assert((VNFuncArity(func) == 0) || (VNFuncArity(func) == 3));

#ifdef DEBUG
    // Function arguments carry no exceptions.
    //
    assert(arg0VN == VNNormalValue(arg0VN));
    assert(arg1VN == VNNormalValue(arg1VN));
    assert(arg2VN == VNNormalValue(arg2VN));
#endif

    // Have we already assigned a ValueNum for 'func'('arg0VN','arg1VN','arg2VN') ?
    //
    VNDefFuncApp<3> fstruct(func, arg0VN, arg1VN, arg2VN);
    ValueNum*       resultVN = GetVNFunc3Map()->LookupPointerOrAdd(fstruct, NoVN);

    if (*resultVN == NoVN)
    {
        // Otherwise, Allocate a new ValueNum for 'func'('arg0VN','arg1VN','arg2VN')
        //
        Chunk* const          c                 = GetAllocChunk(typ, CEA_Func3);
        unsigned const        offsetWithinChunk = c->AllocVN();
        VNDefFuncAppFlexible* fapp              = c->PointerToFuncApp(offsetWithinChunk, 3);
        fapp->m_func                            = func;
        fapp->m_args[0]                         = arg0VN;
        fapp->m_args[1]                         = arg1VN;
        fapp->m_args[2]                         = arg2VN;
        *resultVN                               = c->m_baseVN + offsetWithinChunk;
    }
    return *resultVN;
}

// ----------------------------------------------------------------------------------------
//  VNForFunc  - Returns the ValueNum associated with 'func'('arg0VN','arg1VN','arg2VN','arg3VN')
//               There is a one-to-one relationship between the ValueNum
//               and 'func'('arg0VN','arg1VN','arg2VN','arg3VN')
//
// Arguments:
//    typ            - The type of the resulting ValueNum produced by 'func'
//    func           - Any binary VNFunc
//    arg0VN         - The ValueNum of the first argument to 'func'
//    arg1VN         - The ValueNum of the second argument to 'func'
//    arg2VN         - The ValueNum of the third argument to 'func'
//    arg3VN         - The ValueNum of the fourth argument to 'func'
//
// Return Value:     - Returns the ValueNum associated with 'func'('arg0VN','arg1VN','arg2VN','arg3VN')
//
ValueNum ValueNumStore::VNForFunc(
    var_types typ, VNFunc func, ValueNum arg0VN, ValueNum arg1VN, ValueNum arg2VN, ValueNum arg3VN)
{
    assert(arg0VN != NoVN && arg1VN != NoVN && arg2VN != NoVN && ((arg3VN != NoVN) || func == VNF_MapStore));

    // Function arguments carry no exceptions.
    assert(arg0VN == VNNormalValue(arg0VN));
    assert(arg1VN == VNNormalValue(arg1VN));
    assert(arg2VN == VNNormalValue(arg2VN));
    assert((func == VNF_MapStore) || (arg3VN == VNNormalValue(arg3VN)));
    // Some SIMD functions with variable number of arguments are defined with zero arity
    assert((VNFuncArity(func) == 0) || (VNFuncArity(func) == 4));

    // Have we already assigned a ValueNum for 'func'('arg0VN','arg1VN','arg2VN','arg3VN') ?
    //
    VNDefFuncApp<4> fstruct(func, arg0VN, arg1VN, arg2VN, arg3VN);
    ValueNum*       resultVN = GetVNFunc4Map()->LookupPointerOrAdd(fstruct, NoVN);

    if (*resultVN == NoVN)
    {
        // Otherwise, Allocate a new ValueNum for 'func'('arg0VN','arg1VN','arg2VN','arg3VN')
        //
        Chunk* const          c                 = GetAllocChunk(typ, CEA_Func4);
        unsigned const        offsetWithinChunk = c->AllocVN();
        VNDefFuncAppFlexible* fapp              = c->PointerToFuncApp(offsetWithinChunk, 4);
        fapp->m_func                            = func;
        fapp->m_args[0]                         = arg0VN;
        fapp->m_args[1]                         = arg1VN;
        fapp->m_args[2]                         = arg2VN;
        fapp->m_args[3]                         = arg3VN;
        *resultVN                               = c->m_baseVN + offsetWithinChunk;
    }
    return *resultVN;
}

// ----------------------------------------------------------------------------------------
// VNForPhiDef - Return a new VN number for a phi definition.
//
// Arguments:
//   type    - Type of the local
//   lclNum  - Local corresponding to the phidef
//   ssaDef  - SSA number representing the phi def
//   ssaArgs - SSA numbers from the predecessors
//
// Return Value:
//   New value number
//
ValueNum ValueNumStore::VNForPhiDef(var_types type, unsigned lclNum, unsigned ssaDef, ArrayStack<unsigned>& ssaArgs)
{
    unsigned* newSsaArgs = m_alloc.allocate<unsigned>((unsigned)ssaArgs.Height());
    memcpy(newSsaArgs, ssaArgs.Data(), (unsigned)ssaArgs.Height() * sizeof(ValueNum));

    Chunk* const c        = GetAllocChunk(type, CEA_PhiDef);
    unsigned     index    = c->AllocVN();
    VNPhiDef*    inserted = &static_cast<VNPhiDef*>(c->m_defs)[index];

    inserted->LclNum  = lclNum;
    inserted->SsaDef  = ssaDef;
    inserted->SsaArgs = newSsaArgs;
    inserted->NumArgs = (unsigned)ssaArgs.Height();

    ValueNum newVN = c->m_baseVN + index;
    return newVN;
}

// ----------------------------------------------------------------------------------------
// GetPhiDef - Check if a VN represents a phi definition and if so, look up
// information about it.
//
// Arguments:
//   vn     - Value number
//   phiDef - [out] Information about the phi definition
//
// Return Value:
//   True if the VN is a phi def.
//
bool ValueNumStore::GetPhiDef(ValueNum vn, VNPhiDef* phiDef)
{
    if (vn == NoVN)
    {
        return false;
    }

    Chunk*   c      = m_chunks.GetNoExpand(GetChunkNum(vn));
    unsigned offset = ChunkOffset(vn);
    assert(offset < c->m_numUsed);
    if (c->m_attribs == CEA_PhiDef)
    {
        *phiDef = static_cast<VNPhiDef*>(c->m_defs)[offset];
        return true;
    }

    return false;
}

// ----------------------------------------------------------------------------------------
// IsPhiDef - Check if a VN represents a phi definition.
//
// Arguments:
//   vn - Value number to check
//
// Return Value:
//   True if the VN is a phi def.
//
bool ValueNumStore::IsPhiDef(ValueNum vn) const
{
    if (vn == NoVN)
    {
        return false;
    }
    Chunk* c = m_chunks.GetNoExpand(GetChunkNum(vn));
    assert(ChunkOffset(vn) < c->m_numUsed);
    return c->m_attribs == CEA_PhiDef;
}

// ----------------------------------------------------------------------------------------
// VNForMemoryPhiDef - Return a new VN number for a memory phi definition.
//
// Arguments:
//   block   - Block with the definition
//   ssaArgs - SSA numbers from the predecessors
//
// Return Value:
//   New value number
//
ValueNum ValueNumStore::VNForMemoryPhiDef(BasicBlock* block, ArrayStack<unsigned>& ssaArgs)
{
    unsigned* newSsaArgs = m_alloc.allocate<unsigned>((unsigned)ssaArgs.Height());
    memcpy(newSsaArgs, ssaArgs.Data(), (unsigned)ssaArgs.Height() * sizeof(ValueNum));

    Chunk* const    c        = GetAllocChunk(TYP_HEAP, CEA_MemoryPhiDef);
    unsigned        index    = c->AllocVN();
    VNMemoryPhiDef* inserted = &static_cast<VNMemoryPhiDef*>(c->m_defs)[index];

    inserted->Block   = block;
    inserted->SsaArgs = newSsaArgs;
    inserted->NumArgs = (unsigned)ssaArgs.Height();

    ValueNum newVN = c->m_baseVN + index;
    return newVN;
}

// ----------------------------------------------------------------------------------------
// GetMemoryPhiDef - Check if a VN represents a memory phi definition and if
// so, look up information about it.
//
// Arguments:
//   vn     - Value number
//   phiDef - [out] Information about the memory phi definition
//
// Return Value:
//   True if the VN is a memory phi def.
//
bool ValueNumStore::GetMemoryPhiDef(ValueNum vn, VNMemoryPhiDef* memoryPhiDef)
{
    if (vn == NoVN)
    {
        return false;
    }

    Chunk*   c      = m_chunks.GetNoExpand(GetChunkNum(vn));
    unsigned offset = ChunkOffset(vn);
    assert(offset < c->m_numUsed);
    if (c->m_attribs == CEA_MemoryPhiDef)
    {
        *memoryPhiDef = static_cast<VNMemoryPhiDef*>(c->m_defs)[offset];
        return true;
    }

    return false;
}

//------------------------------------------------------------------------------
// VNForMapStore: Create the VN for a precise store (to a precise map).
//
// Arguments:
//    map   - (VN of) the precise map
//    index - Index value number
//    value - New value for map[index]
//
// Return Value:
//    Value number for "map" with "map[index]" set to "value".
//
ValueNum ValueNumStore::VNForMapStore(ValueNum map, ValueNum index, ValueNum value)
{
    assert(MapIsPrecise(map));

    BasicBlock* const     bb        = m_compiler->compCurBB;
    FlowGraphNaturalLoop* bbLoop    = m_compiler->m_blockToLoop->GetLoop(bb);
    unsigned              loopIndex = bbLoop == nullptr ? UINT_MAX : bbLoop->GetIndex();

    ValueNum const result = VNForFunc(TypeOfVN(map), VNF_MapStore, map, index, value, loopIndex);

#ifdef DEBUG
    if (m_compiler->verbose)
    {
        printf("    VNForMapStore(" FMT_VN ", " FMT_VN ", " FMT_VN "):%s in " FMT_BB " returns ", map, index, value,
               VNMapTypeName(TypeOfVN(result)), bb->bbNum);
        m_compiler->vnPrint(result, 1);
        printf("\n");
    }
#endif
    return result;
}

//------------------------------------------------------------------------------
// VNForMapPhysicalStore: Create the VN for a physical store (to a physical map).
//
// Arguments:
//    map    - (VN of) the physical map
//    offset - The store offset
//    size   - Size of "value" (in bytes)
//    value  - The value being stored
//
// Return Value:
//    Value number for "map" with "map[offset:offset + size - 1]" set to "value".
//
ValueNum ValueNumStore::VNForMapPhysicalStore(ValueNum map, unsigned offset, unsigned size, ValueNum value)
{
    assert(MapIsPhysical(map));

    ValueNum selector = EncodePhysicalSelector(offset, size);
    ValueNum result   = VNForFunc(TypeOfVN(map), VNF_MapPhysicalStore, map, selector, value);

    JITDUMP("    VNForMapPhysicalStore:%s returns ", VNMapTypeName(TypeOfVN(result)));
    JITDUMPEXEC(m_compiler->vnPrint(result, 1));
    JITDUMP("\n");

    return result;
}

//------------------------------------------------------------------------------
// VNForMapSelect: Select value from a precise map.
//
// Arguments:
//    vnk   - Value number kind (see "VNForMapSelectWork" notes)
//    type  - The type to select
//    map   - Map value number
//    index - Index value number
//
// Return Value:
//    Value number corresponding to "map[index]".
//
ValueNum ValueNumStore::VNForMapSelect(ValueNumKind vnk, var_types type, ValueNum map, ValueNum index)
{
    assert(MapIsPrecise(map));

    ValueNum result = VNForMapSelectInner(vnk, type, map, index);

    JITDUMP("    VNForMapSelect(" FMT_VN ", " FMT_VN "):%s returns ", map, index, VNMapTypeName(type));
    JITDUMPEXEC(m_compiler->vnPrint(result, 1));
    JITDUMP("\n");

    return result;
}

//------------------------------------------------------------------------------
// VNForMapPhysicalSelect: Select value from a physical map.
//
// Arguments:
//    vnk    - Value number kind (see the notes for "VNForMapSelect")
//    type   - The type to select
//    map    - (VN of) the physical map
//    offset - Offset to select from
//    size   - Size to select
//
// Return Value:
//    Value number corresponding to "map[offset:offset + size - 1]". The value
//    number returned can be of a type different from "type", as physical maps
//    do not have canonical types, only sizes.
//
ValueNum ValueNumStore::VNForMapPhysicalSelect(
    ValueNumKind vnk, var_types type, ValueNum map, unsigned offset, unsigned size)
{
    assert(MapIsPhysical(map));

    ValueNum selector = EncodePhysicalSelector(offset, size);
    ValueNum result   = VNForMapSelectInner(vnk, type, map, selector);

    JITDUMP("    VNForMapPhysicalSelect(" FMT_VN ", ", map);
    JITDUMPEXEC(vnDumpPhysicalSelector(selector));
    JITDUMP("):%s returns ", VNMapTypeName(type));
    JITDUMPEXEC(m_compiler->vnPrint(result, 1));
    JITDUMP("\n");

    return result;
}

bool ValueNumStore::SmallValueNumSet::Lookup(ValueNum vn)
{
    // O(N) lookup for inline elements
    if (m_numElements <= ArrLen(m_inlineElements))
    {
        for (unsigned i = 0; i < m_numElements; i++)
        {
            if (m_inlineElements[i] == vn)
            {
                return true;
            }
        }

        // Not found
        return false;
    }

    return m_set->Lookup(vn);
}

// Returns false if the value already exists
bool ValueNumStore::SmallValueNumSet::Add(Compiler* comp, ValueNum vn)
{
    if (m_numElements <= ArrLen(m_inlineElements))
    {
        for (unsigned i = 0; i < m_numElements; i++)
        {
            if (m_inlineElements[i] == vn)
            {
                // Already exists
                return false;
            }
        }

        if (m_numElements < ArrLen(m_inlineElements))
        {
            m_inlineElements[m_numElements] = vn;
            m_numElements++;
        }
        else
        {
            ValueNumSet* set = new (comp, CMK_ValueNumber) ValueNumSet(comp->getAllocator(CMK_ValueNumber));
            for (ValueNum oldVn : m_inlineElements)
            {
                set->Set(oldVn, true);
            }

            set->Set(vn, true);

            m_set = set;
            m_numElements++;
            assert(m_numElements == set->GetCount());
        }
        return true;
    }

    bool exists   = m_set->Set(vn, true, ValueNumSet::SetKind::Overwrite);
    m_numElements = m_set->GetCount();
    return !exists;
}

//------------------------------------------------------------------------------
// VNPhiDefToVN: Extracts the VN for a specific argument of a phi definition.
//
// Arguments:
//    phiDef    - The phi definition
//    ssaArgNum - The argument number to extract
//
// Return Value:
//    The VN for the specified argument of the phi definition.
//
ValueNum ValueNumStore::VNPhiDefToVN(const VNPhiDef& phiDef, unsigned ssaArgNum)
{
    return m_compiler->lvaGetDesc(phiDef.LclNum)
        ->GetPerSsaData(phiDef.SsaArgs[ssaArgNum])
        ->m_vnPair.Get(VNK_Conservative);
}

//------------------------------------------------------------------------------
// VNForMapSelectInner: Select value from a map and record loop memory dependencies.
//
// Arguments:
//    vnk   - Value number kind (see the notes for "VNForMapSelect")
//    type  - The type to select
//    map   - (VN of) the physical map
//    index - The selector
//
// Return Value:
//    Value number for the result of the evaluation.
//
ValueNum ValueNumStore::VNForMapSelectInner(ValueNumKind vnk, var_types type, ValueNum map, ValueNum index)
{
    int              budget          = m_mapSelectBudget;
    bool             usedRecursiveVN = false;
    SmallValueNumSet memoryDependencies;
    ValueNum         result = VNForMapSelectWork(vnk, type, map, index, &budget, &usedRecursiveVN, memoryDependencies);

    // The remaining budget should always be between [0..m_mapSelectBudget]
    assert((budget >= 0) && (budget <= m_mapSelectBudget));

    // If the current tree is in a loop then record memory dependencies for
    // hoisting. Note that this function may be called by other phases than VN
    // (such as VN-based dead store removal).
    if ((m_compiler->compCurBB != nullptr) && (m_compiler->compCurTree != nullptr))
    {
        FlowGraphNaturalLoop* loop = m_compiler->m_blockToLoop->GetLoop(m_compiler->compCurBB);
        if (loop != nullptr)
        {
            memoryDependencies.ForEach([this](ValueNum vn) {
                m_compiler->optRecordLoopMemoryDependence(m_compiler->compCurTree, m_compiler->compCurBB, vn);
            });
        }
    }

    return result;
}

//------------------------------------------------------------------------------
// SetMemoryDependencies: Set the cached memory dependencies for a map-select
// cache entry.
//
// Arguments:
//    comp - Compiler instance
//    set  - Set of memory dependencies to store in the entry.
//
void ValueNumStore::MapSelectWorkCacheEntry::SetMemoryDependencies(Compiler* comp, SmallValueNumSet& set)
{
    m_numMemoryDependencies = set.Count();
    ValueNum* arr;
    if (m_numMemoryDependencies > ArrLen(m_inlineMemoryDependencies))
    {
        m_memoryDependencies = new (comp, CMK_ValueNumber) ValueNum[m_numMemoryDependencies];

        arr = m_memoryDependencies;
    }
    else
    {
        arr = m_inlineMemoryDependencies;
    }

    size_t i = 0;
    set.ForEach([&i, arr](ValueNum vn) {
        arr[i] = vn;
        i++;
    });
}

//------------------------------------------------------------------------------
// GetMemoryDependencies: Push all of the memory dependencies cached in this
// entry into the specified set.
//
// Arguments:
//    comp   - Compiler instance
//    result - Set to add memory dependencies to.
//
void ValueNumStore::MapSelectWorkCacheEntry::GetMemoryDependencies(Compiler* comp, SmallValueNumSet& result)
{
    ValueNum* arr = m_numMemoryDependencies <= ArrLen(m_inlineMemoryDependencies) ? m_inlineMemoryDependencies
                                                                                  : m_memoryDependencies;

    for (unsigned i = 0; i < m_numMemoryDependencies; i++)
    {
        result.Add(comp, arr[i]);
    }
}

//------------------------------------------------------------------------------
// VNForMapSelectWork : A method that does the work for VNForMapSelect and may call itself recursively.
//
// Arguments:
//    vnk                - Value number kind
//    type               - Value type
//    map                - The map to select from
//    index              - The selector
//    pBudget            - Remaining budget for the outer evaluation
//    pUsedRecursiveVN   - Out-parameter that is set to true iff RecursiveVN was returned from this method
//                         or from a method called during one of recursive invocations.
//    memoryDependencies - Set that records VNs of memories that the result is dependent upon.
//
// Return Value:
//    Value number for the result of the evaluation.
//
// Notes:
//    This requires a "ValueNumKind" because it will attempt, given "select(phi(m1, ..., mk), ind)", to evaluate
//    "select(m1, ind)", ..., "select(mk, ind)" to see if they agree.  It needs to know which kind of value number
//    (liberal/conservative) to read from the SSA def referenced in the phi argument.
//
ValueNum ValueNumStore::VNForMapSelectWork(ValueNumKind      vnk,
                                           var_types         type,
                                           ValueNum          map,
                                           ValueNum          index,
                                           int*              pBudget,
                                           bool*             pUsedRecursiveVN,
                                           SmallValueNumSet& memoryDependencies)
{
TailCall:
    // This label allows us to directly implement a tail call by setting up the arguments, and doing a goto to here.

    assert(map != NoVN && index != NoVN);
    assert(map == VNNormalValue(map));     // Arguments carry no exceptions.
    assert(index == VNNormalValue(index)); // Arguments carry no exceptions.

    *pUsedRecursiveVN = false;

#ifdef DEBUG
    // Provide a mechanism for writing tests that ensure we don't call this ridiculously often.
    m_numMapSels++;
#if 1
// This printing is sometimes useful in debugging.
// if ((m_numMapSels % 1000) == 0) printf("%d VNF_MapSelect applications.\n", m_numMapSels);
#endif
    unsigned selLim = JitConfig.JitVNMapSelLimit();
    assert(selLim == 0 || m_numMapSels < selLim);
#endif

    MapSelectWorkCacheEntry entry;

    VNDefFuncApp<2> fstruct(VNF_MapSelect, map, index);
    if (GetMapSelectWorkCache(vnk)->Lookup(fstruct, &entry))
    {
        entry.GetMemoryDependencies(m_compiler, memoryDependencies);
        return entry.Result;
    }

    // If it's recursive, stop the recursion. This must be checked before the
    // budget check below: an outer invocation is in the process of computing a
    // value for this same selection, so we cannot assign (and cache) an
    // independent value number for it here.
    if (SelectIsBeingEvaluatedRecursively(map, index))
    {
        *pUsedRecursiveVN = true;
        return RecursiveVN;
    }

    // Give up if we've run out of budget.
    if (*pBudget == 0)
    {
        // We have to use 'nullptr' for the basic block here, because subsequent expressions
        // in different blocks may find this result in the VNFunc2Map -- other expressions in
        // the IR may "evaluate" to this same VNForExpr, so it is not "unique" in the sense
        // that permits the BasicBlock attribution.
        entry.Result = VNForExpr(nullptr, type);
        GetMapSelectWorkCache(vnk)->Set(fstruct, entry);
        return entry.Result;
    }

    // Reduce our budget by one
    (*pBudget)--;

    SmallValueNumSet recMemoryDependencies;

    VNFuncApp funcApp;
    if (GetVNFunc(map, &funcApp))
    {
        switch (funcApp.GetFunc())
        {
            case VNF_MapStore:
            {
                assert(MapIsPrecise(map));

                // select(store(m, i, v), i) == v
                if (funcApp.GetArg(1) == index)
                {
#if FEATURE_VN_TRACE_APPLY_SELECTORS
                    JITDUMP("      AX1: select([" FMT_VN "]store(" FMT_VN ", " FMT_VN ", " FMT_VN "), " FMT_VN
                            ") ==> " FMT_VN ".\n",
                            funcApp.GetArg(0), map, funcApp.GetArg(1), funcApp.GetArg(2), index, funcApp.GetArg(2));
#endif

                    memoryDependencies.Add(m_compiler, funcApp.GetArg(0));

                    return funcApp.GetArg(2);
                }
                // i # j ==> select(store(m, i, v), j) == select(m, j)
                // Currently the only source of distinctions is when both indices are constants.
                else if (IsVNConstant(index) && IsVNConstant(funcApp.GetArg(1)))
                {
                    assert(funcApp.GetArg(1) != index); // we already checked this above.
#if FEATURE_VN_TRACE_APPLY_SELECTORS
                    JITDUMP("      AX2: " FMT_VN " != " FMT_VN " ==> select([" FMT_VN "]store(" FMT_VN ", " FMT_VN
                            ", " FMT_VN "), " FMT_VN ") ==> select(" FMT_VN ", " FMT_VN ") remaining budget is %d.\n",
                            index, funcApp.GetArg(1), map, funcApp.GetArg(0), funcApp.GetArg(1), funcApp.GetArg(2),
                            index, funcApp.GetArg(0), index, *pBudget);
#endif
                    // This is the equivalent of the recursive tail call:
                    // return VNForMapSelect(vnk, typ, funcApp.GetArg(0), index);
                    // Make sure we capture any exceptions from the "i" and "v" of the store...
                    map = funcApp.GetArg(0);
                    goto TailCall;
                }
            }
            break;

            case VNF_MapPhysicalStore:
            {
                assert(MapIsPhysical(map));

#if FEATURE_VN_TRACE_APPLY_SELECTORS
                JITDUMP("      select(");
                JITDUMPEXEC(m_compiler->vnPrint(map, 1));
                JITDUMP(", ");
                JITDUMPEXEC(vnDumpPhysicalSelector(index));
                JITDUMP(")");
#endif
                ValueNum storeSelector = funcApp.GetArg(1);

                if (index == storeSelector)
                {
#if FEATURE_VN_TRACE_APPLY_SELECTORS
                    JITDUMP(" ==> " FMT_VN "\n", funcApp.GetArg(2));
#endif
                    return funcApp.GetArg(2);
                }

                unsigned selectSize;
                unsigned selectOffset = DecodePhysicalSelector(index, &selectSize);

                unsigned storeSize;
                unsigned storeOffset = DecodePhysicalSelector(storeSelector, &storeSize);

                unsigned selectEndOffset = selectOffset + selectSize; // Exclusive.
                unsigned storeEndOffset  = storeOffset + storeSize;   // Exclusive.

                if ((storeOffset <= selectOffset) && (selectEndOffset <= storeEndOffset))
                {
#if FEATURE_VN_TRACE_APPLY_SELECTORS
                    JITDUMP(" ==> enclosing, selecting inner, remaining budget is %d\n", *pBudget);
#endif
                    map   = funcApp.GetArg(2);
                    index = EncodePhysicalSelector(selectOffset - storeOffset, selectSize);
                    goto TailCall;
                }

                // If it was disjoint with the location being selected, continue the linear search.
                if ((storeEndOffset <= selectOffset) || (selectEndOffset <= storeOffset))
                {
#if FEATURE_VN_TRACE_APPLY_SELECTORS
                    JITDUMP(" ==> disjoint, remaining budget is %d\n", *pBudget);
#endif
                    map = funcApp.GetArg(0);
                    goto TailCall;
                }
                else
                {
#if FEATURE_VN_TRACE_APPLY_SELECTORS
                    JITDUMP(" ==> aliasing!\n");
#endif
                }
            }
            break;

            case VNF_BitCast:
                assert(MapIsPhysical(map));
#if FEATURE_VN_TRACE_APPLY_SELECTORS
                JITDUMP("      select(bitcast<%s>(" FMT_VN ")) ==> select(" FMT_VN ")\n",
                        varTypeName(TypeOfVN(funcApp.GetArg(0))), funcApp.GetArg(0), funcApp.GetArg(0));
#endif // FEATURE_VN_TRACE_APPLY_SELECTORS

                map = funcApp.GetArg(0);
                goto TailCall;

            case VNF_ZeroObj:
                assert(MapIsPhysical(map));

                // TODO-CQ: support selection of TYP_STRUCT here.
                if (type != TYP_STRUCT)
                {
                    return VNZeroForType(type);
                }
                break;

            default:
                break;
        }
    }
    else
    {
        unsigned* ssaArgs    = nullptr;
        unsigned  numSsaArgs = 0;
        unsigned  lclNum     = BAD_VAR_NUM;

        VNPhiDef       phiDef;
        VNMemoryPhiDef memoryPhiDef;
        if (GetPhiDef(map, &phiDef))
        {
            lclNum     = phiDef.LclNum;
            ssaArgs    = phiDef.SsaArgs;
            numSsaArgs = phiDef.NumArgs;
        }
        else if (GetMemoryPhiDef(map, &memoryPhiDef))
        {
            ssaArgs    = memoryPhiDef.SsaArgs;
            numSsaArgs = memoryPhiDef.NumArgs;
        }

        if (ssaArgs != nullptr)
        {
            // select(phi(m1, m2), x): if select(m1, x) == select(m2, x), return that, else new fresh.
            // Get the first argument of the phi.

            // We need to be careful about breaking infinite recursion.  Record the outer select.
            m_fixedPointMapSels.Push(VNDefFuncApp<2>(VNF_MapSelect, map, index));

            ValueNum sameSelResult = ValueNumStore::RecursiveVN;
            bool     allSame       = true;

            for (unsigned i = 0; i < numSsaArgs; i++)
            {
                if (*pBudget <= 0)
                {
                    allSame = false;
                    break;
                }

                ValueNum phiArgVN;
                if (lclNum != BAD_VAR_NUM)
                {
                    phiArgVN = m_compiler->lvaGetDesc(lclNum)->GetPerSsaData(ssaArgs[i])->m_vnPair.Get(vnk);
                }
                else
                {
                    phiArgVN = m_compiler->GetMemoryPerSsaData(ssaArgs[i])->m_vnPair.Get(vnk);
                }

                if (phiArgVN == ValueNumStore::NoVN)
                {
                    allSame = false;
                    break;
                }

                bool     usedRecursiveVN = false;
                ValueNum curResult =
                    VNForMapSelectWork(vnk, type, phiArgVN, index, pBudget, &usedRecursiveVN, recMemoryDependencies);

                *pUsedRecursiveVN |= usedRecursiveVN;
                if (sameSelResult == ValueNumStore::RecursiveVN)
                {
                    sameSelResult = curResult;
                }
                if ((curResult != ValueNumStore::RecursiveVN) && (curResult != sameSelResult))
                {
                    allSame = false;
                    break;
                }
            }

            // Make sure we're popping what we pushed.
            assert(FixedPointMapSelsTopHasValue(map, index));
            m_fixedPointMapSels.Pop();

            if (allSame && (sameSelResult != ValueNumStore::RecursiveVN))
            {
                // To avoid exponential searches, we make sure that this result is memo-ized.
                // The result is always valid for memoization if we didn't rely on RecursiveVN to get
                // it.
                // If RecursiveVN was used, we are processing a loop and we can't memo-ize this
                // intermediate
                // result if, e.g., this block is in a multi-entry loop.
                if (!*pUsedRecursiveVN)
                {
                    entry.Result = sameSelResult;
                    entry.SetMemoryDependencies(m_compiler, recMemoryDependencies);

                    // If we ran out of budget we could have already cached the
                    // result in the leaf. In that case it is ok to overwrite
                    // it here.
                    MapSelectWorkCache* cache = GetMapSelectWorkCache(vnk);
                    assert(!cache->Lookup(fstruct) || ((*cache)[fstruct].Result == sameSelResult));
                    cache->Set(fstruct, entry, MapSelectWorkCache::Overwrite);
                }

                recMemoryDependencies.ForEach([this, &memoryDependencies](ValueNum vn) {
                    memoryDependencies.Add(m_compiler, vn);
                });

                return sameSelResult;
            }
        }

        // Otherwise, fall through to creating the select(phi(m1, m2), x) function application.
    }

    // We may have run out of budget and already assigned a result
    if (!GetMapSelectWorkCache(vnk)->Lookup(fstruct, &entry))
    {
        // Otherwise, assign a new VN for the function application.
        Chunk* const          c                 = GetAllocChunk(type, CEA_Func2);
        unsigned const        offsetWithinChunk = c->AllocVN();
        VNDefFuncAppFlexible* fapp              = c->PointerToFuncApp(offsetWithinChunk, 2);
        fapp->m_func                            = fstruct.m_func;
        fapp->m_args[0]                         = fstruct.m_args[0];
        fapp->m_args[1]                         = fstruct.m_args[1];

        entry.Result = c->m_baseVN + offsetWithinChunk;
        entry.SetMemoryDependencies(m_compiler, recMemoryDependencies);

        GetMapSelectWorkCache(vnk)->Set(fstruct, entry);
    }

    recMemoryDependencies.ForEach([this, &memoryDependencies](ValueNum vn) {
        memoryDependencies.Add(m_compiler, vn);
    });

    return entry.Result;
}

//------------------------------------------------------------------------
// EncodePhysicalSelector: Get the VN representing a physical selector.
//
// Arguments:
//    offset - The offset to encode
//    size   - The size to encode
//
// Return Value:
//    VN encoding the "{ offset, size }" tuple.
//
ValueNum ValueNumStore::EncodePhysicalSelector(unsigned offset, unsigned size)
{
    assert(size != 0);

    return VNForLongCon(static_cast<uint64_t>(offset) | (static_cast<uint64_t>(size) << 32));
}

//------------------------------------------------------------------------
// DecodePhysicalSelector: Get the components of a physical selector from the
//                         VN representing one.
//
// Arguments:
//    selector - The VN of the selector obtained via "EncodePhysicalSelector"
//    pSize    - [out] parameter for the size
//
// Return Value:
//    The offset.
//
unsigned ValueNumStore::DecodePhysicalSelector(ValueNum selector, unsigned* pSize)
{
    uint64_t value  = ConstantValue<uint64_t>(selector);
    unsigned offset = static_cast<unsigned>(value);
    unsigned size   = static_cast<unsigned>(value >> 32);

    *pSize = size;
    return offset;
}

//------------------------------------------------------------------------
// VNForFieldSelector: A specialized version (with logging) of VNForHandle
//                     that is used for field handle selectors.
//
// Arguments:
//    fieldHnd   - handle of the field in question
//    pFieldType - [out] parameter for the field's type
//    pSize      - optional [out] parameter for the size of the field
//
// Return Value:
//    Value number corresponding to the given field handle.
//
ValueNum ValueNumStore::VNForFieldSelector(CORINFO_FIELD_HANDLE fieldHnd, var_types* pFieldType, ValueSize* pSize)
{
    CORINFO_CLASS_HANDLE structHnd  = NO_CLASS_HANDLE;
    ValueNum             fldHndVN   = VNForHandle(ssize_t(fieldHnd), GTF_ICON_FIELD_HDL);
    var_types            fieldType  = m_compiler->eeGetFieldType(fieldHnd, &structHnd);
    unsigned             structSize = 0;

    if (fieldType == TYP_STRUCT)
    {
        structSize = m_compiler->info.compCompHnd->getClassSize(structHnd);
        fieldType  = m_compiler->impNormStructType(structHnd);
    }

    *pFieldType = fieldType;
    *pSize      = (fieldType == TYP_STRUCT) ? ValueSize(structSize) : ValueSize::FromJitType(fieldType);
    assert(!pSize->IsNull());

#ifdef DEBUG
    if (m_compiler->verbose)
    {
        char        buffer[128];
        const char* fldName = m_compiler->eeGetFieldName(fieldHnd, false, buffer, sizeof(buffer));

        printf("    VNForHandle(%s) is " FMT_VN ", fieldType is %s", fldName, fldHndVN, varTypeName(fieldType));

        if (pSize->IsExact())
        {
            printf(", size = %u", pSize->GetExact());
        }
        printf("\n");
    }
#endif

    return fldHndVN;
}

ValueNum ValueNumStore::EvalFuncForConstantArgs(var_types typ, VNFunc func, ValueNum arg0VN)
{
    assert(VNEvalCanFoldUnaryFunc(typ, func, arg0VN));

    switch (TypeOfVN(arg0VN))
    {
        case TYP_INT:
        {
            int resVal = EvalOp<int>(func, ConstantValue<int>(arg0VN));
            return VNForIntCon(resVal);
        }
        case TYP_LONG:
        {
            INT64 resVal = EvalOp<INT64>(func, ConstantValue<INT64>(arg0VN));
            return VNForLongCon(resVal);
        }
        case TYP_FLOAT:
        {
            float resVal = EvalOp<float>(func, ConstantValue<float>(arg0VN));
            return VNForFloatCon(resVal);
        }
        case TYP_DOUBLE:
        {
            double resVal = EvalOp<double>(func, ConstantValue<double>(arg0VN));
            return VNForDoubleCon(resVal);
        }
        case TYP_REF:
        {
            // If arg0 has a possible exception, it wouldn't have been constant.
            assert(!VNHasExc(arg0VN));
            // Otherwise...
            assert(arg0VN == VNForNull()); // Only other REF constant.

            // Only functions we can apply to a REF constant!
            assert((func == VNF_ARR_LENGTH) || (func == VNF_MDArrLength) || (func == VNF_MDARR_LOWER_BOUND));
            return VNWithExc(VNForVoid(), VNExcSetSingleton(VNForFunc(TYP_REF, VNF_NullPtrExc, VNForNull())));
        }
        default:
            // We will assert below
            break;
    }
    noway_assert(!"Unhandled operation in EvalFuncForConstantArgs");
    return NoVN;
}

bool ValueNumStore::SelectIsBeingEvaluatedRecursively(ValueNum map, ValueNum ind)
{
    for (unsigned i = 0; i < m_fixedPointMapSels.Size(); i++)
    {
        VNDefFuncApp<2>& elem = m_fixedPointMapSels.GetRef(i);
        assert(elem.m_func == VNF_MapSelect);
        if (elem.m_args[0] == map && elem.m_args[1] == ind)
        {
            return true;
        }
    }
    return false;
}

#ifdef DEBUG
bool ValueNumStore::FixedPointMapSelsTopHasValue(ValueNum map, ValueNum index)
{
    if (m_fixedPointMapSels.Size() == 0)
    {
        return false;
    }
    VNDefFuncApp<2>& top = m_fixedPointMapSels.TopRef();
    return top.m_func == VNF_MapSelect && top.m_args[0] == map && top.m_args[1] == index;
}
#endif

// Given an integer constant value number return its value as an int.
//
int ValueNumStore::GetConstantInt32(ValueNum argVN)
{
    assert(IsVNConstant(argVN));
    var_types argVNtyp = TypeOfVN(argVN);

    int result = 0;

    switch (argVNtyp)
    {
        case TYP_INT:
            result = ConstantValue<int>(argVN);
            break;
#ifndef TARGET_64BIT
        case TYP_REF:
        case TYP_BYREF:
            result = (int)ConstantValue<size_t>(argVN);
            break;
#endif
        default:
            unreached();
    }
    return result;
}

// Given an integer constant value number return its value as an INT64.
//
INT64 ValueNumStore::GetConstantInt64(ValueNum argVN)
{
    assert(IsVNConstant(argVN));
    var_types argVNtyp = TypeOfVN(argVN);

    INT64 result = 0;

    switch (argVNtyp)
    {
        case TYP_INT:
            result = (INT64)ConstantValue<int>(argVN);
            break;
        case TYP_LONG:
            result = ConstantValue<INT64>(argVN);
            break;
        case TYP_REF:
        case TYP_BYREF:
            result = (INT64)ConstantValue<size_t>(argVN);
            break;
        default:
            unreached();
    }
    return result;
}

// Given a double constant value number return its value as a double.
//
double ValueNumStore::GetConstantDouble(ValueNum argVN)
{
    assert(IsVNConstant(argVN));
    assert(TypeOfVN(argVN) == TYP_DOUBLE);

    return ConstantValue<double>(argVN);
}

// Given a float constant value number return its value as a float.
//
float ValueNumStore::GetConstantSingle(ValueNum argVN)
{
    assert(IsVNConstant(argVN));
    assert(TypeOfVN(argVN) == TYP_FLOAT);

    return ConstantValue<float>(argVN);
}

#if defined(FEATURE_SIMD)
// Given a simd constant value number return its value.
//
simd_t ValueNumStore::GetConstantSimd(ValueNum argVN)
{
    assert(IsVNConstant(argVN));

    simd_t    vector   = {};
    var_types simdType = TypeOfVN(argVN);

    switch (simdType)
    {
        case TYP_SIMD8:
        {
            simd8_t tmp = ConstantValue<simd8_t>(argVN);
            memcpy(&vector, &tmp, genTypeSize(simdType));
            break;
        }

        case TYP_SIMD12:
        {
            simd12_t tmp = ConstantValue<simd12_t>(argVN);
            memcpy(&vector, &tmp, genTypeSize(simdType));
            break;
        }

        case TYP_SIMD16:
        {
            simd16_t tmp = ConstantValue<simd16_t>(argVN);
            memcpy(&vector, &tmp, genTypeSize(simdType));
            break;
        }

#if defined(TARGET_XARCH)
        case TYP_SIMD32:
        {
            simd32_t tmp = ConstantValue<simd32_t>(argVN);
            memcpy(&vector, &tmp, genTypeSize(simdType));
            break;
        }

        case TYP_SIMD64:
        {
            simd64_t tmp = ConstantValue<simd64_t>(argVN);
            memcpy(&vector, &tmp, genTypeSize(simdType));
            break;
        }
#endif // TARGET_XARCH

        default:
        {
            unreached();
        }
    }

    return vector;
}

// Given a simd8 constant value number return its value as a simd8.
//
simd8_t ValueNumStore::GetConstantSimd8(ValueNum argVN)
{
    assert(IsVNConstant(argVN));
    assert(TypeOfVN(argVN) == TYP_SIMD8);

    return ConstantValue<simd8_t>(argVN);
}

// Given a simd12 constant value number return its value as a simd12.
//
simd12_t ValueNumStore::GetConstantSimd12(ValueNum argVN)
{
    assert(IsVNConstant(argVN));
    assert(TypeOfVN(argVN) == TYP_SIMD12);

    return ConstantValue<simd12_t>(argVN);
}

// Given a simd16 constant value number return its value as a simd16.
//
simd16_t ValueNumStore::GetConstantSimd16(ValueNum argVN)
{
    assert(IsVNConstant(argVN));
    assert(TypeOfVN(argVN) == TYP_SIMD16);

    return ConstantValue<simd16_t>(argVN);
}

#if defined(TARGET_XARCH)
// Given a simd32 constant value number return its value as a simd32.
//
simd32_t ValueNumStore::GetConstantSimd32(ValueNum argVN)
{
    assert(IsVNConstant(argVN));
    assert(TypeOfVN(argVN) == TYP_SIMD32);

    return ConstantValue<simd32_t>(argVN);
}

// Given a simd64 constant value number return its value as a simd64.
//
simd64_t ValueNumStore::GetConstantSimd64(ValueNum argVN)
{
    assert(IsVNConstant(argVN));
    assert(TypeOfVN(argVN) == TYP_SIMD64);

    return ConstantValue<simd64_t>(argVN);
}

#elif defined(TARGET_ARM64)
// Given a simdscalable constant value number return its value as a simdscalable.
//
simdscalable_t ValueNumStore::GetConstantSimdScalable(ValueNum argVN)
{
    assert(IsVNConstant(argVN));
    assert(TypeOfVN(argVN) == TYP_SIMD);

    return ConstantValue<simdscalable_t>(argVN);
}

#endif // TARGET_XARCH

#if defined(FEATURE_MASKED_HW_INTRINSICS)
// Given a simdmask constant value number return its value as a simdmask.
//
simdmaskvalue_t ValueNumStore::GetConstantSimdMaskValue(ValueNum argVN)
{
    assert(IsVNConstant(argVN));
    assert(TypeOfVN(argVN) == TYP_MASK);

    return ConstantValue<simdmaskvalue_t>(argVN);
}

simdmask_t ValueNumStore::GetConstantSimdMask(ValueNum argVN)
{
    simdmaskvalue_t storage = GetConstantSimdMaskValue(argVN);
#if defined(TARGET_ARM64)
    noway_assert(!storage.IsScalable());
#endif // TARGET_ARM64

    return storage.fixed;
}

#if defined(TARGET_ARM64)
simdmaskscalable_t ValueNumStore::GetConstantSimdMaskScalable(ValueNum argVN)
{
    simdmaskvalue_t storage = GetConstantSimdMaskValue(argVN);
    noway_assert(storage.IsScalable());

    return storage.scalable;
}
#endif // TARGET_ARM64
#endif // FEATURE_MASKED_HW_INTRINSICS
#endif // FEATURE_SIMD

// Compute the proper value number when the VNFunc has all constant arguments
// This essentially performs constant folding at value numbering time
//
ValueNum ValueNumStore::EvalFuncForConstantArgs(var_types typ, VNFunc func, ValueNum arg0VN, ValueNum arg1VN)
{
    assert(VNEvalCanFoldBinaryFunc(typ, func, arg0VN, arg1VN));

    // if our func is the VNF_Cast operation we handle it first
    if (VNFuncIsNumericCast(func))
    {
        return EvalCastForConstantArgs(typ, func, arg0VN, arg1VN);
    }

    if (func == VNF_BitCast)
    {
        return EvalBitCastForConstantArgs(typ, arg0VN);
    }

    var_types arg0VNtyp = TypeOfVN(arg0VN);
    var_types arg1VNtyp = TypeOfVN(arg1VN);

    // When both arguments are floating point types
    // We defer to the EvalFuncForConstantFPArgs()
    if (varTypeIsFloating(arg0VNtyp) && varTypeIsFloating(arg1VNtyp))
    {
        return EvalFuncForConstantFPArgs(typ, func, arg0VN, arg1VN);
    }

    // after this we shouldn't have to deal with floating point types for arg0VN or arg1VN
    assert(!varTypeIsFloating(arg0VNtyp));
    assert(!varTypeIsFloating(arg1VNtyp));

    // Stack-normalize the result type.
    if (varTypeIsSmall(typ))
    {
        typ = TYP_INT;
    }

    ValueNum result; // left uninitialized, we are required to initialize it on all paths below.

    // Are both args of the same type?
    if (arg0VNtyp == arg1VNtyp)
    {
        if (arg0VNtyp == TYP_INT)
        {
            int arg0Val = ConstantValue<int>(arg0VN);
            int arg1Val = ConstantValue<int>(arg1VN);

            if (VNFuncIsComparison(func))
            {
                assert(typ == TYP_INT);
                result = VNForIntCon(EvalComparison(func, arg0Val, arg1Val));
            }
            else
            {
                assert(typ == TYP_INT);
                int resultVal = EvalOp<int>(func, arg0Val, arg1Val);
                result        = VNForIntCon(resultVal);
            }
        }
        else if (arg0VNtyp == TYP_LONG)
        {
            INT64 arg0Val = ConstantValue<INT64>(arg0VN);
            INT64 arg1Val = ConstantValue<INT64>(arg1VN);

            if (VNFuncIsComparison(func))
            {
                assert(typ == TYP_INT);
                result = VNForIntCon(EvalComparison(func, arg0Val, arg1Val));
            }
            else
            {
                assert(typ == TYP_LONG);
                INT64 resultVal = EvalOp<INT64>(func, arg0Val, arg1Val);
                result          = VNForLongCon(resultVal);
            }
        }
        else // both args are TYP_REF or both args are TYP_BYREF
        {
            size_t arg0Val = ConstantValue<size_t>(arg0VN); // We represent ref/byref constants as size_t's.
            size_t arg1Val = ConstantValue<size_t>(arg1VN); // Also we consider null to be zero.

            if (VNFuncIsComparison(func))
            {
                assert(typ == TYP_INT);
                result = VNForIntCon(EvalComparison(func, arg0Val, arg1Val));
            }
            else if (typ == TYP_INT) // We could see GT_OR of a constant ByRef and Null
            {
                int resultVal = (int)EvalOp<size_t>(func, arg0Val, arg1Val);
                result        = VNForIntCon(resultVal);
            }
            else // We could see GT_OR of a constant ByRef and Null
            {
                assert((typ == TYP_BYREF) || (typ == TYP_I_IMPL));
                size_t resultVal = EvalOp<size_t>(func, arg0Val, arg1Val);
                result           = VNForByrefCon((target_size_t)resultVal);
            }
        }
    }
    else // We have args of different types
    {
        // We represent ref/byref constants as size_t's.
        // Also we consider null to be zero.
        //
        INT64 arg0Val = GetConstantInt64(arg0VN);
        INT64 arg1Val = GetConstantInt64(arg1VN);

        if (VNFuncIsComparison(func))
        {
            assert(typ == TYP_INT);
            result = VNForIntCon(EvalComparison(func, arg0Val, arg1Val));
        }
        else if (typ == TYP_INT) // We could see GT_OR of an int and constant ByRef or Null
        {
            int resultVal = (int)EvalOp<INT64>(func, arg0Val, arg1Val);
            result        = VNForIntCon(resultVal);
        }
        else
        {
            assert(typ != TYP_INT);
            INT64 resultVal = EvalOp<INT64>(func, arg0Val, arg1Val);

            switch (typ)
            {
                case TYP_BYREF:
                    result = VNForByrefCon((target_size_t)resultVal);
                    break;
                case TYP_LONG:
                    result = VNForLongCon(resultVal);
                    break;
                case TYP_REF:
                    assert(resultVal == 0); // Only valid REF constant
                    result = VNForNull();
                    break;
                default:
                    unreached();
            }
        }
    }

    return result;
}

// Compute the proper value number when the VNFunc has all constant floating-point arguments
// This essentially must perform constant folding at value numbering time
//
ValueNum ValueNumStore::EvalFuncForConstantFPArgs(var_types typ, VNFunc func, ValueNum arg0VN, ValueNum arg1VN)
{
    assert(VNEvalCanFoldBinaryFunc(typ, func, arg0VN, arg1VN));

    // We expect both argument types to be floating-point types
    var_types arg0VNtyp = TypeOfVN(arg0VN);
    var_types arg1VNtyp = TypeOfVN(arg1VN);

    assert(varTypeIsFloating(arg0VNtyp));
    assert(varTypeIsFloating(arg1VNtyp));

    // We also expect both arguments to be of the same floating-point type
    assert(arg0VNtyp == arg1VNtyp);

    ValueNum result; // left uninitialized, we are required to initialize it on all paths below.

    if (VNFuncIsComparison(func))
    {
        assert(genActualType(typ) == TYP_INT);

        if (arg0VNtyp == TYP_FLOAT)
        {
            result = VNForIntCon(EvalComparison<float>(func, GetConstantSingle(arg0VN), GetConstantSingle(arg1VN)));
        }
        else
        {
            assert(arg0VNtyp == TYP_DOUBLE);
            result = VNForIntCon(EvalComparison<double>(func, GetConstantDouble(arg0VN), GetConstantDouble(arg1VN)));
        }
    }
    else
    {
        // We expect the return type to be the same as the argument type
        assert(varTypeIsFloating(typ));
        assert(arg0VNtyp == typ);

        if (typ == TYP_FLOAT)
        {
            float floatResultVal = EvalOp<float>(func, GetConstantSingle(arg0VN), GetConstantSingle(arg1VN));
            result               = VNForFloatCon(floatResultVal);
        }
        else
        {
            assert(typ == TYP_DOUBLE);

            double doubleResultVal = EvalOp<double>(func, GetConstantDouble(arg0VN), GetConstantDouble(arg1VN));
            result                 = VNForDoubleCon(doubleResultVal);
        }
    }

    return result;
}

// Compute the proper value number for a VNF_Cast with constant arguments
// This essentially must perform constant folding at value numbering time
//
ValueNum ValueNumStore::EvalCastForConstantArgs(var_types typ, VNFunc func, ValueNum arg0VN, ValueNum arg1VN)
{
    assert(VNFuncIsNumericCast(func));
    assert(IsVNConstant(arg0VN) && IsVNConstant(arg1VN));

    // Stack-normalize the result type.
    if (varTypeIsSmall(typ))
    {
        typ = TYP_INT;
    }

    var_types arg0VNtyp = TypeOfVN(arg0VN);

    if (IsVNHandle(arg0VN))
    {
        // We don't allow handles to be cast to random var_types.
        assert(typ == TYP_I_IMPL);
    }

    // We previously encoded the castToType operation using VNForCastOper().
    var_types castToType;
    bool      srcIsUnsigned;
    GetCastOperFromVN(arg1VN, &castToType, &srcIsUnsigned);
    var_types castFromType = arg0VNtyp;
    bool      checkedCast  = func == VNF_CastOvf;

    switch (castFromType) // GT_CAST source type
    {
#ifndef TARGET_64BIT
        case TYP_REF:
        case TYP_BYREF:
#endif
        case TYP_INT:
        {
            int arg0Val = GetConstantInt32(arg0VN);
            assert(!checkedCast || !CheckedOps::CastFromIntOverflows(arg0Val, castToType, srcIsUnsigned));

            switch (castToType)
            {
                case TYP_BYTE:
                    assert(typ == TYP_INT);
                    return VNForIntCon(INT8(arg0Val));
                case TYP_UBYTE:
                    assert(typ == TYP_INT);
                    return VNForIntCon(UINT8(arg0Val));
                case TYP_SHORT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(INT16(arg0Val));
                case TYP_USHORT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(UINT16(arg0Val));
                case TYP_INT:
                case TYP_UINT:
                    assert(typ == TYP_INT);
                    return arg0VN;
                case TYP_LONG:
                case TYP_ULONG:
                    assert(!IsVNHandle(arg0VN));
#ifdef TARGET_64BIT
                    if (typ == TYP_LONG)
                    {
                        if (srcIsUnsigned)
                        {
                            return VNForLongCon(INT64(unsigned(arg0Val)));
                        }
                        else
                        {
                            return VNForLongCon(INT64(arg0Val));
                        }
                    }
                    else
                    {
                        assert(typ == TYP_BYREF);
                        return VNForByrefCon(target_size_t(arg0Val));
                    }
#else // TARGET_32BIT
                    if (srcIsUnsigned)
                        return VNForLongCon(INT64(unsigned(arg0Val)));
                    else
                        return VNForLongCon(INT64(arg0Val));
#endif
                case TYP_BYREF:
                    assert(typ == TYP_BYREF);
                    return VNForByrefCon(target_size_t(arg0Val));

                case TYP_FLOAT:
                    assert(typ == TYP_FLOAT);
                    if (srcIsUnsigned)
                    {
                        return VNForFloatCon(float(unsigned(arg0Val)));
                    }
                    else
                    {
                        return VNForFloatCon(float(arg0Val));
                    }
                case TYP_DOUBLE:
                    assert(typ == TYP_DOUBLE);
                    if (srcIsUnsigned)
                    {
                        return VNForDoubleCon(double(unsigned(arg0Val)));
                    }
                    else
                    {
                        return VNForDoubleCon(double(arg0Val));
                    }
                default:
                    unreached();
            }
            break;
        }
#ifdef TARGET_64BIT
        case TYP_REF:
        case TYP_BYREF:
#endif
        case TYP_LONG:
        {
            INT64 arg0Val = GetConstantInt64(arg0VN);
            assert(!checkedCast || !CheckedOps::CastFromLongOverflows(arg0Val, castToType, srcIsUnsigned));

            switch (castToType)
            {
                case TYP_BYTE:
                    assert(typ == TYP_INT);
                    return VNForIntCon(INT8(arg0Val));
                case TYP_UBYTE:
                    assert(typ == TYP_INT);
                    return VNForIntCon(UINT8(arg0Val));
                case TYP_SHORT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(INT16(arg0Val));
                case TYP_USHORT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(UINT16(arg0Val));
                case TYP_INT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(INT32(arg0Val));
                case TYP_UINT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(UINT32(arg0Val));
                case TYP_LONG:
                case TYP_ULONG:
                    assert(typ == TYP_LONG);
                    return arg0VN;
                case TYP_BYREF:
                    assert(typ == TYP_BYREF);
                    return VNForByrefCon((target_size_t)arg0Val);
                case TYP_FLOAT:
                    assert(typ == TYP_FLOAT);
                    if (srcIsUnsigned)
                    {
                        return VNForFloatCon(FloatingPointUtils::convertUInt64ToFloat(UINT64(arg0Val)));
                    }
                    else
                    {
                        return VNForFloatCon(float(arg0Val));
                    }
                case TYP_DOUBLE:
                    assert(typ == TYP_DOUBLE);
                    if (srcIsUnsigned)
                    {
                        return VNForDoubleCon(FloatingPointUtils::convertUInt64ToDouble(UINT64(arg0Val)));
                    }
                    else
                    {
                        return VNForDoubleCon(double(arg0Val));
                    }
                default:
                    unreached();
            }
        }
        case TYP_FLOAT:
        {
            float arg0Val = GetConstantSingle(arg0VN);
            assert(!CheckedOps::CastFromFloatOverflows(arg0Val, castToType));

            switch (castToType)
            {
                case TYP_BYTE:
                    assert(typ == TYP_INT);
                    return VNForIntCon(INT8(arg0Val));
                case TYP_UBYTE:
                    assert(typ == TYP_INT);
                    return VNForIntCon(UINT8(arg0Val));
                case TYP_SHORT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(INT16(arg0Val));
                case TYP_USHORT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(UINT16(arg0Val));
                case TYP_INT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(INT32(arg0Val));
                case TYP_UINT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(UINT32(arg0Val));
                case TYP_LONG:
                    assert(typ == TYP_LONG);
                    return VNForLongCon(INT64(arg0Val));
                case TYP_ULONG:
                    assert(typ == TYP_LONG);
                    return VNForLongCon(UINT64(arg0Val));
                case TYP_FLOAT:
                    assert(typ == TYP_FLOAT);
                    return VNForFloatCon(arg0Val);
                case TYP_DOUBLE:
                    assert(typ == TYP_DOUBLE);
                    return VNForDoubleCon(double(arg0Val));
                default:
                    unreached();
            }
        }
        case TYP_DOUBLE:
        {
            double arg0Val = GetConstantDouble(arg0VN);
            assert(!CheckedOps::CastFromDoubleOverflows(arg0Val, castToType));

            switch (castToType)
            {
                case TYP_BYTE:
                    assert(typ == TYP_INT);
                    return VNForIntCon(INT8(arg0Val));
                case TYP_UBYTE:
                    assert(typ == TYP_INT);
                    return VNForIntCon(UINT8(arg0Val));
                case TYP_SHORT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(INT16(arg0Val));
                case TYP_USHORT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(UINT16(arg0Val));
                case TYP_INT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(INT32(arg0Val));
                case TYP_UINT:
                    assert(typ == TYP_INT);
                    return VNForIntCon(UINT32(arg0Val));
                case TYP_LONG:
                    assert(typ == TYP_LONG);
                    return VNForLongCon(INT64(arg0Val));
                case TYP_ULONG:
                    assert(typ == TYP_LONG);
                    return VNForLongCon(UINT64(arg0Val));
                case TYP_FLOAT:
                    assert(typ == TYP_FLOAT);
                    return VNForFloatCon(float(arg0Val));
                case TYP_DOUBLE:
                    assert(typ == TYP_DOUBLE);
                    return VNForDoubleCon(arg0Val);
                default:
                    unreached();
            }
        }
        default:
            unreached();
    }
}

//------------------------------------------------------------------------
// EvalBitCastForConstantArgs: Evaluate "BitCast(const)".
//
// Arguments:
//    dstType - The target type
//    arg0VN  - VN of the argument (must be a constant)
//
// Return Value:
//    The constant VN representing "BitCast<dstType>(arg0VN)".
//
ValueNum ValueNumStore::EvalBitCastForConstantArgs(var_types dstType, ValueNum arg0VN)
{
    // Handles - when generating relocatable code - don't represent their final
    // values, so we'll not fold bitcasts from them (always, for simplicity).
    assert(!IsVNHandle(arg0VN));

    var_types srcType = TypeOfVN(arg0VN);
    assert((genTypeSize(srcType) == genTypeSize(dstType)) || (varTypeIsSmall(dstType) && (srcType == TYP_INT)));

    int           int32    = 0;
    int64_t       int64    = 0;
    target_size_t nuint    = 0;
    float         float32  = 0;
    double        float64  = 0;
    simd8_t       simd8    = {};
    unsigned char bytes[8] = {};

    switch (srcType)
    {
        case TYP_INT:
            int32 = ConstantValue<int>(arg0VN);
            memcpy(bytes, &int32, sizeof(int32));
            break;
        case TYP_LONG:
            int64 = ConstantValue<int64_t>(arg0VN);
            memcpy(bytes, &int64, sizeof(int64));
            break;
        case TYP_BYREF:
            nuint = ConstantValue<target_size_t>(arg0VN);
            memcpy(bytes, &nuint, sizeof(nuint));
            break;
        case TYP_REF:
            noway_assert(arg0VN == VNForNull());
            nuint = 0;
            memcpy(bytes, &nuint, sizeof(nuint));
            break;
        case TYP_FLOAT:
            float32 = ConstantValue<float>(arg0VN);
            memcpy(bytes, &float32, sizeof(float32));
            break;
        case TYP_DOUBLE:
            float64 = ConstantValue<double>(arg0VN);
            memcpy(bytes, &float64, sizeof(float64));
            break;
#if defined(FEATURE_SIMD)
        case TYP_SIMD8:
            simd8 = ConstantValue<simd8_t>(arg0VN);
            memcpy(bytes, &simd8, sizeof(simd8));
            break;
#endif // FEATURE_SIMD
        default:
            unreached();
    }

    // "BitCast<small type>" has the semantic of only changing the upper bits (without truncation).
    if (varTypeIsSmall(dstType))
    {
        assert(FitsIn(varTypeToSigned(dstType), int32) || FitsIn(varTypeToUnsigned(dstType), int32));
    }

    switch (dstType)
    {
        case TYP_UBYTE:
            memcpy(&int32, bytes, sizeof(int32));
            return VNForIntCon(static_cast<uint8_t>(int32));
        case TYP_BYTE:
            memcpy(&int32, bytes, sizeof(int32));
            return VNForIntCon(static_cast<int8_t>(int32));
        case TYP_USHORT:
            memcpy(&int32, bytes, sizeof(int32));
            return VNForIntCon(static_cast<uint16_t>(int32));
        case TYP_SHORT:
            memcpy(&int32, bytes, sizeof(int32));
            return VNForIntCon(static_cast<int16_t>(int32));
        case TYP_INT:
            memcpy(&int32, bytes, sizeof(int32));
            return VNForIntCon(int32);
        case TYP_LONG:
            memcpy(&int64, bytes, sizeof(int64));
            return VNForLongCon(int64);
        case TYP_BYREF:
            memcpy(&nuint, bytes, sizeof(nuint));
            return VNForByrefCon(nuint);
        case TYP_FLOAT:
            memcpy(&float32, bytes, sizeof(float32));
            return VNForFloatCon(float32);
        case TYP_DOUBLE:
            memcpy(&float64, bytes, sizeof(float64));
            return VNForDoubleCon(float64);
#if defined(FEATURE_SIMD)
        case TYP_SIMD8:
            memcpy(&simd8, bytes, sizeof(simd8));
            return VNForSimd8Con(simd8);
#endif // FEATURE_SIMD
        default:
            unreached();
    }
}

//------------------------------------------------------------------------
// VNEvalFoldTypeCompare:
//
// Arguments:
//    type   - The result type
//    func   - The function
//    arg0VN - VN of the first argument
//    arg1VN - VN of the second argument
//
// Return Value:
//    NoVN if this is not a foldable type compare
//    Simplified (perhaps constant) VN if it is foldable.
//
// Notes:
//    Value number counterpart to gtFoldTypeCompare
//    Doesn't handle all the cases (yet).
//
//    (EQ/NE (TypeHandleToRuntimeType x) (TypeHandleToRuntimeType y)) == (EQ/NE x y)
//
ValueNum ValueNumStore::VNEvalFoldTypeCompare(var_types type, VNFunc func, ValueNum arg0VN, ValueNum arg1VN)
{
    const genTreeOps oper = genTreeOps(func);
    assert(GenTree::StaticOperIs(oper, GT_EQ, GT_NE));

    VNFuncApp  arg0Func;
    const bool arg0IsFunc = GetVNFunc(arg0VN, &arg0Func);

    if (!arg0IsFunc || (!arg0Func.FuncIs(VNF_TypeHandleToRuntimeType)))
    {
        return NoVN;
    }

    VNFuncApp  arg1Func;
    const bool arg1IsFunc = GetVNFunc(arg1VN, &arg1Func);

    if (!arg1IsFunc || (!arg1Func.FuncIs(VNF_TypeHandleToRuntimeType)))
    {
        return NoVN;
    }

    // Only re-express as handle equality when we have known
    // class handles and the VM agrees comparing these gives the same
    // result as comparing the runtime types.
    //
    // Note that VN actually tracks the value of embedded handle;
    // we need to pass the VM the associated the compile time handles,
    // in case they differ (say for AOT).
    //
    ValueNum handle0 = arg0Func.GetArg(0);
    if (!IsVNHandle(handle0))
    {
        return NoVN;
    }

    ValueNum handle1 = arg1Func.GetArg(0);
    if (!IsVNHandle(handle1))
    {
        return NoVN;
    }

    assert(GetHandleFlags(handle0) == GTF_ICON_CLASS_HDL);
    assert(GetHandleFlags(handle1) == GTF_ICON_CLASS_HDL);

    const ssize_t handleVal0 = ConstantValue<ssize_t>(handle0);
    const ssize_t handleVal1 = ConstantValue<ssize_t>(handle1);
    ssize_t       compileTimeHandle0;
    ssize_t       compileTimeHandle1;

    // These mappings should always exist.
    //
    const bool found0 = m_embeddedToCompileTimeHandleMap.TryGetValue(handleVal0, &compileTimeHandle0);
    const bool found1 = m_embeddedToCompileTimeHandleMap.TryGetValue(handleVal1, &compileTimeHandle1);
    assert(found0 && found1);

    // We may see null compile time handles for some constructed class handle cases.
    // We should fix the construction if possible. But just skip those cases for now.
    //
    if ((compileTimeHandle0 == 0) || (compileTimeHandle1 == 0))
    {
        return NoVN;
    }

    JITDUMP("Asking runtime to compare %p (%s) and %p (%s) for equality\n", (void*)dspPtr(compileTimeHandle0),
            m_compiler->eeGetClassName(CORINFO_CLASS_HANDLE(compileTimeHandle0)), (void*)dspPtr(compileTimeHandle1),
            m_compiler->eeGetClassName(CORINFO_CLASS_HANDLE(compileTimeHandle1)));

    ValueNum               result = NoVN;
    const TypeCompareState s =
        m_compiler->info.compCompHnd->compareTypesForEquality(CORINFO_CLASS_HANDLE(compileTimeHandle0),
                                                              CORINFO_CLASS_HANDLE(compileTimeHandle1));
    if (s != TypeCompareState::May)
    {
        const bool typesAreEqual = (s == TypeCompareState::Must);
        const bool operatorIsEQ  = (oper == GT_EQ);
        const int  compareResult = operatorIsEQ ^ typesAreEqual ? 0 : 1;
        JITDUMP("Runtime reports comparison is known at jit time: %u\n", compareResult);
        result = VNForIntCon(compareResult);
    }

    return result;
}

//------------------------------------------------------------------------
// VNEvalCanFoldBinaryFunc: Can the given binary function be constant-folded?
//
// Arguments:
//    type   - The result type
//    func   - The function
//    arg0VN - VN of the first argument
//    arg1VN - VN of the second argument
//
// Return Value:
//    Whether the caller can constant-fold "func" with the given arguments.
//
// Notes:
//    Returning "true" from this method implies support for evaluating the
//    function in "EvalFuncForConstantArgs" (one of its callees).
//
bool ValueNumStore::VNEvalCanFoldBinaryFunc(var_types type, VNFunc func, ValueNum arg0VN, ValueNum arg1VN)
{
    if (!IsVNConstant(arg0VN) || !IsVNConstant(arg1VN))
    {
        return false;
    }

    if (func < VNF_Boundary)
    {
        switch (genTreeOps(func))
        {
            case GT_ADD:
            case GT_SUB:
            case GT_MUL:
            case GT_DIV:
            case GT_MOD:

            case GT_UDIV:
            case GT_UMOD:

            case GT_AND:
            case GT_OR:
            case GT_XOR:

            case GT_LSH:
            case GT_RSH:
            case GT_RSZ:
            case GT_ROL:
            case GT_ROR:
            case GT_GT:
            case GT_GE:
            case GT_LT:
            case GT_LE:
                if (m_compiler->opts.compReloc && (IsVNHandle(arg0VN) || IsVNHandle(arg1VN)))
                {
                    return false;
                }
                break;

            case GT_EQ:
            case GT_NE:
                break;

            default:
                return false;
        }
    }
    else
    {
        switch (func)
        {
            case VNF_GT_UN:
            case VNF_GE_UN:
            case VNF_LT_UN:
            case VNF_LE_UN:

            case VNF_ADD_OVF:
            case VNF_SUB_OVF:
            case VNF_MUL_OVF:
            case VNF_ADD_UN_OVF:
            case VNF_SUB_UN_OVF:
            case VNF_MUL_UN_OVF:
                if (m_compiler->opts.compReloc && (IsVNHandle(arg0VN) || IsVNHandle(arg1VN)))
                {
                    return false;
                }
                break;

            case VNF_Cast:
            case VNF_CastOvf:
                if ((type != TYP_I_IMPL) && IsVNHandle(arg0VN))
                {
                    return false;
                }
                break;

            case VNF_BitCast:
                if (!varTypeIsArithmetic(type) || IsVNHandle(arg0VN))
                {
                    return false;
                }
                break;

            default:
                return false;
        }
    }

    // It is possible for us to have mismatched types (see Bug 750863)
    // We don't try to fold a binary operation when one of the constant operands
    // is a floating-point constant and the other is not, except for casts.
    // For casts, the second operand just carries the information about the type.

    var_types arg0VNtyp      = TypeOfVN(arg0VN);
    bool      arg0IsFloating = varTypeIsFloating(arg0VNtyp);

    var_types arg1VNtyp      = TypeOfVN(arg1VN);
    bool      arg1IsFloating = varTypeIsFloating(arg1VNtyp);

    if (!VNFuncIsNumericCast(func) && (func != VNF_BitCast) && (arg0IsFloating != arg1IsFloating))
    {
        return false;
    }

    if (type == TYP_BYREF)
    {
        // We don't want to fold expressions that produce TYP_BYREF
        return false;
    }

    return true;
}

//------------------------------------------------------------------------
// VNEvalCanFoldUnaryFunc: Can the given unary function be constant-folded?
//
// Arguments:
//    type   - The result type
//    func   - The function
//    arg0VN - VN of the argument
//
// Return Value:
//    Whether the caller can constant-fold "func" with the given argument.
//
// Notes:
//    Returning "true" from this method implies support for evaluating the
//    function in "EvalFuncForConstantArgs" (one of its callees).
//
bool ValueNumStore::VNEvalCanFoldUnaryFunc(var_types typ, VNFunc func, ValueNum arg0VN)
{
    if (!IsVNConstant(arg0VN))
    {
        return false;
    }

    if (func < VNF_Boundary)
    {
        switch (genTreeOps(func))
        {
            case GT_NEG:
            case GT_NOT:
            case GT_BSWAP16:
            case GT_BSWAP:
                return true;

            default:
                return false;
        }
    }

    return false;
}

//----------------------------------------------------------------------------------------
//  VNEvalShouldFold - Returns true if we should perform the folding operation.
//                     It returns false if we don't want to fold the expression,
//                     because it will always throw an exception.
//
// Arguments:
//    typ            - The type of the resulting ValueNum produced by 'func'
//    func           - Any binary VNFunc
//    arg0VN         - The ValueNum of the first argument to 'func'
//    arg1VN         - The ValueNum of the second argument to 'func'
//
// Return Value:     - Returns true if we should perform a folding operation.
//
// Notes:            - Does not handle operations producing TYP_BYREF.
//
bool ValueNumStore::VNEvalShouldFold(var_types typ, VNFunc func, ValueNum arg0VN, ValueNum arg1VN)
{
    assert(typ != TYP_BYREF);

    // We have some arithmetic operations that will always throw
    // an exception given particular constant argument(s).
    // (i.e. integer division by zero)
    //
    // We will avoid performing any constant folding on them
    // since they won't actually produce any result.
    // Instead they always will throw an exception.

    // Floating point operations do not throw exceptions.
    if (varTypeIsFloating(typ))
    {
        return true;
    }

    genTreeOps oper = genTreeOps(func);
    // Is this an integer divide/modulo that will always throw an exception?
    if (GenTree::StaticOperIs(oper, GT_DIV, GT_UDIV, GT_MOD, GT_UMOD))
    {
        if (!((typ == TYP_INT) || (typ == TYP_LONG)))
        {
            assert(!"Unexpected type in VNEvalShouldFold for integer division/modulus");
            return false;
        }
        // Just in case we have mismatched types.
        if ((TypeOfVN(arg0VN) != typ) || (TypeOfVN(arg1VN) != typ))
        {
            return false;
        }

        INT64 divisor = CoercedConstantValue<INT64>(arg1VN);

        if (divisor == 0)
        {
            // Don't fold, we have a divide by zero.
            return false;
        }
        else if ((oper == GT_DIV || oper == GT_MOD) && (divisor == -1))
        {
            // Don't fold if we have a division of INT32_MIN or INT64_MIN by -1.
            // Note that while INT_MIN % -1 is mathematically well-defined (and equal to 0),
            // we still give up on folding it because the "idiv" instruction is used to compute it on x64.
            // And "idiv" raises an exception on such inputs.
            INT64 dividend    = CoercedConstantValue<INT64>(arg0VN);
            INT64 badDividend = typ == TYP_INT ? INT32_MIN : INT64_MIN;

            // Only fold if our dividend is good.
            return dividend != badDividend;
        }
    }

    // Is this a checked operation that will always throw an exception?
    if (VNFuncIsOverflowArithmetic(func))
    {
        if (typ == TYP_INT)
        {
            int op1 = ConstantValue<int>(arg0VN);
            int op2 = ConstantValue<int>(arg1VN);

            switch (func)
            {
                case VNF_ADD_OVF:
                    return !CheckedOps::AddOverflows(op1, op2, CheckedOps::Signed);
                case VNF_SUB_OVF:
                    return !CheckedOps::SubOverflows(op1, op2, CheckedOps::Signed);
                case VNF_MUL_OVF:
                    return !CheckedOps::MulOverflows(op1, op2, CheckedOps::Signed);
                case VNF_ADD_UN_OVF:
                    return !CheckedOps::AddOverflows(op1, op2, CheckedOps::Unsigned);
                case VNF_SUB_UN_OVF:
                    return !CheckedOps::SubOverflows(op1, op2, CheckedOps::Unsigned);
                case VNF_MUL_UN_OVF:
                    return !CheckedOps::MulOverflows(op1, op2, CheckedOps::Unsigned);
                default:
                    assert(!"Unexpected checked operation in VNEvalShouldFold");
                    return false;
            }
        }
        else if (typ == TYP_LONG)
        {
            INT64 op1 = ConstantValue<INT64>(arg0VN);
            INT64 op2 = ConstantValue<INT64>(arg1VN);

            switch (func)
            {
                case VNF_ADD_OVF:
                    return !CheckedOps::AddOverflows(op1, op2, CheckedOps::Signed);
                case VNF_SUB_OVF:
                    return !CheckedOps::SubOverflows(op1, op2, CheckedOps::Signed);
                case VNF_MUL_OVF:
                    return !CheckedOps::MulOverflows(op1, op2, CheckedOps::Signed);
                case VNF_ADD_UN_OVF:
                    return !CheckedOps::AddOverflows(op1, op2, CheckedOps::Unsigned);
                case VNF_SUB_UN_OVF:
                    return !CheckedOps::SubOverflows(op1, op2, CheckedOps::Unsigned);
                case VNF_MUL_UN_OVF:
                    return !CheckedOps::MulOverflows(op1, op2, CheckedOps::Unsigned);
                default:
                    assert(!"Unexpected checked operation in VNEvalShouldFold");
                    return false;
            }
        }
        else
        {
            assert(!"Unexpected type in VNEvalShouldFold for overflow arithmetic");
            return false;
        }
    }

    // Is this a checked cast that will always throw an exception or one with an implementation-defined result?
    if (VNFuncIsNumericCast(func))
    {
        var_types castFromType = TypeOfVN(arg0VN);

        // By policy, we do not fold conversions from floating-point types that result in
        // overflow, as the value the C++ compiler gives us does not always match our own codegen.
        if ((func == VNF_CastOvf) || varTypeIsFloating(castFromType))
        {
            var_types castToType;
            bool      fromUnsigned;
            GetCastOperFromVN(arg1VN, &castToType, &fromUnsigned);

            switch (castFromType)
            {
                case TYP_INT:
                    return !CheckedOps::CastFromIntOverflows(GetConstantInt32(arg0VN), castToType, fromUnsigned);
                case TYP_LONG:
                    return !CheckedOps::CastFromLongOverflows(GetConstantInt64(arg0VN), castToType, fromUnsigned);
                case TYP_FLOAT:
                    return !CheckedOps::CastFromFloatOverflows(GetConstantSingle(arg0VN), castToType);
                case TYP_DOUBLE:
                    return !CheckedOps::CastFromDoubleOverflows(GetConstantDouble(arg0VN), castToType);
                default:
                    return false;
            }
        }
    }

    return true;
}

// Table entry describing when AND/OR of two relops
// with identical operands can be combined into one
// or result in true/false
//
struct RelatedRelopEntry
{
    VNFunc relop0;
    VNFunc relop1;
    int    constantValue;
    VNFunc jointRelop;
};

// clang-format off

static const RelatedRelopEntry s_relatedRelopTable_AND[] = {
    // EQ & ...
    {VNF_EQ, VNF_EQ, -1, VNF_EQ},
    {VNF_EQ, VNF_NE,  0, VNF_COUNT},
    {VNF_EQ, VNF_LE, -1, VNF_EQ},
    {VNF_EQ, VNF_LT,  0, VNF_COUNT},
    {VNF_EQ, VNF_GT,  0, VNF_COUNT},
    {VNF_EQ, VNF_GE, -1, VNF_EQ},

    {VNF_EQ, VNF_LE_UN,     -1, VNF_EQ},
    {VNF_EQ, VNF_LT_UN,      0, VNF_COUNT},
    {VNF_EQ, VNF_GT_UN,      0, VNF_COUNT},
    {VNF_EQ, VNF_GE_UN,     -1, VNF_EQ},

    // NE & ...
    {VNF_NE, VNF_EQ,  0, VNF_COUNT},
    {VNF_NE, VNF_NE, -1, VNF_NE},
    {VNF_NE, VNF_LE, -1, VNF_LT},
    {VNF_NE, VNF_LT, -1, VNF_LT},
    {VNF_NE, VNF_GT, -1, VNF_GT},
    {VNF_NE, VNF_GE, -1, VNF_GT},

    {VNF_NE, VNF_LE_UN,     -1, VNF_LT_UN},
    {VNF_NE, VNF_LT_UN,     -1, VNF_LT_UN},
    {VNF_NE, VNF_GT_UN,     -1, VNF_GT_UN},
    {VNF_NE, VNF_GE_UN,     -1, VNF_GT_UN},

    // LE & ...
    {VNF_LE, VNF_EQ, -1, VNF_EQ},
    {VNF_LE, VNF_NE, -1, VNF_LT},
    {VNF_LE, VNF_LE, -1, VNF_LE},
    {VNF_LE, VNF_LT, -1, VNF_LT},
    {VNF_LE, VNF_GT,  0, VNF_COUNT},
    {VNF_LE, VNF_GE, -1, VNF_EQ},

    // LT & ...
    {VNF_LT, VNF_EQ,  0, VNF_COUNT},
    {VNF_LT, VNF_NE, -1, VNF_LT},
    {VNF_LT, VNF_LE, -1, VNF_LT},
    {VNF_LT, VNF_LT, -1, VNF_LT},
    {VNF_LT, VNF_GT,  0, VNF_COUNT},
    {VNF_LT, VNF_GE,  0, VNF_COUNT},

    // GT & ...
    {VNF_GT, VNF_EQ,  0, VNF_COUNT},
    {VNF_GT, VNF_NE, -1, VNF_GT},
    {VNF_GT, VNF_LE,  0, VNF_COUNT},
    {VNF_GT, VNF_LT,  0, VNF_COUNT},
    {VNF_GT, VNF_GT, -1, VNF_GT},
    {VNF_GT, VNF_GE, -1, VNF_GT},

    // GE & ...
    {VNF_GE, VNF_EQ, -1, VNF_EQ},
    {VNF_GE, VNF_NE, -1, VNF_GT},
    {VNF_GE, VNF_LE, -1, VNF_EQ},
    {VNF_GE, VNF_LT,  0, VNF_COUNT},
    {VNF_GE, VNF_GT, -1, VNF_GT},
    {VNF_GE, VNF_GE, -1, VNF_GE},

    // LEU & ...
    {VNF_LE_UN,     VNF_EQ, -1, VNF_EQ},
    {VNF_LE_UN,     VNF_NE, -1, VNF_LT_UN},
    {VNF_LE_UN,     VNF_LE_UN,     -1, VNF_LE_UN},
    {VNF_LE_UN,     VNF_LT_UN,     -1, VNF_LT_UN},
    {VNF_LE_UN,     VNF_GT_UN,      0, VNF_COUNT},
    {VNF_LE_UN,     VNF_GE_UN,     -1, VNF_EQ},

    // LTU & ...
    {VNF_LT_UN,     VNF_EQ,  0, VNF_COUNT},
    {VNF_LT_UN,     VNF_NE, -1, VNF_LT_UN},
    {VNF_LT_UN,     VNF_LE_UN,     -1, VNF_LT_UN},
    {VNF_LT_UN,     VNF_LT_UN,     -1, VNF_LT_UN},
    {VNF_LT_UN,     VNF_GT_UN,      0, VNF_COUNT},
    {VNF_LT_UN,     VNF_GE_UN,      0, VNF_COUNT},

    // GTU & ...
    {VNF_GT_UN,     VNF_EQ,  0, VNF_COUNT},
    {VNF_GT_UN,     VNF_NE, -1, VNF_GT_UN},
    {VNF_GT_UN,     VNF_LE_UN,      0, VNF_COUNT},
    {VNF_GT_UN,     VNF_LT_UN,      0, VNF_COUNT},
    {VNF_GT_UN,     VNF_GT_UN,     -1, VNF_GT_UN},
    {VNF_GT_UN,     VNF_GE_UN,     -1, VNF_GT_UN},

    // GEU & ...
    {VNF_GE_UN,     VNF_EQ, -1, VNF_EQ},
    {VNF_GE_UN,     VNF_NE, -1, VNF_GT_UN},
    {VNF_GE_UN,     VNF_LE_UN,     -1, VNF_EQ},
    {VNF_GE_UN,     VNF_LT_UN,      0, VNF_COUNT},
    {VNF_GE_UN,     VNF_GT_UN,     -1, VNF_GT_UN},
    {VNF_GE_UN,     VNF_GE_UN,     -1, VNF_GE_UN},
};

static const RelatedRelopEntry s_relatedRelopTable_OR[] = {
    // EQ | ...
    {VNF_EQ, VNF_EQ, -1, VNF_EQ},
    {VNF_EQ, VNF_NE,  1, VNF_COUNT},
    {VNF_EQ, VNF_LE, -1, VNF_LE},
    {VNF_EQ, VNF_LT, -1, VNF_LE},
    {VNF_EQ, VNF_GT, -1, VNF_GE},
    {VNF_EQ, VNF_GE, -1, VNF_GE},

    {VNF_EQ, VNF_LE_UN,     -1, VNF_LE_UN},
    {VNF_EQ, VNF_LT_UN,     -1, VNF_LE_UN},
    {VNF_EQ, VNF_GT_UN,     -1, VNF_GE_UN},
    {VNF_EQ, VNF_GE_UN,     -1, VNF_GE_UN},

    // NE | ...
    {VNF_NE, VNF_EQ,  1, VNF_COUNT},
    {VNF_NE, VNF_NE, -1, VNF_NE},
    {VNF_NE, VNF_LE,  1, VNF_COUNT},
    {VNF_NE, VNF_LT, -1, VNF_NE},
    {VNF_NE, VNF_GT, -1, VNF_NE},
    {VNF_NE, VNF_GE,  1, VNF_COUNT},

    {VNF_NE, VNF_LE_UN,      1, VNF_COUNT},
    {VNF_NE, VNF_LT_UN,     -1, VNF_NE},
    {VNF_NE, VNF_GT_UN,     -1, VNF_NE},
    {VNF_NE, VNF_GE_UN,      1, VNF_COUNT},

    // LE | ...
    {VNF_LE, VNF_EQ, -1, VNF_LE},
    {VNF_LE, VNF_NE,  1, VNF_COUNT},
    {VNF_LE, VNF_LE, -1, VNF_LE},
    {VNF_LE, VNF_LT, -1, VNF_LE},
    {VNF_LE, VNF_GT,  1, VNF_COUNT},
    {VNF_LE, VNF_GE,  1, VNF_COUNT},

    // LT | ...
    {VNF_LT, VNF_EQ, -1, VNF_LE},
    {VNF_LT, VNF_NE, -1, VNF_NE},
    {VNF_LT, VNF_LE, -1, VNF_LE},
    {VNF_LT, VNF_LT, -1, VNF_LT},
    {VNF_LT, VNF_GT, -1, VNF_NE},
    {VNF_LT, VNF_GE,  1, VNF_COUNT},

    // GT | ...
    {VNF_GT, VNF_EQ, -1, VNF_GE},
    {VNF_GT, VNF_NE, -1, VNF_NE},
    {VNF_GT, VNF_LE,  1, VNF_COUNT},
    {VNF_GT, VNF_LT, -1, VNF_NE},
    {VNF_GT, VNF_GT, -1, VNF_GT},
    {VNF_GT, VNF_GE, -1, VNF_GE},

    // GE | ...
    {VNF_GE, VNF_EQ, -1, VNF_GE},
    {VNF_GE, VNF_NE,  1, VNF_COUNT},
    {VNF_GE, VNF_LE,  1, VNF_COUNT},
    {VNF_GE, VNF_LT,  1, VNF_COUNT},
    {VNF_GE, VNF_GT, -1, VNF_GE},
    {VNF_GE, VNF_GE, -1, VNF_GE},

    // LEU | ...
    {VNF_LE_UN,     VNF_EQ, -1, VNF_LE_UN},
    {VNF_LE_UN,     VNF_NE,  1, VNF_COUNT},
    {VNF_LE_UN,     VNF_LE_UN,     -1, VNF_LE_UN},
    {VNF_LE_UN,     VNF_LT_UN,     -1, VNF_LE_UN},
    {VNF_LE_UN,     VNF_GT_UN,      1, VNF_COUNT},
    {VNF_LE_UN,     VNF_GE_UN,      1, VNF_COUNT},

    // LTU | ...
    {VNF_LT_UN,     VNF_EQ, -1, VNF_LE_UN},
    {VNF_LT_UN,     VNF_NE, -1, VNF_NE},
    {VNF_LT_UN,     VNF_LE_UN,     -1, VNF_LE_UN},
    {VNF_LT_UN,     VNF_LT_UN,     -1, VNF_LT_UN},
    {VNF_LT_UN,     VNF_GT_UN,     -1, VNF_NE},
    {VNF_LT_UN,     VNF_GE_UN,      1, VNF_COUNT},

    // GTU | ...
    {VNF_GT_UN,     VNF_EQ, -1, VNF_GE_UN},
    {VNF_GT_UN,     VNF_NE, -1, VNF_NE},
    {VNF_GT_UN,     VNF_LE_UN,      1, VNF_COUNT},
    {VNF_GT_UN,     VNF_LT_UN,     -1, VNF_NE},
    {VNF_GT_UN,     VNF_GT_UN,     -1, VNF_GT_UN},
    {VNF_GT_UN,     VNF_GE_UN,     -1, VNF_GE_UN},

    // GEU | ...
    {VNF_GE_UN,     VNF_EQ, -1, VNF_GE_UN},
    {VNF_GE_UN,     VNF_NE,  1, VNF_COUNT},
    {VNF_GE_UN,     VNF_LE_UN,      1, VNF_COUNT},
    {VNF_GE_UN,     VNF_LT_UN,      1, VNF_COUNT},
    {VNF_GE_UN,     VNF_GT_UN,     -1, VNF_GE_UN},
    {VNF_GE_UN,     VNF_GE_UN,     -1, VNF_GE_UN},
};

// clang-format on

//----------------------------------------------------------------------------------------
//  EvalUsingMathIdentity
//                   - Attempts to evaluate 'func' by using mathematical identities
//                     that can be applied to 'func'.
//
// Arguments:
//    typ            - The type of the resulting ValueNum produced by 'func'
//    func           - Any binary VNFunc
//    arg0VN         - The ValueNum of the first argument to 'func'
//    arg1VN         - The ValueNum of the second argument to 'func'
//
// Return Value:     - When successful a  ValueNum for the expression is returned.
//                     When unsuccessful NoVN is returned.
//
ValueNum ValueNumStore::EvalUsingMathIdentity(var_types typ, VNFunc func, ValueNum arg0VN, ValueNum arg1VN)
{
    ValueNum resultVN = NoVN; // set default result to unsuccessful

    if (typ == TYP_BYREF) // We don't want/need to optimize a zero byref
    {
        return resultVN; // return the unsuccessful value
    }

    // Narrow "(long)x <cmp> (long)y" to an int comparison when both operands are just
    // sign-extended ints; only TYP_INT comparisons feed assertion prop / bounds checks.
    if (VNFuncIsComparison(func) && (TypeOfVN(arg0VN) == TYP_LONG) && (TypeOfVN(arg1VN) == TYP_LONG))
    {
        ValueNum newArg0VN = VNIgnoreIntToLongCast(arg0VN);
        ValueNum newArg1VN = VNIgnoreIntToLongCast(arg1VN);
        if ((TypeOfVN(newArg0VN) == TYP_INT) && (TypeOfVN(newArg1VN) == TYP_INT))
        {
            return VNForFunc(TYP_INT, func, newArg0VN, newArg1VN);
        }
    }

    ValueNum cnsVN = NoVN;
    ValueNum opVN  = NoVN;

    if (IsVNConstant(arg0VN))
    {
        cnsVN = arg0VN;
        opVN  = arg1VN;
    }
    else if (IsVNConstant(arg1VN))
    {
        cnsVN = arg1VN;
        opVN  = arg0VN;
    }

    // (x + c1) ==/!= c2 => x ==/!= (c2 - c1)
    // (x - c1) ==/!= c2 => x ==/!= (c2 + c1)
    // (x ^ c1) ==/!= c2 => x ==/!= (c2 ^ c1)
    // (-x)     ==/!= c2 => x ==/!= -c2
    // (~x)     ==/!= c2 => x ==/!= ~c2
    if (((func == VNF_EQ) || (func == VNF_NE)) && (cnsVN != NoVN))
    {
        var_types opTyp = TypeOfVN(opVN);
        int64_t   c2;
        if (((opTyp == TYP_INT) || (opTyp == TYP_LONG)) && (TypeOfVN(cnsVN) == opTyp) &&
            IsVNIntegralConstant(cnsVN, &c2))
        {
            auto makeCns = [=](uint64_t value) -> ValueNum {
                return (opTyp == TYP_INT) ? VNForIntCon(static_cast<int32_t>(value))
                                          : VNForLongCon(static_cast<int64_t>(value));
            };

            ValueNum  x;
            int64_t   c1;
            VNFuncApp opApp;
            if (IsVNBinFuncWithConst(opVN, VNF_ADD, &x, &c1) && (TypeOfVN(x) == opTyp) && !IsVNConstant(x))
            {
                return VNForFunc(typ, func, x, makeCns((uint64_t)c2 - (uint64_t)c1));
            }
            if (IsVNBinFuncWithConst(opVN, VNF_SUB, &x, &c1) && (TypeOfVN(x) == opTyp) && !IsVNConstant(x))
            {
                return VNForFunc(typ, func, x, makeCns((uint64_t)c2 + (uint64_t)c1));
            }
            if (IsVNBinFuncWithConst(opVN, VNF_XOR, &x, &c1) && (TypeOfVN(x) == opTyp) && !IsVNConstant(x))
            {
                return VNForFunc(typ, func, x, makeCns((uint64_t)(c2 ^ c1)));
            }
            if (GetVNFunc(opVN, &opApp) && opApp.FuncIs(VNF_NEG, VNF_NOT) && (TypeOfVN(opApp.GetArg(0)) == opTyp))
            {
                uint64_t newCns = opApp.FuncIs(VNF_NEG) ? (0 - (uint64_t)c2) : ~(uint64_t)c2;
                return VNForFunc(typ, func, opApp.GetArg(0), makeCns(newCns));
            }
        }
    }

    auto identityForAddition = [=](bool ovf) -> ValueNum {
        ValueNum ZeroVN = VNZeroForType(typ);

        if (!varTypeIsFloating(typ))
        {
            // Handle `0 + x == x` and `x + 0 == x`
            if (cnsVN == ZeroVN)
            {
                return opVN;
            }

            if (!ovf)
            {
                // (a - x) + x == a   and   x + (a - x) == a
                // (x - a) + a == x   and   a + (x - a) == x
                //
                // Since ADD is commutative, the args have already been canonicalized,
                // but we don't know which side is the SUB. Check both arrangements.
                for (int i = 0; i < 2; i++)
                {
                    ValueNum subVN   = (i == 0) ? arg0VN : arg1VN;
                    ValueNum otherVN = (i == 0) ? arg1VN : arg0VN;
                    ValueNum subOp0, subOp1;
                    if (IsVNBinFunc(subVN, VNF_SUB, &subOp0, &subOp1) && (subOp1 == otherVN))
                    {
                        return subOp0;
                    }
                }

                // x + (-y) == x - y   and   (-y) + x == x - y
                for (int i = 0; i < 2; i++)
                {
                    ValueNum  negVN   = (i == 0) ? arg1VN : arg0VN;
                    ValueNum  otherVN = (i == 0) ? arg0VN : arg1VN;
                    VNFuncApp negApp;
                    if (GetVNFunc(negVN, &negApp) && negApp.FuncIs(VNF_NEG) && (TypeOfVN(negApp.GetArg(0)) == typ))
                    {
                        return VNForFunc(typ, VNF_SUB, otherVN, negApp.GetArg(0));
                    }
                }
            }
        }
        else if (cnsVN == NoVN)
        {
            return NoVN;
        }
        else
        {
            double val;

            if (typ == TYP_FLOAT)
            {
                val = GetConstantSingle(cnsVN);
            }
            else
            {
                assert(typ == TYP_DOUBLE);
                val = GetConstantDouble(cnsVN);
            }

            // Handle `x + NaN == NaN` and `NaN + x == NaN`
            // This is safe for all floats since we do not fault for sNaN

            if (FloatingPointUtils::isNaN(val))
            {
                return cnsVN;
            }

            // Handle `x + -0 == x` and `-0 + x == x`

            if (FloatingPointUtils::isNegativeZero(val))
            {
                return opVN;
            }

            // We cannot handle `x + 0 == x` or `0 + x == x` since `-0 + 0 == 0`
        }
        return NoVN;
    };

    auto identityForSubtraction = [=](bool ovf) -> ValueNum {
        ValueNum ZeroVN = VNZeroForType(typ);

        if (!varTypeIsFloating(typ))
        {
            // Handle `x - 0 == x`
            if (arg1VN == ZeroVN)
            {
                return arg0VN;
            }

            // Handle `x - x == 0`
            if (arg0VN == arg1VN)
            {
                return ZeroVN;
            }

            if (!ovf)
            {
                // x - (x + a) == -a
                // x - (a + x) == -a
                ValueNum arg1Op1;
                ValueNum arg1Op2;
                if (IsVNBinFunc(arg1VN, VNF_ADD, &arg1Op1, &arg1Op2))
                {
                    if (arg1Op1 == arg0VN)
                    {
                        return VNForFunc(typ, VNF_NEG, arg1Op2);
                    }
                    if (arg1Op2 == arg0VN)
                    {
                        return VNForFunc(typ, VNF_NEG, arg1Op1);
                    }
                }

                // a - (a - x) == x
                if (IsVNBinFunc(arg1VN, VNF_SUB, &arg1Op1, &arg1Op2))
                {
                    if (arg1Op1 == arg0VN)
                    {
                        return arg1Op2;
                    }
                }

                // x - (-y) == x + y
                VNFuncApp negApp;
                if (GetVNFunc(arg1VN, &negApp) && negApp.FuncIs(VNF_NEG) && (TypeOfVN(negApp.GetArg(0)) == typ))
                {
                    return VNForFunc(typ, VNF_ADD, arg0VN, negApp.GetArg(0));
                }

                // (x + a) - x == a
                // (a + x) - x == a
                ValueNum addOps[2];
                if (IsVNBinFunc(arg0VN, VNF_ADD, &addOps[0], &addOps[1]))
                {
                    if (addOps[0] == arg1VN)
                        return addOps[1];
                    if (addOps[1] == arg1VN)
                        return addOps[0];

                    // (x + a) - (x + b) == a - b
                    // (a + x) - (x + b) == a - b
                    // (x + a) - (b + x) == a - b
                    // (a + x) - (b + x) == a - b
                    ValueNum add2Ops[2];
                    if (IsVNBinFunc(arg1VN, VNF_ADD, &add2Ops[0], &add2Ops[1]))
                    {
                        for (int a = 0; a < 2; a++)
                        {
                            for (int b = 0; b < 2; b++)
                            {
                                if (addOps[a] == add2Ops[b])
                                {
                                    return VNForFunc(typ, VNF_SUB, addOps[1 - a], add2Ops[1 - b]);
                                }
                            }
                        }
                    }
                }
            }
        }
        else if (cnsVN == NoVN)
        {
            return NoVN;
        }
        else
        {
            double val;

            if (typ == TYP_FLOAT)
            {
                val = GetConstantSingle(cnsVN);
            }
            else
            {
                assert(typ == TYP_DOUBLE);
                val = GetConstantDouble(cnsVN);
            }

            // Handle `x - NaN == NaN` and `NaN - x == NaN`
            // This is safe for all floats since we do not fault for sNaN

            if (FloatingPointUtils::isNaN(val))
            {
                return cnsVN;
            }

            // Handle `x - 0 == x`

            if ((cnsVN == arg1VN) && FloatingPointUtils::isPositiveZero(val))
            {
                return opVN;
            }

            // We cannot handle `x - -0 == x` since `-0 - -0 == 0`
            // We cannot handle `x - x == 0` since `NaN - NaN == NaN`
            // We cannot handle other scenarios since floating-point rounds after each operation
        }
        return NoVN;
    };

    auto identityForMultiplication = [=]() -> ValueNum {
        ValueNum ZeroVN = VNZeroForType(typ);

        // Handle `x * 1 == x` and `1 * x == x`
        // This is safe for all floats since we do not fault for sNaN

        if (cnsVN == VNOneForType(typ))
        {
            return opVN;
        }

        if (!varTypeIsFloating(typ))
        {
            // Handle `0 * x == 0` and `x * 0 == 0`
            if (cnsVN == ZeroVN)
            {
                return ZeroVN;
            }
        }
        else if (cnsVN == NoVN)
        {
            return NoVN;
        }
        else
        {
            double val;

            if (typ == TYP_FLOAT)
            {
                val = GetConstantSingle(cnsVN);
            }
            else
            {
                assert(typ == TYP_DOUBLE);
                val = GetConstantDouble(cnsVN);
            }

            // Handle `x * NaN == NaN` and `NaN * x == NaN`
            // This is safe for all floats since we do not fault for sNaN

            if (FloatingPointUtils::isNaN(val))
            {
                return cnsVN;
            }

            // We cannot handle `x *  0 ==  0` or ` 0 * x ==  0` since `-0 *  0 == -0`
            // We cannot handle `x * -0 == -0` or `-0 * x == -0` since `-0 * -0 ==  0`
        }
        return NoVN;
    };

    // We have ways of evaluating some binary functions.
    if (func < VNF_Boundary)
    {
        switch (genTreeOps(func))
        {
            case GT_ADD:
            {
                resultVN = identityForAddition(/* ovf */ false);
                break;
            }

            case GT_SUB:
            {
                resultVN = identityForSubtraction(/* ovf */ false);
                break;
            }

            case GT_MUL:
            {
                resultVN = identityForMultiplication();
                break;
            }

            case GT_DIV:
            case GT_UDIV:
            {
                // Handle `x / 1 == x`
                // This is safe for all floats since we do not fault for sNaN

                if (arg1VN == VNOneForType(typ))
                {
                    resultVN = arg0VN;
                }

                if (cnsVN == NoVN)
                {
                    break;
                }
                else if (varTypeIsFloating(typ))
                {
                    double val;

                    if (typ == TYP_FLOAT)
                    {
                        val = GetConstantSingle(cnsVN);
                    }
                    else
                    {
                        assert(typ == TYP_DOUBLE);
                        val = GetConstantDouble(cnsVN);
                    }

                    // Handle `x / NaN == NaN` and `NaN / x == NaN`
                    // This is safe for all floats since we do not fault for sNaN

                    if (FloatingPointUtils::isNaN(val))
                    {
                        return cnsVN;
                    }
                }
                break;
            }

            case GT_OR:
            {
                ValueNum ZeroVN = VNZeroForType(typ);

                // Handle `0 | x == x` and `x | 0 == x`
                if (cnsVN == ZeroVN)
                {
                    resultVN = opVN;
                    break;
                }

                // Handle `x | AllBitsSet == AllBitsSet` and `AllBitsSet | x == AllBitsSet`
                if (cnsVN == VNAllBitsForType(typ, 1))
                {
                    resultVN = cnsVN;
                    break;
                }

                // Handle `x | x == x`
                if (arg0VN == arg1VN)
                {
                    resultVN = arg0VN;
                    break;
                }

                // x | ~x == ~0
                //
                // Skip when x is a relop: relops have boolean 0/1 values, so the
                // result should be 1, not AllBitsSet. The relop-combination table
                // below handles `relop | Reverse(relop)` and yields VNOneForType.
                //
                VNFuncApp  arg0Check;
                const bool arg0IsRelop = GetVNFunc(arg0VN, &arg0Check) && VNFuncIsComparison(arg0Check.GetFunc());
                if (!arg0IsRelop)
                {
                    ValueNum arg0VNnot = VNForFunc(typ, VNF_NOT, arg0VN);
                    if (arg0VNnot == arg1VN)
                    {
                        resultVN = VNAllBitsForType(typ, 1);
                        break;
                    }
                }

                // relop1(x,y) | relop2(x,y) ==> relop3(x,y) or 0/1
                //
                // eg
                // LE(x,y) | NE(x,y) ==> NE(x,y)
                // LE(x,y) | GT(x,y) ==> 1
                //
                // for integral comparisons
                //
                VNFuncApp arg0FN;
                if (GetVNFunc(arg0VN, &arg0FN) && VNFuncIsComparison(arg0FN.GetFunc()) &&
                    !varTypeIsFloating(TypeOfVN(arg0FN.GetArg(0))))
                {
                    VNFuncApp arg1FN;
                    if (GetVNFunc(arg1VN, &arg1FN) && VNFuncIsComparison(arg1FN.GetFunc()))
                    {
                        if ((arg0FN.GetArg(0) == arg1FN.GetArg(0)) && (arg0FN.GetArg(1) == arg1FN.GetArg(1)))
                        {
                            for (const RelatedRelopEntry& entry : s_relatedRelopTable_OR)
                            {
                                if (((entry.relop0 == arg0FN.GetFunc()) && (entry.relop1 == arg1FN.GetFunc())) ||
                                    ((entry.relop0 == arg1FN.GetFunc()) && (entry.relop1 == arg0FN.GetFunc())))
                                {
                                    if (entry.constantValue == 1)
                                    {
                                        resultVN = VNOneForType(typ);
                                    }
                                    else if (entry.constantValue == 0)
                                    {
                                        resultVN = VNZeroForType(typ);
                                    }
                                    else
                                    {
                                        resultVN = VNForFunc(typ, entry.jointRelop, arg0FN.GetArg(0), arg0FN.GetArg(1));
                                    }
                                    break;
                                }
                            }
                        }
                    }
                }

                break;
            }

            case GT_XOR:
            {
                ValueNum ZeroVN = VNZeroForType(typ);

                // Handle `0 ^ x == x` and `x ^ 0 == x`
                if (cnsVN == ZeroVN)
                {
                    resultVN = opVN;
                    break;
                }

                // Handle `x ^ x == 0`
                if (arg0VN == arg1VN)
                {
                    resultVN = ZeroVN;
                }
                break;
            }

            case GT_AND:
            {
                ValueNum ZeroVN = VNZeroForType(typ);

                // Handle `x & 0 == 0` and `0 & x == 0`
                if (cnsVN == ZeroVN)
                {
                    resultVN = ZeroVN;
                    break;
                }

                // Handle `x & AllBitsSet == x` and `AllBitsSet & x == x`
                if (cnsVN == VNAllBitsForType(typ, 1))
                {
                    resultVN = opVN;
                    break;
                }

                // Handle `x & x == x`
                if (arg0VN == arg1VN)
                {
                    resultVN = arg0VN;
                    break;
                }

                // x & ~x == 0
                ValueNum arg0VNnot = VNForFunc(typ, VNF_NOT, arg0VN);
                if (arg0VNnot == arg1VN)
                {
                    resultVN = ZeroVN;
                    break;
                }

                // relop1(x,y) & relop2(x,y) ==> relop3(x,y) or 0/1
                //
                // eg
                // LE(x,y) & NE(x,y) ==> LT(x,y)
                // LE(x,y) & GT(x,y) ==> 0
                //
                // for integral comparisons
                //
                VNFuncApp arg0FN;
                if (GetVNFunc(arg0VN, &arg0FN) && VNFuncIsComparison(arg0FN.GetFunc()) &&
                    !varTypeIsFloating(TypeOfVN(arg0FN.GetArg(0))))
                {
                    VNFuncApp arg1FN;
                    if (GetVNFunc(arg1VN, &arg1FN) && VNFuncIsComparison(arg1FN.GetFunc()))
                    {
                        if ((arg0FN.GetArg(0) == arg1FN.GetArg(0)) && (arg0FN.GetArg(1) == arg1FN.GetArg(1)))
                        {
                            for (const RelatedRelopEntry& entry : s_relatedRelopTable_AND)
                            {
                                if (((entry.relop0 == arg0FN.GetFunc()) && (entry.relop1 == arg1FN.GetFunc())) ||
                                    ((entry.relop0 == arg1FN.GetFunc()) && (entry.relop1 == arg0FN.GetFunc())))
                                {
                                    if (entry.constantValue == 1)
                                    {
                                        resultVN = VNOneForType(typ);
                                    }
                                    else if (entry.constantValue == 0)
                                    {
                                        resultVN = VNZeroForType(typ);
                                    }
                                    else
                                    {
                                        resultVN = VNForFunc(typ, entry.jointRelop, arg0FN.GetArg(0), arg0FN.GetArg(1));
                                    }
                                    break;
                                }
                            }
                        }
                    }
                }

                break;
            }

            case GT_LSH:
            case GT_RSH:
            case GT_RSZ:
            case GT_ROL:
            case GT_ROR:
            {
                ValueNum ZeroVN = VNZeroForType(typ);

                // Handle `x << 0 == x`, `x >> 0 == x`, `x rol 0 == x`, and `x ror 0 == x`
                if (arg1VN == ZeroVN)
                {
                    resultVN = arg0VN;
                    break;
                }

                // Handle `0 << x == 0`, `0 >> x == 0`, `0 rol x == 0`, and `0 ror x == 0`
                if (arg0VN == ZeroVN)
                {
                    resultVN = ZeroVN;
                }
                break;
            }

            case GT_EQ:
            {
                ValueNum ZeroVN = VNZeroForType(typ);

                // Handle `(null == non-null) == false` and  `(non-null == null) == false`
                if ((cnsVN == VNForNull()) && IsKnownNonNull(opVN))
                {
                    resultVN = VNZeroForType(typ);
                    break;
                }

                if (IsVNRelop(opVN))
                {
                    // Handle `(relop == 1) == relop` and  `(1 == relop) == relop`
                    if (cnsVN == VNOneForType(typ))
                    {
                        resultVN = opVN;
                        break;
                    }

                    // Handle `(relop == 0) == !relop` and `(0 == relop) == !relop`
                    if (cnsVN == ZeroVN)
                    {
                        ValueNum revVN = GetRelatedRelop(opVN, VN_RELATION_KIND::VRK_Reverse);
                        if (revVN != NoVN)
                        {
                            resultVN = revVN;
                            break;
                        }
                    }
                }

                // (x == x) == true (integer only)
                FALLTHROUGH;
            }

            case GT_GE:
            case GT_LE:
            {
                ValueNum  ZeroVN = VNZeroForType(typ);
                var_types opTyp  = TypeOfVN(arg0VN);

                if (varTypeIsFloating(opTyp))
                {
                    if (cnsVN == NoVN)
                    {
                        break;
                    }

                    double val;

                    if (opTyp == TYP_FLOAT)
                    {
                        val = GetConstantSingle(cnsVN);
                    }
                    else
                    {
                        assert(opTyp == TYP_DOUBLE);
                        val = GetConstantDouble(cnsVN);
                    }

                    if (FloatingPointUtils::isNaN(val))
                    {
                        // Comparison with NaN is always false
                        resultVN = ZeroVN;
                    }
                    break;
                }

                // The remaining only apply to integers
                assert(varTypeIsIntegralOrI(TypeOfVN(arg0VN)));

                // Handle (x == x) == true
                if (arg0VN == arg1VN)
                {
                    resultVN = VNOneForType(typ);
                    break;
                }

                if (genTreeOps(func) == GT_GE)
                {
                    // (never negative) >= 0 == true
                    if ((arg1VN == VNZeroForType(TypeOfVN(arg1VN))) && IsVNNeverNegative(arg0VN))
                    {
                        resultVN = VNOneForType(typ);
                    }
                }
                else if (genTreeOps(func) == GT_LE)
                {
                    // 0 <= (never negative) == true
                    if ((arg0VN == VNZeroForType(TypeOfVN(arg0VN))) && IsVNNeverNegative(arg1VN))
                    {
                        resultVN = VNOneForType(typ);
                    }
                }
                break;
            }

            case GT_NE:
            {
                ValueNum ZeroVN = VNZeroForType(typ);

                // Handle `(relop != 0) == relop` and `(0 != relop) == relop`
                if (IsVNRelop(opVN))
                {
                    if (cnsVN == ZeroVN)
                    {
                        resultVN = opVN;
                        break;
                    }

                    // Handle `(relop != 1) == !relop` and `(1 != relop) == !relop`
                    if (cnsVN == VNOneForType(typ))
                    {
                        ValueNum revVN = GetRelatedRelop(opVN, VN_RELATION_KIND::VRK_Reverse);
                        if (revVN != NoVN)
                        {
                            resultVN = revVN;
                            break;
                        }
                    }
                }

                var_types opTyp = TypeOfVN(arg0VN);

                if (varTypeIsFloating(opTyp))
                {
                    if (cnsVN == NoVN)
                    {
                        break;
                    }

                    double val;

                    if (opTyp == TYP_FLOAT)
                    {
                        val = GetConstantSingle(cnsVN);
                    }
                    else
                    {
                        assert(opTyp == TYP_DOUBLE);
                        val = GetConstantDouble(cnsVN);
                    }

                    if (FloatingPointUtils::isNaN(val))
                    {
                        // Comparison with NaN is always true
                        resultVN = VNOneForType(typ);
                    }
                    break;
                }

                // The remaining only apply to integers
                assert(varTypeIsIntegralOrI(TypeOfVN(arg0VN)));

                // Handle `(null != non-null) == true` and `(non-null != null) == true`
                if ((cnsVN == VNForNull()) && IsKnownNonNull(opVN))
                {
                    resultVN = VNOneForType(typ);
                    break;
                }

                // Handle `(x != x) == false`
                if (arg0VN == arg1VN)
                {
                    resultVN = VNZeroForType(typ);
                    break;
                }
                break;
            }

            case GT_GT:
            case GT_LT:
            {
                ValueNum ZeroVN = VNZeroForType(typ);

                // Handle `(x > x) == false` and `x < x == false`
                if (arg0VN == arg1VN)
                {
                    resultVN = ZeroVN;
                }

                var_types opTyp = TypeOfVN(arg0VN);

                if (varTypeIsFloating(opTyp))
                {
                    if (cnsVN == NoVN)
                    {
                        break;
                    }

                    double val;

                    if (opTyp == TYP_FLOAT)
                    {
                        val = GetConstantSingle(cnsVN);
                    }
                    else
                    {
                        assert(opTyp == TYP_DOUBLE);
                        val = GetConstantDouble(cnsVN);
                    }

                    if (FloatingPointUtils::isNaN(val))
                    {
                        // Comparison with NaN is always false
                        resultVN = ZeroVN;
                    }
                    break;
                }

                // The remaining only apply to integers
                assert(varTypeIsIntegralOrI(TypeOfVN(arg0VN)));

                if (genTreeOps(func) == GT_LT)
                {
                    // (never negative) < 0 == false
                    if ((arg1VN == VNZeroForType(TypeOfVN(arg1VN))) && IsVNNeverNegative(arg0VN))
                    {
                        resultVN = ZeroVN;
                    }
                }
                else if (genTreeOps(func) == GT_GT)
                {
                    // 0 > (never negative) == false
                    if ((arg0VN == VNZeroForType(TypeOfVN(arg0VN))) && IsVNNeverNegative(arg1VN))
                    {
                        resultVN = ZeroVN;
                    }
                }
                break;
            }

            default:
                break;
        }
    }
    else // must be a VNF_ function
    {
        switch (func)
        {
            case VNF_ADD_OVF:
            case VNF_ADD_UN_OVF:
            {
                resultVN = identityForAddition(/* ovf */ true);
                break;
            }

            case VNF_SUB_OVF:
            case VNF_SUB_UN_OVF:
            {
                resultVN = identityForSubtraction(/* ovf */ true);
                break;
            }

            case VNF_MUL_OVF:
            case VNF_MUL_UN_OVF:
            {
                resultVN = identityForMultiplication();
                break;
            }

            case VNF_Cast:
            {
                var_types castToType;
                bool      srcIsUnsigned;
                GetCastOperFromVN(arg1VN, &castToType, &srcIsUnsigned);
                var_types srcType = TypeOfVN(arg0VN);
                if (!varTypeIsIntegral(castToType) || ((srcType != TYP_INT) && (srcType != TYP_LONG)))
                {
                    break;
                }

                // Same-size cast is a no-op
                if ((genActualType(castToType) == srcType) && (genTypeSize(castToType) == genTypeSize(srcType)))
                {
                    resultVN = arg0VN;
                    break;
                }

                ValueNum innerSrc, innerCastVN;
                if (!IsVNBinFunc(arg0VN, VNF_Cast, &innerSrc, &innerCastVN))
                {
                    break;
                }

                var_types innerTo;
                bool      innerUns;
                GetCastOperFromVN(innerCastVN, &innerTo, &innerUns);
                var_types innerSrcType = TypeOfVN(innerSrc);
                if (!varTypeIsIntegral(innerTo) || ((innerSrcType != TYP_INT) && (innerSrcType != TYP_LONG)))
                {
                    break;
                }

                unsigned outerSize = genTypeSize(castToType);
                unsigned innerSize = genTypeSize(innerTo);

                // Inner value already fits into the outer type's range
                bool innerFitsOuter =
                    (innerTo == castToType) || (varTypeIsUnsigned(innerTo) && (outerSize > innerSize)) ||
                    (!varTypeIsUnsigned(innerTo) && !varTypeIsUnsigned(castToType) && (outerSize >= innerSize));
                if (varTypeIsSmall(innerTo) && (genActualType(castToType) == TYP_INT) && innerFitsOuter)
                {
                    resultVN = arg0VN;
                    break;
                }

                // Outer cast only observes bits that the inner cast preserves from its source.
                // The new cast never widens, so the "srcIsUnsigned" flags don't matter.
                if ((outerSize <= innerSize) && (outerSize <= genTypeSize(innerSrcType)))
                {
                    resultVN = VNForFunc(typ, VNF_Cast, innerSrc, VNForCastOper(castToType, false));
                }
                break;
            }

            case VNF_LT_UN:
            {
                // Handle `(x < 0) == false` and `(x < x) == false`
                std::swap(arg0VN, arg1VN);
                FALLTHROUGH;
            }

            case VNF_GT_UN:
            {
                ValueNum ZeroVN = VNZeroForType(typ);

                // Handle `(0 > x) == false` and `(x > x) == false`

                var_types opTyp = TypeOfVN(arg0VN);

                if (varTypeIsFloating(opTyp))
                {
                    if (cnsVN == NoVN)
                    {
                        break;
                    }

                    double val;

                    if (opTyp == TYP_FLOAT)
                    {
                        val = GetConstantSingle(cnsVN);
                    }
                    else
                    {
                        assert(opTyp == TYP_DOUBLE);
                        val = GetConstantDouble(cnsVN);
                    }

                    if (FloatingPointUtils::isNaN(val))
                    {
                        // Unordered comparison with NaN is always true
                        resultVN = VNOneForType(typ);
                    }
                    break;
                }

                assert(varTypeIsIntegralOrI(TypeOfVN(arg0VN)));

                if (((arg0VN == VNZeroForType(TypeOfVN(arg0VN))) || (arg0VN == arg1VN)))
                {
                    resultVN = ZeroVN;
                }

                // Convert to a signed comparison if both operands are never negative
                if (IsVNNeverNegative(arg0VN) && IsVNNeverNegative(arg1VN))
                {
                    resultVN = VNForFunc(typ, VNF_GT, arg0VN, arg1VN);
                    break;
                }

                break;
            }

            case VNF_GE_UN:
            {
                // Handle `(x >= 0) == true` and `(x >= x) == true`
                std::swap(arg0VN, arg1VN);
                FALLTHROUGH;
            }

            case VNF_LE_UN:
            {
                // Handle `(0 <= x) == true` and `(x <= x) == true`

                if (arg0VN == arg1VN)
                {
                    // This is safe for floating-point since unordered comparison with NaN is always true
                    resultVN = VNOneForType(typ);
                    break;
                }

                if (varTypeIsIntegralOrI(TypeOfVN(arg0VN)) && (arg0VN == VNZeroForType(TypeOfVN(arg0VN))))
                {
                    resultVN = VNOneForType(typ);
                    break;
                }

                // Convert to a signed comparison if both operands are never negative
                if (IsVNNeverNegative(arg0VN) && IsVNNeverNegative(arg1VN))
                {
                    resultVN = VNForFunc(typ, VNF_LE, arg0VN, arg1VN);
                    break;
                }

                break;
            }

            default:
                break;
        }
    }
    return resultVN;
}

//------------------------------------------------------------------------
// VNForExpr: Opaque value number that is equivalent to itself but unique
//    from all other value numbers.
//
// Arguments:
//    block - BasicBlock where the expression that produces this value occurs.
//            May be nullptr to force conservative "could be anywhere" interpretation.
//     type - Type of the expression in the IR
//
// Return Value:
//    A new value number distinct from any previously generated, that compares as equal
//    to itself, but not any other value number, and is annotated with the given
//    type and block.
//
ValueNum ValueNumStore::VNForExpr(BasicBlock* block, var_types type)
{
    unsigned loopIndex = ValueNumStore::UnknownLoop;
    if (block != nullptr)
    {
        FlowGraphNaturalLoop* loop = m_compiler->m_blockToLoop->GetLoop(block);
        loopIndex                  = loop == nullptr ? ValueNumStore::NoLoop : loop->GetIndex();
    }

    // VNForFunc(typ, func, vn) but bypasses looking in the cache
    //
    Chunk* const          c                 = GetAllocChunk(type, CEA_Func1);
    unsigned const        offsetWithinChunk = c->AllocVN();
    VNDefFuncAppFlexible* fapp              = c->PointerToFuncApp(offsetWithinChunk, 1);
    fapp->m_func                            = VNF_MemOpaque;
    fapp->m_args[0]                         = loopIndex;

    ValueNum resultVN = c->m_baseVN + offsetWithinChunk;
    return resultVN;
}

//------------------------------------------------------------------------
// VNPairForExpr - Create a "new, unique" pair of value numbers.
//
// "VNForExpr" equivalent for "ValueNumPair"s.
//
ValueNumPair ValueNumStore::VNPairForExpr(BasicBlock* block, var_types type)
{
    ValueNum     uniqVN = VNForExpr(block, type);
    ValueNumPair uniqVNP(uniqVN, uniqVN);

    return uniqVNP;
}

//------------------------------------------------------------------------
// VNForLoad: Get the VN for a load from a location (physical map).
//
// Arguments:
//    vnk           - The kind of VN to select (see "VNForMapSelectWork" notes)
//    locationValue - (VN of) the value location has
//    locationSize  - Size of the location
//    loadType      - Type being loaded
//    offset        - In-location offset being loaded from
//    loadSize      - Number of bytes being loaded
//
// Return Value:
//    Value number representing "locationValue[offset:offset + loadSize - 1]",
//    normalized to the same actual type as "loadType". Handles out-of-bounds
//    loads by returning a "new, unique" VN.
//
ValueNum ValueNumStore::VNForLoad(ValueNumKind vnk,
                                  ValueNum     locationValue,
                                  ValueSize    locationSize,
                                  var_types    loadType,
                                  ssize_t      offset,
                                  ValueSize    loadSize)
{
    unsigned loadOffset = static_cast<unsigned>(offset);

    ValueNum loadValue;
    if (LoadStoreIsEntire(locationSize, loadOffset, loadSize))
    {
        loadValue = locationValue;
    }
    else if (locationSize.IsExact() && loadSize.IsExact())
    {
        assert(!loadSize.IsNull() && !locationSize.IsNull());
        unsigned loadExactSize = loadSize.GetExact();

        if ((offset < 0) || (locationSize.GetExact() < (loadOffset + loadExactSize)))
        {
            JITDUMP("    *** VNForLoad: out-of-bounds load!\n");
            return VNForExpr(m_compiler->compCurBB, loadType);
        }

        JITDUMP("  VNForLoad:\n");
        loadValue = VNForMapPhysicalSelect(vnk, loadType, locationValue, loadOffset, loadExactSize);
    }
    else
    {
        // TODO-SVE: This is conservative, we may be able to select better value numbers for loads
        // that we can prove are within the bounds of the minimum size of a vector/mask.
        JITDUMP("    *** VNForLoad: out-of-bounds load, due to unknown load size\n");
        return VNForExpr(m_compiler->compCurBB, loadType);
    }

    // Unlike with stores, loads we always normalize (to have the property that the tree's type
    // is the same as its VN's).
    loadValue = VNForLoadStoreBitCast(loadValue, loadType, loadSize);

    assert(genActualType(TypeOfVN(loadValue)) == genActualType(loadType));

    return loadValue;
}

//------------------------------------------------------------------------
// VNPairForLoad: VNForLoad applied to a ValueNumPair.
//
ValueNumPair ValueNumStore::VNPairForLoad(
    ValueNumPair locationValue, ValueSize locationSize, var_types loadType, ssize_t offset, ValueSize loadSize)
{
    ValueNum liberalVN = VNForLoad(VNK_Liberal, locationValue.GetLiberal(), locationSize, loadType, offset, loadSize);
    ValueNum conservVN =
        VNForLoad(VNK_Conservative, locationValue.GetConservative(), locationSize, loadType, offset, loadSize);

    return ValueNumPair(liberalVN, conservVN);
}

//------------------------------------------------------------------------
// VNForStore: Get the VN for a store to a location (physical map).
//
// Arguments:
//    locationValue - (VN of) the value location had before the store
//    locationSize  - Size of the location
//    offset        - In-location offset being stored to
//    storeSize     - Number of bytes being stored
//    value         - (VN of) the value being stored
//
// Return Value:
//    Value number for "locationValue" with "storeSize" bytes starting at
//    "offset" set to "value". "NoVN" in case of an out-of-bounds store
//    (the caller is expected to explicitly handle that).
//
// Notes:
//    Does not handle "entire" (whole/identity) stores.
//
ValueNum ValueNumStore::VNForStore(
    ValueNum locationValue, ValueSize locationSize, ssize_t offset, ValueSize storeSize, ValueNum value)
{
    // The caller is expected to handle identity stores, applying the appropriate normalization policy.
    assert(!LoadStoreIsEntire(locationSize, offset, storeSize));

    if (!locationSize.IsExact() || !storeSize.IsExact())
    {
        // TODO-SVE: This is conservative, we may be able to select better value numbers for stores
        // that we can prove are within the bounds of the minimum size of a vector/mask.
        JITDUMP("    *** VNForStore: location or store size is unknown\n");
        return NoVN;
    }

    assert(storeSize.GetExact() > 0);
    unsigned exactLocationSize = locationSize.GetExact();
    unsigned exactStoreSize    = storeSize.GetExact();
    unsigned storeOffset       = static_cast<unsigned>(offset);

    if ((offset < 0) || (exactLocationSize < (storeOffset + exactStoreSize)))
    {
        JITDUMP("    *** VNForStore: out-of-bounds store -- location size is %u, offset is %zd, store size is %u\n",
                exactLocationSize, offset, exactStoreSize);
        // Some callers will need to invalidate parenting maps, so force explicit
        // handling of this case instead of returning a "new, unique" VN.
        return NoVN;
    }

    JITDUMP("  VNForStore:\n");
    return VNForMapPhysicalStore(locationValue, storeOffset, exactStoreSize, value);
}

//------------------------------------------------------------------------
// VNPairForStore: VNForStore applied to a ValueNumPair.
//
ValueNumPair ValueNumStore::VNPairForStore(
    ValueNumPair locationValue, ValueSize locationSize, ssize_t offset, ValueSize storeSize, ValueNumPair value)
{
    ValueNum liberalVN = VNForStore(locationValue.GetLiberal(), locationSize, offset, storeSize, value.GetLiberal());
    ValueNum conservVN;
    if (locationValue.BothEqual() && value.BothEqual())
    {
        conservVN = liberalVN;
    }
    else
    {
        conservVN =
            VNForStore(locationValue.GetConservative(), locationSize, offset, storeSize, value.GetConservative());
    }

    return ValueNumPair(liberalVN, conservVN);
}

//------------------------------------------------------------------------
// VNForLoadStoreBitCast: Normalize a value number to the desired type.
//
// Arguments:
//    value   - (VN of) the value needed normalization
//    indType - The type to normalize to
//    indSize - The size of "indType" and "value" (relevant for structs)
//
// Return Value:
//    Value number the logical "BitCast<indType>(value)".
//
// Notes:
//    As far as the physical maps are concerned, all values with the same
//    size "are equal". However, both IR and the rest of VN do distinguish
//    between "4 bytes of TYP_INT" and "4 bytes of TYP_FLOAT". This method
//    is called in cases where that gap needs to be bridged and the value
//    "normalized" to the appropriate type. Notably, this normalization is
//    only performed for primitives -- TYP_STRUCTs of different handles but
//    same size are treated as equal (intentionally so -- this is good from
//    CQ, TP and simplicity standpoints).
//
ValueNum ValueNumStore::VNForLoadStoreBitCast(ValueNum value, var_types indType, ValueSize indSize)
{
    var_types typeOfValue = TypeOfVN(value);

    if (typeOfValue != indType)
    {
        assert((typeOfValue == TYP_STRUCT) || (indType == TYP_STRUCT) ||
               (indSize.IsExact() && (genTypeSize(indType) == indSize.GetExact())));

        value = VNForBitCast(value, indType, indSize);

        JITDUMP("    VNForLoadStoreBitcast returns ");
        JITDUMPEXEC(m_compiler->vnPrint(value, 1));
        JITDUMP("\n");
    }

    assert(genActualType(TypeOfVN(value)) == genActualType(indType));

    return value;
}

//------------------------------------------------------------------------
// VNPairForLoadStoreBitCast: VNForLoadStoreBitCast applied to a ValueNumPair.
//
ValueNumPair ValueNumStore::VNPairForLoadStoreBitCast(ValueNumPair value, var_types indType, ValueSize indSize)
{
    ValueNum liberalVN = VNForLoadStoreBitCast(value.GetLiberal(), indType, indSize);
    ValueNum conservVN;
    if (value.BothEqual())
    {
        conservVN = liberalVN;
    }
    else
    {
        conservVN = VNForLoadStoreBitCast(value.GetConservative(), indType, indSize);
    }

    return ValueNumPair(liberalVN, conservVN);
}

//------------------------------------------------------------------------
// VNForFieldSeq: Get the value number representing a field sequence.
//
// Arguments:
//    fieldSeq - the field sequence
//
// Return Value:
//    "GTF_FIELD_SEQ_PTR" handle VN for the sequences.
//
ValueNum ValueNumStore::VNForFieldSeq(FieldSeq* fieldSeq)
{
    // This encoding relies on the canonicality of field sequences.
    ValueNum fieldSeqVN = VNForHandle(reinterpret_cast<ssize_t>(fieldSeq), GTF_ICON_FIELD_SEQ);

#ifdef DEBUG
    if (m_compiler->verbose)
    {
        printf("    ");
        vnDump(m_compiler, fieldSeqVN);
        printf(" is " FMT_VN "\n", fieldSeqVN);
    }
#endif

    return fieldSeqVN;
}

//------------------------------------------------------------------------
// FieldSeqVNToFieldSeq: Decode the field sequence from a VN representing one.
//
// Arguments:
//    vn - the value number, must be one obtained using "VNForFieldSeq"
//
// Return Value:
//    The field sequence associated with "vn".
//
FieldSeq* ValueNumStore::FieldSeqVNToFieldSeq(ValueNum vn)
{
    assert(IsVNHandle(vn, GTF_ICON_FIELD_SEQ));

    return reinterpret_cast<FieldSeq*>(ConstantValue<ssize_t>(vn));
}

ValueNum ValueNumStore::ExtendPtrVN(GenTree* opA, GenTree* opB)
{
    if (opB->OperIs(GT_CNS_INT))
    {
        return ExtendPtrVN(opA, opB->AsIntCon()->GetFieldSeq(), opB->AsIntCon()->IconValue());
    }

    return NoVN;
}

ValueNum ValueNumStore::ExtendPtrVN(GenTree* opA, FieldSeq* fldSeq, ssize_t offset)
{
    ValueNum res = NoVN;

    ValueNum opAvnWx = opA->gtVNPair.GetLiberal();
    assert(VNIsValid(opAvnWx));
    ValueNum opAvn;
    ValueNum opAvnx;
    VNUnpackExc(opAvnWx, &opAvn, &opAvnx);
    assert(VNIsValid(opAvn) && VNIsValid(opAvnx));

    VNFuncApp funcApp;
    if (!GetVNFunc(opAvn, &funcApp))
    {
        return res;
    }

    if (funcApp.FuncIs(VNF_PtrToStatic))
    {
        fldSeq = m_compiler->GetFieldSeqStore()->Append(FieldSeqVNToFieldSeq(funcApp.GetArg(1)), fldSeq);
        res    = VNForFunc(TYP_BYREF, VNF_PtrToStatic, funcApp.GetArg(0), VNForFieldSeq(fldSeq),
                           VNForIntPtrCon(ConstantValue<ssize_t>(funcApp.GetArg(2)) + offset));
    }
    else if (funcApp.FuncIs(VNF_PtrToArrElem))
    {
        res = VNForFunc(TYP_BYREF, VNF_PtrToArrElem, funcApp.GetArg(0), funcApp.GetArg(1), funcApp.GetArg(2),
                        VNForIntPtrCon(ConstantValue<ssize_t>(funcApp.GetArg(3)) + offset));
    }
    if (res != NoVN)
    {
        res = VNWithExc(res, opAvnx);
    }

    return res;
}

//------------------------------------------------------------------------
// fgValueNumberLocalStore: Assign VNs to the SSA definition corresponding
//                          to a local store.
//
// Or update the current heap state in case the local was address-exposed.
//
// Arguments:
//    storeNode  - The node performing the store
//    def       - The local definition
//    value     - (VN of) the value being stored
//    normalize - Whether "value" should be normalized to the local's type
//                (in case the store overwrites the entire variable) before
//                being written to the SSA descriptor
//
template <typename TDef>
void Compiler::fgValueNumberLocalStore(GenTree* storeNode, const TDef& def, ValueNumPair value, bool normalize)
{
    // Should not have been recorded as updating the GC heap.
    assert(!GetMemorySsaMap(GcHeap)->Lookup(storeNode));

    GenTree*     defNode   = def.GetDefNode();
    unsigned     defLclNum = def.GetLclNum();
    LclVarDsc*   defVarDsc = lvaGetDesc(defLclNum);
    ValueNumPair defValue  = value;
    if (def.HasMultiDefIndex())
    {
        var_types defValueType = TYP_STRUCT;
        if (def.IsEntire(this))
        {
            // Avoid redundant bitcasts for the common case of a full definition.
            defValueType = defVarDsc->TypeGet();
        }

        defValue = vnStore->VNPairForLoad(value, def.GetStoreSize(this), defValueType, def.GetValueOffset(this),
                                          def.GetSize(this));
    }

    unsigned defSsaNum = def.GetSsaNum(this);
    if (defSsaNum != SsaConfig::RESERVED_SSA_NUM)
    {
        ValueSize lclSize = defVarDsc->lvValueSize();

        ValueNumPair newLclValue;
        if (def.IsEntire(this))
        {
            newLclValue = defValue;
        }
        else
        {
            ValueSize defSize = def.GetSize(this);
            if (defSize.IsUnknown())
            {
                JITDUMP("Tree [%06u] performs store to variable-sized local\n", dspTreeID(storeNode));
                // We don't know the bounds of this store at compile time, so it's given a unique number.
                newLclValue = vnStore->VNPairForExpr(compCurBB, defVarDsc->TypeGet());
            }
            else
            {
                assert((defNode->gtFlags & GTF_VAR_USEASG) != 0);
                unsigned     oldDefSsaNum = defVarDsc->GetPerSsaData(defSsaNum)->GetUseDefSsaNum();
                ValueNumPair oldLclValue  = defVarDsc->GetPerSsaData(oldDefSsaNum)->m_vnPair;
                assert(oldLclValue.BothDefined() && defValue.BothDefined());
                newLclValue = vnStore->VNPairForStore(oldLclValue, lclSize, def.GetOffset(this), defSize, defValue);
            }
        }

        // Any out-of-bounds stores should have made the local address-exposed.
        assert(newLclValue.BothDefined());

        if (normalize)
        {
            // We normalize types stored in local locations because things outside VN itself look at them.
            newLclValue = vnStore->VNPairForLoadStoreBitCast(newLclValue, defVarDsc->TypeGet(), lclSize);
            assert((genActualType(vnStore->TypeOfVN(newLclValue.GetLiberal())) == genActualType(defVarDsc)));
        }

        defVarDsc->GetPerSsaData(defSsaNum)->m_vnPair = newLclValue;

        JITDUMP("Tree [%06u] assigned VN to local var V%02u/%d: ", dspTreeID(storeNode), defLclNum, defSsaNum);
        JITDUMPEXEC(vnpPrint(newLclValue, 1));
        JITDUMP("\n");
    }
    else if (defVarDsc->IsAddressExposed())
    {
        ValueNum heapVN = vnStore->VNForExpr(compCurBB, TYP_HEAP);
        recordAddressExposedLocalStore(storeNode, heapVN DEBUGARG("local assign"));
    }
    else
    {
        JITDUMP("Tree [%06u] assigns to non-address-taken local V%02u; excluded from SSA, so value not tracked\n",
                dspTreeID(storeNode), defLclNum);
    }
}

//------------------------------------------------------------------------
// fgValueNumberArrayElemLoad: Value number a load from an array element.
//
// Arguments:
//    loadTree - The indirection tree performing the load
//    addrFunc - The "VNF_PtrToArrElem" function representing the address
//
// Notes:
//    Only assigns normal VNs to "loadTree".
//
void Compiler::fgValueNumberArrayElemLoad(GenTree* loadTree, VNFuncApp* addrFunc)
{
    assert(loadTree->OperIsIndir() && (addrFunc->FuncIs(VNF_PtrToArrElem)));

    CORINFO_CLASS_HANDLE elemTypeEq = CORINFO_CLASS_HANDLE(vnStore->ConstantValue<ssize_t>(addrFunc->GetArg(0)));
    ValueNum             arrVN      = addrFunc->GetArg(1);
    ValueNum             inxVN      = addrFunc->GetArg(2);
    ssize_t              offset     = vnStore->ConstantValue<ssize_t>(addrFunc->GetArg(3));

    // The VN inputs are required to be non-exceptional values.
    assert(arrVN == vnStore->VNNormalValue(arrVN));
    assert(inxVN == vnStore->VNNormalValue(inxVN));

    // Heap[elemTypeEq][arrVN][inx][offset + size].
    var_types elemType     = DecodeElemType(elemTypeEq);
    ValueNum  elemTypeEqVN = vnStore->VNForHandle(ssize_t(elemTypeEq), GTF_ICON_CLASS_HDL);
    JITDUMP("  Array element load: elemTypeEq is " FMT_VN " for %s[]\n", elemTypeEqVN,
            (elemType == TYP_STRUCT) ? eeGetClassName(elemTypeEq) : varTypeName(elemType));

    ValueNum hAtArrType = vnStore->VNForMapSelect(VNK_Liberal, TYP_MEM, fgCurMemoryVN[GcHeap], elemTypeEqVN);
    JITDUMP("  GcHeap[elemTypeEq: " FMT_VN "] is " FMT_VN "\n", elemTypeEqVN, hAtArrType);

    ValueNum hAtArrTypeAtArr = vnStore->VNForMapSelect(VNK_Liberal, TYP_MEM, hAtArrType, arrVN);
    JITDUMP("  GcHeap[elemTypeEq][array: " FMT_VN "] is " FMT_VN "\n", arrVN, hAtArrTypeAtArr);

    ValueNum wholeElem = vnStore->VNForMapSelect(VNK_Liberal, elemType, hAtArrTypeAtArr, inxVN);
    JITDUMP("  GcHeap[elemTypeEq][array][index: " FMT_VN "] is " FMT_VN "\n", inxVN, wholeElem);

    ValueSize elemSize = (elemType == TYP_STRUCT) ? ValueSize(info.compCompHnd->getClassSize(elemTypeEq))
                                                  : ValueSize::FromJitType(elemType);

    var_types loadType    = loadTree->TypeGet();
    ValueSize loadSize    = loadTree->AsIndir()->ValueSize();
    ValueNum  loadValueVN = vnStore->VNForLoad(VNK_Liberal, wholeElem, elemSize, loadType, offset, loadSize);

    loadTree->gtVNPair.SetLiberal(loadValueVN);

    // If this is a local array, there are no asyncronous modifications, so we can set the
    // conservative VN to the liberal VN.
    //
    VNFuncApp arrFn;
    if (vnStore->IsVNNewLocalArr(arrVN, &arrFn))
    {
        loadTree->gtVNPair.SetConservative(loadValueVN);
    }
    else
    {
        loadTree->gtVNPair.SetConservative(vnStore->VNForExpr(compCurBB, loadType));
    }
}

//------------------------------------------------------------------------
// fgValueNumberArrayElemStore: Update the current heap state after a store
//                              to an array element.
//
// Arguments:
//    storeNode - The store node
//    addrFunc  - The "VNF_PtrToArrElem" function representing the address
//    storeSize - The number of bytes being stored
//    value     - (VN of) the value being stored
//
void Compiler::fgValueNumberArrayElemStore(GenTree* storeNode, VNFuncApp* addrFunc, ValueSize storeSize, ValueNum value)
{
    assert(addrFunc->FuncIs(VNF_PtrToArrElem));

    CORINFO_CLASS_HANDLE elemTypeEq = CORINFO_CLASS_HANDLE(vnStore->ConstantValue<ssize_t>(addrFunc->GetArg(0)));
    ValueNum             arrVN      = addrFunc->GetArg(1);
    ValueNum             inxVN      = addrFunc->GetArg(2);
    ssize_t              offset     = vnStore->ConstantValue<ssize_t>(addrFunc->GetArg(3));

    bool      invalidateArray = false;
    var_types elemType        = DecodeElemType(elemTypeEq);
    ValueNum  elemTypeEqVN    = vnStore->VNForHandle(ssize_t(elemTypeEq), GTF_ICON_CLASS_HDL);
    JITDUMP("  Array element store: elemTypeEq is " FMT_VN " for %s[]\n", elemTypeEqVN,
            (elemType == TYP_STRUCT) ? eeGetClassName(elemTypeEq) : varTypeName(elemType));

    ValueNum hAtArrType = vnStore->VNForMapSelect(VNK_Liberal, TYP_MEM, fgCurMemoryVN[GcHeap], elemTypeEqVN);
    JITDUMP("  GcHeap[elemTypeEq: " FMT_VN "] is " FMT_VN "\n", elemTypeEqVN, hAtArrType);

    ValueNum hAtArrTypeAtArr = vnStore->VNForMapSelect(VNK_Liberal, TYP_MEM, hAtArrType, arrVN);
    JITDUMP("  GcHeap[elemTypeEq][array: " FMT_VN "] is " FMT_VN "\n", arrVN, hAtArrTypeAtArr);

    ValueSize elemSize = (elemType == TYP_STRUCT) ? ValueSize(info.compCompHnd->getClassSize(elemTypeEq))
                                                  : ValueSize::FromJitType(elemType);

    // This is the value that should be stored at "arr[inx]".
    ValueNum newWholeElem = ValueNumStore::NoVN;

    if (vnStore->LoadStoreIsEntire(elemSize, offset, storeSize))
    {
        // For memory locations (as opposed to locals), we do not normalize types.
        newWholeElem = value;
    }
    else
    {
        ValueNum oldWholeElem = vnStore->VNForMapSelect(VNK_Liberal, elemType, hAtArrTypeAtArr, inxVN);
        JITDUMP("  GcHeap[elemTypeEq][array][index: " FMT_VN "] is " FMT_VN "\n", inxVN, oldWholeElem);

        newWholeElem = vnStore->VNForStore(oldWholeElem, elemSize, offset, storeSize, value);
    }

    if (newWholeElem != ValueNumStore::NoVN)
    {
        JITDUMP("  GcHeap[elemTypeEq][array][index: " FMT_VN "] = " FMT_VN ":\n", inxVN, newWholeElem);
        ValueNum newValAtArr = vnStore->VNForMapStore(hAtArrTypeAtArr, inxVN, newWholeElem);

        JITDUMP("  GcHeap[elemTypeEq][array: " FMT_VN "] = " FMT_VN ":\n", arrVN, newValAtArr);
        ValueNum newValAtArrType = vnStore->VNForMapStore(hAtArrType, arrVN, newValAtArr);

        JITDUMP("  GcHeap[elemTypeEq: " FMT_VN "] = " FMT_VN ":\n", elemTypeEqVN, newValAtArrType);
        ValueNum newHeapVN = vnStore->VNForMapStore(fgCurMemoryVN[GcHeap], elemTypeEqVN, newValAtArrType);

        recordGcHeapStore(storeNode, newHeapVN DEBUGARG("array element store"));
    }
    else
    {
        // An out-of-bounds store: invalidate the whole heap, for simplicity.
        fgMutateGcHeap(storeNode DEBUGARG("out-of-bounds array element store"));
    }
}

//------------------------------------------------------------------------
// fgValueNumberFieldLoad: Value number a class/static field load.
//
// Arguments:
//    loadTree - The indirection tree performing the load
//    baseAddr - The "base address" of the field (see "GenTree::IsFieldAddr")
//    fieldSeq - The field sequence representing the address
//    offset   - The offset, relative to the field, being loaded from
//
// Notes:
//    Only assigns normal VNs to "loadTree".
//
void Compiler::fgValueNumberFieldLoad(GenTree* loadTree, GenTree* baseAddr, FieldSeq* fieldSeq, ssize_t offset)
{
    noway_assert(fieldSeq != nullptr);

    // Two cases:
    //
    //  1) Instance field / "complex" static: heap[field][baseAddr][offset + load size].
    //  2) "Simple" static:                   heap[field][offset + load size].
    //
    var_types fieldType;
    ValueSize fieldSize;
    ValueNum  fieldSelectorVN = vnStore->VNForFieldSelector(fieldSeq->GetFieldHandle(), &fieldType, &fieldSize);

    ValueNum fieldMapVN           = ValueNumStore::NoVN;
    ValueNum fieldValueSelectorVN = ValueNumStore::NoVN;
    if (baseAddr != nullptr)
    {
        fieldMapVN           = vnStore->VNForMapSelect(VNK_Liberal, TYP_MEM, fgCurMemoryVN[GcHeap], fieldSelectorVN);
        fieldValueSelectorVN = vnStore->VNLiberalNormalValue(baseAddr->gtVNPair);
    }
    else
    {
        fieldMapVN           = fgCurMemoryVN[GcHeap];
        fieldValueSelectorVN = fieldSelectorVN;
    }

    ValueNum fieldValueVN = vnStore->VNForMapSelect(VNK_Liberal, fieldType, fieldMapVN, fieldValueSelectorVN);

    // Finally, account for the struct fields and type mismatches.
    var_types loadType = loadTree->TypeGet();
    ValueSize loadSize =
        loadTree->OperIsBlk() ? ValueSize(loadTree->AsBlk()->Size()) : ValueSize::FromJitType(loadTree->TypeGet());
    ValueNum loadValueVN = vnStore->VNForLoad(VNK_Liberal, fieldValueVN, fieldSize, loadType, offset, loadSize);

    loadTree->gtVNPair.SetLiberal(loadValueVN);
    loadTree->gtVNPair.SetConservative(vnStore->VNForExpr(compCurBB, loadType));
}

//------------------------------------------------------------------------
// fgValueNumberFieldStore: Update the current heap state after a store to
//                          a class/static field.
//
// Arguments:
//    storeNode - The store node
//    baseAddr  - The "base address" of the field (see "GenTree::IsFieldAddr")
//    fieldSeq  - The field sequence representing the address
//    offset    - The offset, relative to the field, of the target location
//    storeSize - The number of bytes being stored
//    value     - The value being stored
//
void Compiler::fgValueNumberFieldStore(
    GenTree* storeNode, GenTree* baseAddr, FieldSeq* fieldSeq, ssize_t offset, ValueSize storeSize, ValueNum value)
{
    noway_assert(fieldSeq != nullptr);

    // Two cases:
    //  1) Instance field / "complex" static: heap[field][baseAddr][offset + load size] = value.
    //  2) "Simple" static:                   heap[field][offset + load size]           = value.
    //
    ValueSize fieldSize;
    var_types fieldType;
    ValueNum  fieldSelectorVN = vnStore->VNForFieldSelector(fieldSeq->GetFieldHandle(), &fieldType, &fieldSize);

    ValueNum fieldMapVN           = ValueNumStore::NoVN;
    ValueNum fieldValueSelectorVN = ValueNumStore::NoVN;
    if (baseAddr != nullptr)
    {
        // Construct the "field map" VN. It represents memory state of the first field of all objects
        // on the heap. This is our primary map.
        fieldMapVN           = vnStore->VNForMapSelect(VNK_Liberal, TYP_MEM, fgCurMemoryVN[GcHeap], fieldSelectorVN);
        fieldValueSelectorVN = vnStore->VNLiberalNormalValue(baseAddr->gtVNPair);
    }
    else
    {
        fieldMapVN           = fgCurMemoryVN[GcHeap];
        fieldValueSelectorVN = fieldSelectorVN;
    }

    ValueNum newFieldValueVN = ValueNumStore::NoVN;
    if (vnStore->LoadStoreIsEntire(fieldSize, offset, storeSize))
    {
        // For memory locations (as opposed to locals), we do not normalize types.
        newFieldValueVN = value;
    }
    else
    {
        ValueNum oldFieldValueVN = vnStore->VNForMapSelect(VNK_Liberal, fieldType, fieldMapVN, fieldValueSelectorVN);
        newFieldValueVN          = vnStore->VNForStore(oldFieldValueVN, fieldSize, offset, storeSize, value);
    }

    if (newFieldValueVN != ValueNumStore::NoVN)
    {
        // Construct the new field map...
        ValueNum newFieldMapVN = vnStore->VNForMapStore(fieldMapVN, fieldValueSelectorVN, newFieldValueVN);

        // ...and a new value for the heap.
        ValueNum newHeapVN = ValueNumStore::NoVN;
        if (baseAddr != nullptr)
        {
            newHeapVN = vnStore->VNForMapStore(fgCurMemoryVN[GcHeap], fieldSelectorVN, newFieldMapVN);
        }
        else
        {
            newHeapVN = newFieldMapVN;
        }

        recordGcHeapStore(storeNode, newHeapVN DEBUGARG("StoreField"));
    }
    else
    {
        // For out-of-bounds stores, the heap has to be invalidated as other fields may be affected.
        fgMutateGcHeap(storeNode DEBUGARG("out-of-bounds store to a field"));
    }
}

ValueNum Compiler::fgValueNumberByrefExposedLoad(var_types type, ValueNum pointerVN)
{
    if (type == TYP_STRUCT)
    {
        // We can't assign a value number for a read of a struct as we can't determine
        // how many bytes will be read by this load, so return a new unique value number
        //
        return vnStore->VNForExpr(compCurBB, TYP_STRUCT);
    }
    else
    {
        // Fold loads of byref exposed locals into ByrefExposedLocalLoad
        VNFuncApp funcApp;
        if (vnStore->GetVNFunc(vnStore->VNNormalValue(pointerVN), &funcApp) && funcApp.FuncIs(VNF_PtrToLoc))
        {
            unsigned lclNum  = (unsigned)vnStore->CoercedConstantValue<size_t>(funcApp.GetArg(0));
            unsigned lclOffs = (unsigned)vnStore->CoercedConstantValue<size_t>(funcApp.GetArg(1));
            return fgValueNumberByrefExposedLocalLoad(type, lclNum, lclOffs);
        }

        ValueNum memoryVN = fgCurMemoryVN[ByrefExposed];
        // The memoization for VNFunc applications does not factor in the result type, so
        // VNF_ByrefExposedLoad takes the loaded type as an explicit parameter.
        ValueNum typeVN = vnStore->VNForIntCon(type);
        ValueNum loadVN =
            vnStore->VNForFunc(type, VNF_ByrefExposedLoad, typeVN, vnStore->VNNormalValue(pointerVN), memoryVN);
        return loadVN;
    }
}

//------------------------------------------------------------------------
// fgValueNumberByrefExposedLocalLoad: Compute the value number for a
//   byref-exposed load from an address-exposed local.
//
// Arguments:
//    type    - The type of the load
//    lclNum  - The local being loaded from
//    lclOffs - The offset into the local
//
// Returns:
//    The value number of the load.
//
ValueNum Compiler::fgValueNumberByrefExposedLocalLoad(var_types type, unsigned lclNum, unsigned lclOffs)
{
    if (type == TYP_STRUCT)
    {
        // See fgValueNumberByrefExposedLoad.
        return vnStore->VNForExpr(compCurBB, TYP_STRUCT);
    }

    ValueNum memoryVN = fgCurMemoryVN[ByrefExposed];
    ValueNum typeVN   = vnStore->VNForIntCon(type);
    return vnStore->VNForFunc(type, VNF_ByrefExposedLocalLoad, typeVN, vnStore->VNForIntCon(lclNum),
                              vnStore->VNForIntPtrCon(lclOffs), memoryVN);
}

var_types ValueNumStore::TypeOfVN(ValueNum vn) const
{
    if (vn == NoVN)
    {
        return TYP_UNDEF;
    }

    Chunk* c = m_chunks.GetNoExpand(GetChunkNum(vn));
    return c->m_typ;
}

//------------------------------------------------------------------------
// LoopOfVN: If the given value number describes a memory update, return its loop,
//    otherwise returns nullptr
//
// Arguments:
//    vn - Value number to query
//
// Return Value:
//    The memory loop.
//
FlowGraphNaturalLoop* ValueNumStore::LoopOfVN(ValueNum vn)
{
    VNFuncApp      funcApp;
    VNMemoryPhiDef memoryPhiDef;
    if (GetVNFunc(vn, &funcApp))
    {
        if (funcApp.FuncIs(VNF_MemOpaque))
        {
            unsigned index = (unsigned)funcApp.GetArg(0);
            if ((index == ValueNumStore::NoLoop) || (index == ValueNumStore::UnknownLoop))
            {
                return nullptr;
            }

            return m_compiler->m_loops->GetLoopByIndex(index);
        }
        else if (funcApp.FuncIs(VNF_MapStore))
        {
            unsigned index = (unsigned)funcApp.GetArg(3);
            if (index == ValueNumStore::NoLoop)
            {
                return nullptr;
            }

            return m_compiler->m_loops->GetLoopByIndex(index);
        }
        else if (funcApp.FuncIs(VNF_ByrefExposedStore))
        {
            return LoopOfVN(funcApp.GetArg(3));
        }
    }
    else if (GetMemoryPhiDef(vn, &memoryPhiDef))
    {
        return m_compiler->m_blockToLoop->GetLoop(memoryPhiDef.Block);
    }

    return nullptr;
}

bool ValueNumStore::IsVNConstant(ValueNum vn)
{
    if (vn == NoVN)
    {
        return false;
    }
    Chunk* c = m_chunks.GetNoExpand(GetChunkNum(vn));
    if (c->m_attribs == CEA_Const)
    {
        return vn != VNForVoid(); // Void is not a "real" constant -- in the sense that it represents no value.
    }
    else
    {
        return c->m_attribs == CEA_Handle;
    }
}

bool ValueNumStore::IsVNConstantNonHandle(ValueNum vn)
{
    return IsVNConstant(vn) && !IsVNHandle(vn);
}

bool ValueNumStore::IsVNInt32Constant(ValueNum vn)
{
    if (!IsVNConstant(vn))
    {
        return false;
    }

    return TypeOfVN(vn) == TYP_INT;
}

//------------------------------------------------------------------------
// IsVNLog2: Determine if the value number is a log2 pattern, which is
//     "XOR(LZCNT32(OR(X, 1), 31)" or "XOR(LZCNT64(OR(X, 1), 63))".
//
// Arguments:
//     vn         - the value number to analyze
//     upperBound - if not null, will be set to the upper bound of the log2 pattern (31 or 63)
//
// Return value:
//     true if the value number is a log2 pattern, false otherwise.
//
bool ValueNumStore::IsVNLog2(ValueNum vn, int* upperBound)
{
#if defined(FEATURE_HW_INTRINSICS) && (defined(TARGET_XARCH) || defined(TARGET_ARM64))
    int      xorBy;
    ValueNum op;
    // First, see if it's "X ^ 31" or "X ^ 63".
    if (IsVNBinFuncWithConst(vn, VNF_XOR, &op, &xorBy) && ((xorBy == 31) || (xorBy == 63)))
    {
        // Drop any integer cast if any, we're dealing with [0..63] range, any integer cast is redundant.
        IsVNBinFunc(op, VNF_Cast, &op);

#ifdef TARGET_XARCH
        VNFunc lzcntFunc = (xorBy == 31) ? VNF_HWI_AVX2_LeadingZeroCount : VNF_HWI_AVX2_X64_LeadingZeroCount;
#else
        VNFunc lzcntFunc = (xorBy == 31) ? VNF_HWI_ArmBase_LeadingZeroCount : VNF_HWI_ArmBase_Arm64_LeadingZeroCount;
#endif
        // Next, see if it's "LZCNT32(X | 1)" or "LZCNT64(X | 1)".
        int orBy;
        if (IsVNBinFunc(op, lzcntFunc, &op) && IsVNBinFuncWithConst(op, VNF_OR, &op, &orBy) && (orBy == 1))
        {
            if (upperBound != nullptr)
            {
                *upperBound = xorBy;
            }
            return true;
        }
    }
#endif
    return false;
}

//------------------------------------------------------------------------
// IsVNNeverNegative: Determines if the given value number can never take on a negative value
// in a signed context (i.e. when the most-significant bit represents signedness).
//
// Parameters:
//    vn - Value number to query
//
// Returns:
//    True if the most-significant bit is never set, false otherwise.
//
bool ValueNumStore::IsVNNeverNegative(ValueNum vn)
{
    auto vnVisitor = [this](ValueNum vn) -> VNVisit {
        if ((vn == NoVN) || !varTypeIsIntegral(TypeOfVN(vn)) || IsVNHandle(vn))
        {
            return VNVisit::Abort;
        }

        if (IsVNConstant(vn))
        {
            var_types vnTy = TypeOfVN(vn);
            if (vnTy == TYP_INT)
            {
                return GetConstantInt32(vn) >= 0 ? VNVisit::Continue : VNVisit::Abort;
            }
            if (vnTy == TYP_LONG)
            {
                return GetConstantInt64(vn) >= 0 ? VNVisit::Continue : VNVisit::Abort;
            }
            return VNVisit::Abort;
        }

        // TODO-VN: Recognize Span.Length
        // Handle more intrinsics such as Math.Max(neverNegative1, neverNegative2)

        VNFuncApp funcApp;
        if (GetVNFunc(vn, &funcApp))
        {
            // Array lengths are nonnegative, including for arrays with negative lower bounds.
            if (funcApp.FuncIs(VNF_ARR_LENGTH, VNF_MDArrLength))
            {
                return VNVisit::Continue;
            }

            // Some HWIntrinsic functions have known result ranges that can be queried via flags.
#if defined(FEATURE_HW_INTRINSICS)
            NamedIntrinsic id;
            unsigned       simdSize;
            var_types      simdBaseType;
            if ((funcApp.GetFunc() >= VNF_HWI_FIRST) && (funcApp.GetFunc() <= VNF_HWI_LAST) &&
                IsVNHWIntrinsicFunc(vn, &funcApp, &id, &simdSize, &simdBaseType))
            {
                if (HWIntrinsicInfo::ReturnsBoolean(id))
                {
                    // A boolean [0, 1]
                    return VNVisit::Continue;
                }

                if (HWIntrinsicInfo::ReturnsScalarT(id))
                {
                    // We are extracting a value of the base types width and sign
                    if ((simdBaseType == TYP_UBYTE) || (simdBaseType == TYP_USHORT))
                    {
                        return VNVisit::Continue;
                    }
                }
            }
#endif // FEATURE_HW_INTRINSICS

            switch (funcApp.GetFunc())
            {
                case VNF_GT:
                case VNF_GE:
                case VNF_LT:
                case VNF_LE:
                case VNF_EQ:
                case VNF_NE:
                case VNF_GE_UN:
                case VNF_GT_UN:
                case VNF_LE_UN:
                case VNF_LT_UN:
                {
                    return VNVisit::Continue;
                }

#if defined(FEATURE_HW_INTRINSICS)
                case VNF_HWI_Vector_ExtractMostSignificantBits:
#if defined(TARGET_XARCH)
                case VNF_HWI_X86Base_MoveMask:
                case VNF_HWI_AVX_MoveMask:
                case VNF_HWI_AVX2_MoveMask:
                case VNF_HWI_AVX512_MoveMask:
#endif
                {
                    // We have 1 bit per element, remaining upper bits are 0

                    var_types simdBaseType;
                    uint32_t  simdSize = GetVNHWIntrinsicSizeAndBaseType(funcApp, &simdBaseType);

                    size_t elementSize  = genTypeSize(simdBaseType);
                    size_t elementCount = simdSize / elementSize;

                    if (elementCount <= 16)
                    {
                        return VNVisit::Continue;
                    }
                    break;
                }

#if defined(TARGET_XARCH) || defined(TARGET_ARM64) // TODO-WASM: Handle popcount /trailing/leading zero count
#if defined(TARGET_XARCH)
                case VNF_HWI_X86Base_PopCount:
                case VNF_HWI_X86Base_X64_PopCount:
                case VNF_HWI_AVX2_LeadingZeroCount:
                case VNF_HWI_AVX2_TrailingZeroCount:
                case VNF_HWI_AVX2_X64_LeadingZeroCount:
                case VNF_HWI_AVX2_X64_TrailingZeroCount:
#elif defined(TARGET_ARM64)
                case VNF_HWI_ArmBase_LeadingZeroCount:
                case VNF_HWI_ArmBase_Arm64_LeadingZeroCount:
                case VNF_HWI_ArmBase_Arm64_LeadingSignCount:
#else
#error Unsupported platform
#endif
                {
                    // The actual range is [0..32] or [0..64]
                    return VNVisit::Continue;
                }
#endif

                    // TODO-SVE: Various intrinsics extract scalars or test patterns and return bool

                case VNF_XOR:
                {
                    if (IsVNLog2(vn))
                    {
                        return VNVisit::Continue;
                    }
                    break;
                }
#endif // FEATURE_HW_INTRINSICS

                case VNF_LeadingZeroCount:
                case VNF_PopCount:
                case VNF_TrailingZeroCount:
                {
                    // The actual range is [0..32] or [0..64]
                    return VNVisit::Continue;
                }

                default:
                {
                    break;
                }
            }
        }
        return VNVisit::Abort;
    };
    return VNVisitReachingVNs(vn, vnVisitor) == VNVisit::Continue;
}

GenTreeFlags ValueNumStore::GetHandleFlags(ValueNum vn)
{
    assert(IsVNHandle(vn));
    Chunk*             c           = m_chunks.GetNoExpand(GetChunkNum(vn));
    unsigned           offset      = ChunkOffset(vn);
    VNHandle*          handle      = &reinterpret_cast<VNHandle*>(c->m_defs)[offset];
    const GenTreeFlags handleFlags = handle->m_flags;
    assert((handleFlags & ~GTF_ICON_HDL_MASK) == 0);
    return handleFlags;
}

bool ValueNumStore::IsVNHandle(ValueNum vn)
{
    if (vn == NoVN)
    {
        return false;
    }

    Chunk* c = m_chunks.GetNoExpand(GetChunkNum(vn));
    return c->m_attribs == CEA_Handle;
}

bool ValueNumStore::IsVNHandle(ValueNum vn, GenTreeFlags flag)
{
    return IsVNHandle(vn) && (GetHandleFlags(vn) == flag);
}

bool ValueNumStore::IsVNObjHandle(ValueNum vn)
{
    return IsVNHandle(vn, GTF_ICON_OBJ_HDL);
}

bool ValueNumStore::IsVNTypeHandle(ValueNum vn)
{
    return IsVNHandle(vn, GTF_ICON_CLASS_HDL);
}

//------------------------------------------------------------------------
// IsVNTypeHandle: check whether a VN represents a class type handle and,
//    if so, recover the underlying compile-time class handle.
//
// Arguments:
//    vn   - the VN to inspect
//    pCls - [out] compile-time class handle
//
// Return Value:
//    True if vn is a constant class-handle VN and its compile-time class
//    handle was found in the embedded-handle map; false otherwise.
//
bool ValueNumStore::IsVNTypeHandle(ValueNum vn, CORINFO_CLASS_HANDLE* pCls)
{
    ssize_t handle = 0;
    if (IsVNTypeHandle(vn) && EmbeddedHandleMapLookup(ConstantValue<ssize_t>(vn), &handle) && (handle != 0))
    {
        *pCls = reinterpret_cast<CORINFO_CLASS_HANDLE>(handle);
        return true;
    }
    *pCls = NO_CLASS_HANDLE;
    return false;
}

//------------------------------------------------------------------------
// SwapRelop: return VNFunc for swapped relop
//
// Arguments:
//    vnf - vnf for original relop
//
// Returns:
//    VNFunc for swapped relop, or VNF_MemOpaque if the original VNFunc
//    was not a relop.
//
VNFunc ValueNumStore::SwapRelop(VNFunc vnf)
{
    VNFunc swappedFunc = VNF_MemOpaque;
    if (vnf >= VNF_Boundary)
    {
        switch (vnf)
        {
            case VNF_LT_UN:
                swappedFunc = VNF_GT_UN;
                break;
            case VNF_LE_UN:
                swappedFunc = VNF_GE_UN;
                break;
            case VNF_GE_UN:
                swappedFunc = VNF_LE_UN;
                break;
            case VNF_GT_UN:
                swappedFunc = VNF_LT_UN;
                break;
            default:
                break;
        }
    }
    else
    {
        const genTreeOps op = (genTreeOps)vnf;

        if (GenTree::OperIsCompare(op))
        {
            swappedFunc = (VNFunc)GenTree::SwapRelop(op);
        }
    }

    return swappedFunc;
}

//------------------------------------------------------------------------
// VNRelopToGenTreeOp: return genTreeOps for a relop VNFunc
//
// Arguments:
//    vnf        - vnf for original relop
//    isUnsigned - [out] set to true if vnf is an unsigned integer relop, false otherwise
//
// Returns:
//    GenTreeOps for the relop, or GT_NONE if the original VNFunc was not a relop.
//
genTreeOps ValueNumStore::VNRelopToGenTreeOp(VNFunc vnf, bool* isUnsigned)
{
    *isUnsigned = false;
    switch (vnf)
    {
        case VNF_LT:
            return GT_LT;
        case VNF_LE:
            return GT_LE;
        case VNF_GE:
            return GT_GE;
        case VNF_GT:
            return GT_GT;
        case VNF_EQ:
            return GT_EQ;
        case VNF_NE:
            return GT_NE;
        case VNF_LT_UN:
            *isUnsigned = true;
            return GT_LT;
        case VNF_LE_UN:
            *isUnsigned = true;
            return GT_LE;
        case VNF_GE_UN:
            *isUnsigned = true;
            return GT_GE;
        case VNF_GT_UN:
            *isUnsigned = true;
            return GT_GT;
        default:
            return GT_NONE;
    }
}

//------------------------------------------------------------------------
// GetRelatedRelop: return value number for reversed/swapped comparison
//
// Arguments:
//    vn - vn to base things on
//    vrk - whether the new vn should swap, reverse, or both
//
// Returns:
//    vn for related comparison, or NoVN.
//
// Note:
//    If "vn" corresponds to (x > y), the resulting VN corresponds to
//    VRK_Inferred           (x ? y) (NoVN)
//    VRK_Same               (x > y)
//    VRK_Swap               (y < x)
//    VRK_Reverse            (x <= y)
//    VRK_SwapReverse        (y >= x)
//
//    VRK_Same will always return the VN passed in.
//    For other relations, this method will return NoVN for all float comparisons.
//
ValueNum ValueNumStore::GetRelatedRelop(ValueNum vn, VN_RELATION_KIND vrk)
{
    assert(vn == VNNormalValue(vn));

    if (vrk == VN_RELATION_KIND::VRK_Same)
    {
        return vn;
    }

    if (vrk == VN_RELATION_KIND::VRK_Inferred)
    {
        return NoVN;
    }

    if (vn == NoVN)
    {
        return NoVN;
    }

    // Verify we have a binary func application
    //
    VNFuncApp funcAttr;
    if (!GetVNFunc(vn, &funcAttr))
    {
        return NoVN;
    }

    if (funcAttr.GetArity() != 2)
    {
        return NoVN;
    }

    // Don't try and model float compares.
    //
    if (varTypeIsFloating(TypeOfVN(funcAttr.GetArg(0))))
    {
        return NoVN;
    }

    const bool reverse = (vrk == VN_RELATION_KIND::VRK_Reverse) || (vrk == VN_RELATION_KIND::VRK_SwapReverse);
    const bool swap    = (vrk == VN_RELATION_KIND::VRK_Swap) || (vrk == VN_RELATION_KIND::VRK_SwapReverse);

    // Set up the new function
    //
    VNFunc newFunc = funcAttr.GetFunc();

    // Swap the predicate, if so asked.
    //
    if (swap)
    {
        newFunc = SwapRelop(newFunc);

        if (newFunc == VNF_MemOpaque)
        {
            return NoVN;
        }
    }

    // Reverse the predicate, if so asked.
    //
    if (reverse)
    {
        if (newFunc >= VNF_Boundary)
        {
            switch (newFunc)
            {
                case VNF_LT_UN:
                    newFunc = VNF_GE_UN;
                    break;
                case VNF_LE_UN:
                    newFunc = VNF_GT_UN;
                    break;
                case VNF_GE_UN:
                    newFunc = VNF_LT_UN;
                    break;
                case VNF_GT_UN:
                    newFunc = VNF_LE_UN;
                    break;
                default:
                    return NoVN;
            }
        }
        else
        {
            const genTreeOps op = (genTreeOps)newFunc;

            if (!GenTree::OperIsCompare(op))
            {
                return NoVN;
            }

            newFunc = (VNFunc)GenTree::ReverseRelop(op);
        }
    }

    // Create the resulting VN, swapping arguments if needed.
    //
    ValueNum result = VNForFunc(TYP_INT, newFunc, funcAttr.GetArg(swap ? 1 : 0), funcAttr.GetArg(swap ? 0 : 1));

    return result;
}

#ifdef DEBUG
const char* ValueNumStore::VNRelationString(VN_RELATION_KIND vrk)
{
    switch (vrk)
    {
        case VN_RELATION_KIND::VRK_Inferred:
            return "inferred";
        case VN_RELATION_KIND::VRK_Same:
            return "same";
        case VN_RELATION_KIND::VRK_Reverse:
            return "reversed";
        case VN_RELATION_KIND::VRK_Swap:
            return "swapped";
        case VN_RELATION_KIND::VRK_SwapReverse:
            return "swapped and reversed";
        default:
            return "unknown vn relation";
    }
}
#endif

bool ValueNumStore::IsVNRelop(ValueNum vn, VNFuncApp* pFuncApp)
{
    VNFuncApp funcAttr;
    if (!GetVNFunc(vn, &funcAttr))
    {
        return false;
    }

    if (funcAttr.GetArity() != 2)
    {
        return false;
    }

    const VNFunc func = funcAttr.GetFunc();

    if (func >= VNF_Boundary)
    {
        switch (func)
        {
            case VNF_LT_UN:
            case VNF_LE_UN:
            case VNF_GE_UN:
            case VNF_GT_UN:
                if (pFuncApp != nullptr)
                {
                    *pFuncApp = funcAttr;
                }
                return true;
            default:
                return false;
        }
    }
    else
    {
        if (GenTree::OperIsCompare(static_cast<genTreeOps>(func)))
        {
            if (pFuncApp != nullptr)
            {
                *pFuncApp = funcAttr;
            }
            return true;
        }
        return false;
    }
}

//------------------------------------------------------------------------
// IsVNPositiveInt32Constant: returns true iff vn is a known Int32 constant that is greater then 0
//
// Arguments:
//    vn - Value number to query
bool ValueNumStore::IsVNPositiveInt32Constant(ValueNum vn)
{
    return IsVNInt32Constant(vn) && (ConstantValue<INT32>(vn) > 0);
}

//------------------------------------------------------------------------
// IsVNArrLenUnsignedBound: Checks if the specified vn represents an expression
//    of one of the following forms:
//    - "(uint)i < (uint)len" that implies (0 <= i < len)
//    - "(ulong)i < (ulong)len" that implies (0 <= i < len)
//    - "const < (uint)len" that implies "len > const"
//    - "const <= (uint)len" that implies "len > const - 1"
//
// Arguments:
//    vn - Value number to query
//    info - Pointer to an UnsignedCompareCheckedBoundInfo object to return information about
//           the expression. Not populated if the vn expression isn't suitable (e.g. i <= len).
//           This enables optCreateJTrueBoundAssertion to immediately create an OAK_NO_THROW
//           assertion instead of the OAK_EQUAL/NOT_EQUAL assertions created by signed compares
//           (IsVNCompareCheckedBound, IsVNCompareCheckedBoundArith) that require further processing.
//
// Note:
//   For comparisons of the form constant <= length, this returns them as (constant - 1) < length
//
bool ValueNumStore::IsVNUnsignedCompareCheckedBound(ValueNum vn, UnsignedCompareCheckedBoundInfo* info)
{
    VNFuncApp funcApp;

    if (GetVNFunc(vn, &funcApp))
    {
        if (funcApp.FuncIs(VNF_LT_UN, VNF_GE_UN))
        {
            // We only care about "(uint)i < (uint)len" and its negation "(uint)i >= (uint)len"
            // Same for (ulong)
            ValueNum vnBound  = funcApp.GetArg(1);
            ValueNum vnIdx    = funcApp.GetArg(0);
            ValueNum vnCastOp = NoVN;
            if (IsVNCheckedBound(vnBound) || (IsVNCastToULong(vnBound, &vnCastOp) && IsVNCheckedBound(vnCastOp)))
            {
                info->vnIdx   = vnIdx;
                info->cmpOper = funcApp.GetFunc();
                info->vnBound = (vnCastOp != NoVN) ? vnCastOp : vnBound;
                return true;
            }
            // We care about (uint)len < constant and its negation "(uint)len >= constant"
            else if (IsVNPositiveInt32Constant(vnBound) && IsVNCheckedBound(vnIdx))
            {
                // Change constant < len into (uint)len >= (constant - 1)
                // to make consuming this simpler (and likewise for it's negation).
                INT32 validIndex = ConstantValue<INT32>(vnBound) - 1;
                assert(validIndex >= 0);

                info->vnIdx   = VNForIntCon(validIndex);
                info->cmpOper = (funcApp.FuncIs(VNF_GE_UN)) ? VNF_LT_UN : VNF_GE_UN;
                info->vnBound = vnIdx;
                return true;
            }
        }
        else if (funcApp.FuncIs(VNF_GT_UN, VNF_LE_UN))
        {
            // We only care about "(uint)a.len > (uint)i" and its negation "(uint)a.len <= (uint)i"
            // Same for (ulong)
            ValueNum vnBound  = funcApp.GetArg(0);
            ValueNum vnIdx    = funcApp.GetArg(1);
            ValueNum vnCastOp = NoVN;
            if (IsVNCheckedBound(vnBound) || (IsVNCastToULong(vnBound, &vnCastOp) && IsVNCheckedBound(vnCastOp)))
            {
                info->vnIdx = vnIdx;
                // Let's keep a consistent operand order - it's always i < len, never len > i
                info->cmpOper = (funcApp.FuncIs(VNF_GT_UN)) ? VNF_LT_UN : VNF_GE_UN;
                info->vnBound = (vnCastOp != NoVN) ? vnCastOp : vnBound;
                return true;
            }
            // Look for constant > (uint)len and its negation "constant <= (uint)len"
            else if (IsVNPositiveInt32Constant(vnBound) && IsVNCheckedBound(vnIdx))
            {
                // Change constant <= (uint)len to (constant - 1) < (uint)len
                // to make consuming this simpler (and likewise for it's negation).
                INT32 validIndex = ConstantValue<INT32>(vnBound) - 1;
                assert(validIndex >= 0);

                info->vnIdx   = VNForIntCon(validIndex);
                info->cmpOper = (funcApp.FuncIs(VNF_LE_UN)) ? VNF_LT_UN : VNF_GE_UN;
                info->vnBound = vnIdx;
                return true;
            }
        }
    }

    return false;
}

//------------------------------------------------------------------------
// IsVNCheckedBoundAddConst: Checks if the specified vn represents an expression
//    of the form "checkedBndVN +/- cns" or its variations.
//
// Arguments:
//   vn           - Value number to inspect
//   checkedBndVN - [Out] checked bound VN in the expression
//   addCns       - [Out] constant being added to/subtracted from the checked bound VN
//
// Returns:
//   true if the specified vn represents an expression of the form "checkedBndVN +/- cns" or its variations, false
//   otherwise.
//
bool ValueNumStore::IsVNCheckedBoundAddConst(ValueNum vn, ValueNum* checkedBndVN, int* addCns)
{
    int       cns;
    VNFuncApp funcApp;
    if (GetVNFunc(vn, &funcApp) && (funcApp.FuncIs(VNF_ADD, VNF_SUB)) && IsVNCheckedBound(funcApp.GetArg(0)) &&
        IsVNIntegralConstant(funcApp.GetArg(1), &cns))
    {
        // Normalize "checkedBndVN - cns" into "checkedBndVN + (-cns)" to make it easier for the caller to handle
        // both cases.
        if (funcApp.FuncIs(VNF_SUB))
        {
            if (cns == INT32_MIN)
            {
                // Avoid possible overflow from negating cns.
                return false;
            }
            cns = -cns;
        }

        *checkedBndVN = funcApp.GetArg(0);
        *addCns       = cns;
        return true;
    }
    return false;
}

ValueNum ValueNumStore::GetArrForLenVn(ValueNum vn)
{
    if (vn == NoVN)
    {
        return NoVN;
    }

    VNFuncApp funcAttr;
    if (GetVNFunc(vn, &funcAttr) && (funcAttr.FuncIs(VNF_ARR_LENGTH, VNF_MDArrLength)))
    {
        return funcAttr.GetArg(0);
    }
    return NoVN;
}

// TODO-MDArray: support JitNewMdArr, probably with a IsVNNewMDArr() function
bool ValueNumStore::IsVNNewArr(ValueNum vn, VNFuncApp* funcApp)
{
    if (vn == NoVN)
    {
        return false;
    }
    bool result = false;
    if (GetVNFunc(vn, funcApp))
    {
        result = funcApp->FuncIs(VNF_JitNewArr, VNF_JitNewLclArr, VNF_JitReadyToRunNewArr, VNF_JitReadyToRunNewLclArr);
    }
    return result;
}

bool ValueNumStore::IsVNNewLocalArr(ValueNum vn, VNFuncApp* funcApp)
{
    if (vn == NoVN)
    {
        return false;
    }
    bool result = false;
    if (GetVNFunc(vn, funcApp))
    {
        result = funcApp->FuncIs(VNF_JitNewLclArr, VNF_JitReadyToRunNewLclArr);
    }
    return result;
}

// TODO-MDArray: support array dimension length of a specific dimension for JitNewMdArr, with a GetNewMDArrSize()
// function.
bool ValueNumStore::TryGetNewArrSize(ValueNum vn, int* size)
{
    VNFuncApp funcApp;
    if (IsVNNewArr(vn, &funcApp))
    {
        ValueNum arg1VN = funcApp.GetArg(1);
        if (IsVNConstant(arg1VN))
        {
            ssize_t val = CoercedConstantValue<ssize_t>(arg1VN);
            if ((size_t)val <= INT_MAX)
            {
                *size = (int)val;
                return true;
            }
        }
    }
    *size = 0;
    return false;
}

bool ValueNumStore::IsVNArrLen(ValueNum vn)
{
    if (vn == NoVN)
    {
        return false;
    }
    VNFuncApp funcAttr;
    return GetVNFunc(vn, &funcAttr) && (funcAttr.FuncIs(VNF_ARR_LENGTH, VNF_MDArrLength));
}

bool ValueNumStore::IsVNCheckedBound(ValueNum vn)
{
    bool dummy;
    if (m_checkedBoundVNs.TryGetValue(vn, &dummy))
    {
        // This VN appeared as the conservative VN of the length argument of some
        // GT_BOUNDS_CHECK node.
        return true;
    }
    if (IsVNArrLen(vn))
    {
        // Even if we haven't seen this VN in a bounds check, if it is an array length
        // VN then consider it a checked bound VN.  This facilitates better bounds check
        // removal by ensuring that compares against array lengths get put in the
        // optCseCheckedBoundMap; such an array length might get CSEd with one that was
        // directly used in a bounds check, and having the map entry will let us update
        // the compare's VN so that OptimizeRangeChecks can recognize such compares.
        return true;
    }

    return false;
}

bool ValueNumStore::IsVNCheckedBoundIndex(ValueNum vn)
{
    bool dummy;
    return m_checkedBoundIndexVNs.TryGetValue(vn, &dummy);
}

//----------------------------------------------------------------------------------
// IsVNCastToULong: checks whether the given VN represents (ulong)op cast
//
// Arguments:
//    vn       - VN, presumably, representing (ulong)op cast
//    castedOp - [Out] VN of op being cast
//
// Return Value:
//    true if the given VN represents (ulong)op cast
//
bool ValueNumStore::IsVNCastToULong(ValueNum vn, ValueNum* castedOp)
{
    ValueNum srcVN, castInfoVN;
    if (IsVNBinFunc(vn, VNF_Cast, &srcVN, &castInfoVN))
    {
        var_types castToType;
        bool      srcIsUnsigned;
        GetCastOperFromVN(castInfoVN, &castToType, &srcIsUnsigned);
        if (srcIsUnsigned && (castToType == TYP_LONG))
        {
            *castedOp = srcVN;
            return true;
        }
    }
    return false;
}

void ValueNumStore::SetVNIsCheckedBound(ValueNum vn, bool isIndex)
{
    // This is meant to flag VNs for bounds check operands that aren't known at compile time, so we can
    // form and propagate assertions about them.  Ensure that callers filter out constant
    // VNs since they're not what we're looking to flag, and assertion prop can reason
    // directly about constants.
    assert(!IsVNConstant(vn));
    (isIndex ? m_checkedBoundIndexVNs : m_checkedBoundVNs).AddOrUpdate(vn, true);
}

//------------------------------------------------------------------------
// CopyCheckedBoundFlags: If oldVN was recorded as a checked bound or checked
//   bound index, record newVN the same way.
//
// Arguments:
//   oldVN - conservative VN that a node or SSA def had
//   newVN - equivalent conservative VN that replaces it
//
// Notes:
//   Assertion prop and range check only reason about checked bounds they
//   know about, so use this when replacing a VN with an equivalent one.
//
void ValueNumStore::CopyCheckedBoundFlags(ValueNum oldVN, ValueNum newVN)
{
    if ((oldVN == newVN) || IsVNConstant(newVN))
    {
        return;
    }

    bool dummy;
    if (m_checkedBoundVNs.TryGetValue(oldVN, &dummy))
    {
        SetVNIsCheckedBound(newVN);
    }

    if (m_checkedBoundIndexVNs.TryGetValue(oldVN, &dummy))
    {
        SetVNIsCheckedBound(newVN, /* isIndex */ true);
    }
}

#ifdef FEATURE_HW_INTRINSICS
simd8_t GetConstantSimd8(ValueNumStore* vns, var_types baseType, ValueNum argVN)
{
    assert(vns->IsVNConstant(argVN));

    if (vns->TypeOfVN(argVN) == TYP_SIMD8)
    {
        return vns->GetConstantSimd8(argVN);
    }

    return BroadcastConstantToSimd<simd8_t>(vns, baseType, argVN);
}

simd12_t GetConstantSimd12(ValueNumStore* vns, var_types baseType, ValueNum argVN)
{
    assert(vns->IsVNConstant(argVN));

    if (vns->TypeOfVN(argVN) == TYP_SIMD12)
    {
        return vns->GetConstantSimd12(argVN);
    }

    return BroadcastConstantToSimd<simd12_t>(vns, baseType, argVN);
}

simd16_t GetConstantSimd16(ValueNumStore* vns, var_types baseType, ValueNum argVN)
{
    assert(vns->IsVNConstant(argVN));

    if (vns->TypeOfVN(argVN) == TYP_SIMD16)
    {
        return vns->GetConstantSimd16(argVN);
    }

    return BroadcastConstantToSimd<simd16_t>(vns, baseType, argVN);
}

#if defined(TARGET_XARCH)
simd32_t GetConstantSimd32(ValueNumStore* vns, var_types baseType, ValueNum argVN)
{
    assert(vns->IsVNConstant(argVN));

    if (vns->TypeOfVN(argVN) == TYP_SIMD32)
    {
        return vns->GetConstantSimd32(argVN);
    }

    return BroadcastConstantToSimd<simd32_t>(vns, baseType, argVN);
}

simd64_t GetConstantSimd64(ValueNumStore* vns, var_types baseType, ValueNum argVN)
{
    assert(vns->IsVNConstant(argVN));

    if (vns->TypeOfVN(argVN) == TYP_SIMD64)
    {
        return vns->GetConstantSimd64(argVN);
    }

    return BroadcastConstantToSimd<simd64_t>(vns, baseType, argVN);
}

#elif defined(TARGET_ARM64)
simdscalable_t GetConstantSimdScalable(ValueNumStore* vns, var_types baseType, ValueNum argVN)
{
    assert(vns->IsVNConstant(argVN));

    if (vns->TypeOfVN(argVN) == TYP_SIMD)
    {
        return vns->GetConstantSimdScalable(argVN);
    }

    return BroadcastConstantToSimdScalable(vns, baseType, argVN);
}

#endif // TARGET_XARCH

ValueNum EvaluateUnarySimd(
    ValueNumStore* vns, genTreeOps oper, bool scalar, var_types simdType, var_types baseType, ValueNum arg0VN)
{
    switch (simdType)
    {
        case TYP_SIMD8:
        {
            simd8_t arg0 = GetConstantSimd8(vns, baseType, arg0VN);

            simd8_t result = {};
            EvaluateUnarySimd<simd8_t>(oper, scalar, baseType, &result, arg0);
            return vns->VNForSimd8Con(result);
        }

        case TYP_SIMD12:
        {
            simd12_t arg0 = GetConstantSimd12(vns, baseType, arg0VN);

            simd12_t result = {};
            EvaluateUnarySimd<simd12_t>(oper, scalar, baseType, &result, arg0);
            return vns->VNForSimd12Con(result);
        }

        case TYP_SIMD16:
        {
            simd16_t arg0 = GetConstantSimd16(vns, baseType, arg0VN);

            simd16_t result = {};
            EvaluateUnarySimd<simd16_t>(oper, scalar, baseType, &result, arg0);
            return vns->VNForSimd16Con(result);
        }

#if defined(TARGET_XARCH)
        case TYP_SIMD32:
        {
            simd32_t arg0 = GetConstantSimd32(vns, baseType, arg0VN);

            simd32_t result = {};
            EvaluateUnarySimd<simd32_t>(oper, scalar, baseType, &result, arg0);
            return vns->VNForSimd32Con(result);
        }

        case TYP_SIMD64:
        {
            simd64_t arg0 = GetConstantSimd64(vns, baseType, arg0VN);

            simd64_t result = {};
            EvaluateUnarySimd<simd64_t>(oper, scalar, baseType, &result, arg0);
            return vns->VNForSimd64Con(result);
        }
#elif defined(TARGET_ARM64)
        case TYP_SIMD:
        {
            simdscalable_t arg0 = vns->GetConstantSimdScalable(arg0VN);

            simdscalable_t result = {};
            if (!TryEvaluateUnarySimdScalable(oper, scalar, baseType, &result, arg0))
            {
                return ValueNumStore::NoVN;
            }
            return vns->VNForSimdScalableCon(result);
        }
#endif // TARGET_XARCH

        default:
        {
            unreached();
        }
    }
}

ValueNum EvaluateBinarySimd(ValueNumStore* vns,
                            genTreeOps     oper,
                            bool           scalar,
                            var_types      simdType,
                            var_types      baseType,
                            ValueNum       arg0VN,
                            ValueNum       arg1VN)
{
    switch (simdType)
    {
        case TYP_SIMD8:
        {
            simd8_t arg0 = GetConstantSimd8(vns, baseType, arg0VN);
            simd8_t arg1 = GetConstantSimd8(vns, baseType, arg1VN);

            simd8_t result = {};
            EvaluateBinarySimd<simd8_t>(oper, scalar, baseType, &result, arg0, arg1);
            return vns->VNForSimd8Con(result);
        }

        case TYP_SIMD12:
        {
            simd12_t arg0 = GetConstantSimd12(vns, baseType, arg0VN);
            simd12_t arg1 = GetConstantSimd12(vns, baseType, arg1VN);

            simd12_t result = {};
            EvaluateBinarySimd<simd12_t>(oper, scalar, baseType, &result, arg0, arg1);
            return vns->VNForSimd12Con(result);
        }

        case TYP_SIMD16:
        {
            simd16_t arg0 = GetConstantSimd16(vns, baseType, arg0VN);
            simd16_t arg1 = GetConstantSimd16(vns, baseType, arg1VN);

            simd16_t result = {};
            EvaluateBinarySimd<simd16_t>(oper, scalar, baseType, &result, arg0, arg1);
            return vns->VNForSimd16Con(result);
        }

#if defined(TARGET_XARCH)
        case TYP_SIMD32:
        {
            simd32_t arg0 = GetConstantSimd32(vns, baseType, arg0VN);
            simd32_t arg1 = GetConstantSimd32(vns, baseType, arg1VN);

            simd32_t result = {};
            EvaluateBinarySimd<simd32_t>(oper, scalar, baseType, &result, arg0, arg1);
            return vns->VNForSimd32Con(result);
        }

        case TYP_SIMD64:
        {
            simd64_t arg0 = GetConstantSimd64(vns, baseType, arg0VN);
            simd64_t arg1 = GetConstantSimd64(vns, baseType, arg1VN);

            simd64_t result = {};
            EvaluateBinarySimd<simd64_t>(oper, scalar, baseType, &result, arg0, arg1);
            return vns->VNForSimd64Con(result);
        }
#elif defined(TARGET_ARM64)
        case TYP_SIMD:
        {
            simdscalable_t arg0 = vns->GetConstantSimdScalable(arg0VN);
            simdscalable_t arg1 = vns->GetConstantSimdScalable(arg1VN);

            simdscalable_t result = {};
            if (!TryEvaluateBinarySimdScalable(oper, scalar, baseType, &result, arg0, arg1))
            {
                return ValueNumStore::NoVN;
            }
            return vns->VNForSimdScalableCon(result);
        }
#endif // TARGET_XARCH

        default:
        {
            unreached();
        }
    }
}

template <typename TSimd>
ValueNum EvaluateSimdGetElement(ValueNumStore* vns, var_types baseType, const TSimd& arg0, int32_t arg1)
{
    switch (baseType)
    {
        case TYP_FLOAT:
        {
            float result = arg0.f32[arg1];
            return vns->VNForFloatCon(static_cast<float>(result));
        }

        case TYP_DOUBLE:
        {
            double result = arg0.f64[arg1];
            return vns->VNForDoubleCon(static_cast<double>(result));
        }

        case TYP_BYTE:
        {
            int8_t result = arg0.i8[arg1];
            return vns->VNForIntCon(static_cast<int32_t>(result));
        }

        case TYP_SHORT:
        {
            int16_t result = arg0.i16[arg1];
            return vns->VNForIntCon(static_cast<int32_t>(result));
        }

        case TYP_INT:
        {
            int32_t result = arg0.i32[arg1];
            return vns->VNForIntCon(static_cast<int32_t>(result));
        }

        case TYP_LONG:
        {
            int64_t result = arg0.i64[arg1];
            return vns->VNForLongCon(static_cast<int64_t>(result));
        }

        case TYP_UBYTE:
        {
            uint8_t result = arg0.u8[arg1];
            return vns->VNForIntCon(static_cast<int32_t>(result));
        }

        case TYP_USHORT:
        {
            uint16_t result = arg0.u16[arg1];
            return vns->VNForIntCon(static_cast<int32_t>(result));
        }

        case TYP_UINT:
        {
            uint32_t result = arg0.u32[arg1];
            return vns->VNForIntCon(static_cast<int32_t>(result));
        }

        case TYP_ULONG:
        {
            uint64_t result = arg0.u64[arg1];
            return vns->VNForLongCon(static_cast<int64_t>(result));
        }

        default:
        {
            unreached();
        }
    }
}

ValueNum EvaluateSimdGetElement(
    ValueNumStore* vns, var_types simdType, var_types baseType, ValueNum arg0VN, int32_t arg1)
{
    assert(vns->IsVNConstant(arg0VN));
    assert(simdType == vns->TypeOfVN(arg0VN));

#if defined(TARGET_ARM64)
    if (simdType == TYP_SIMD)
    {
        assert(arg1 == 0);

        simdscalable_t arg0 = vns->GetConstantSimdScalable(arg0VN);

        if (!arg0.CanBeEvaluatedAs(baseType))
        {
            return ValueNumStore::NoVN;
        }

        uint64_t value;

        if (arg0.IsZero())
        {
            value = 0;
        }
        else if (arg0.IsAllBitsSet())
        {
            value = SimdAllBitsSetForElementType(baseType);
        }
        else
        {
            value = arg0.gtSimdScalableIndex;
        }

        switch (baseType)
        {
            case TYP_FLOAT:
            {
                float result;
                memcpy(&result, &value, sizeof(result));
                return vns->VNForFloatCon(result);
            }
            case TYP_DOUBLE:
            {
                double result;
                memcpy(&result, &value, sizeof(result));
                return vns->VNForDoubleCon(result);
            }
            case TYP_BYTE:
                return vns->VNForIntCon(static_cast<int8_t>(value));
            case TYP_SHORT:
                return vns->VNForIntCon(static_cast<int16_t>(value));
            case TYP_INT:
                return vns->VNForIntCon(static_cast<int32_t>(value));
            case TYP_LONG:
                return vns->VNForLongCon(static_cast<int64_t>(value));
            case TYP_UBYTE:
                return vns->VNForIntCon(static_cast<uint8_t>(value));
            case TYP_USHORT:
                return vns->VNForIntCon(static_cast<uint16_t>(value));
            case TYP_UINT:
                return vns->VNForIntCon(static_cast<int32_t>(value));
            case TYP_ULONG:
                return vns->VNForLongCon(static_cast<int64_t>(value));
            default:
                unreached();
        }
    }
#endif // TARGET_ARM64

    assert(static_cast<uint32_t>(arg1) < GenTreeVecCon::ElementCount(genTypeSize(simdType), baseType));

    switch (simdType)
    {
        case TYP_SIMD8:
        {
            return EvaluateSimdGetElement<simd8_t>(vns, baseType, vns->GetConstantSimd8(arg0VN), arg1);
        }

        case TYP_SIMD12:
        {
            return EvaluateSimdGetElement<simd12_t>(vns, baseType, vns->GetConstantSimd12(arg0VN), arg1);
        }

        case TYP_SIMD16:
        {
            return EvaluateSimdGetElement<simd16_t>(vns, baseType, vns->GetConstantSimd16(arg0VN), arg1);
        }

#if defined(TARGET_XARCH)
        case TYP_SIMD32:
        {
            return EvaluateSimdGetElement<simd32_t>(vns, baseType, vns->GetConstantSimd32(arg0VN), arg1);
        }

        case TYP_SIMD64:
        {
            return EvaluateSimdGetElement<simd64_t>(vns, baseType, vns->GetConstantSimd64(arg0VN), arg1);
        }
#endif // TARGET_XARCH

        default:
        {
            unreached();
        }
    }
}

#if defined(FEATURE_MASKED_HW_INTRINSICS)
ValueNum EvaluateSimdCvtMaskToVector(ValueNumStore* vns, var_types simdType, var_types baseType, ValueNum arg0VN)
{
    simdmaskvalue_t arg0 = vns->GetConstantSimdMaskValue(arg0VN);

#if defined(TARGET_ARM64)
    if (arg0.IsScalable() && (simdType != TYP_SIMD))
    {
        simd16_t result = {};
        if ((simdType == TYP_SIMD16) && TryEvaluateSimdCvtScalableMaskToFixedVector(baseType, &result, arg0.scalable))
        {
            return vns->VNForSimd16Con(result);
        }
        return ValueNumStore::NoVN;
    }
#endif // TARGET_ARM64

    switch (simdType)
    {
#if defined(TARGET_ARM64)
        case TYP_SIMD:
        {
            if (!arg0.IsScalable())
            {
                return ValueNumStore::NoVN;
            }

            simdscalable_t result = {};
            if (!EvaluateSimdCvtScalableMaskToVector(baseType, &result, arg0.scalable))
            {
                return ValueNumStore::NoVN;
            }

            return vns->VNForSimdScalableCon(result);
        }
#endif // TARGET_ARM64

        case TYP_SIMD8:
        {
            simd8_t result = {};
            EvaluateSimdCvtMaskToVector<simd8_t>(baseType, &result, arg0.fixed);
            return vns->VNForSimd8Con(result);
        }

        case TYP_SIMD12:
        {
            simd12_t result = {};
            EvaluateSimdCvtMaskToVector<simd12_t>(baseType, &result, arg0.fixed);
            return vns->VNForSimd12Con(result);
        }

        case TYP_SIMD16:
        {
            simd16_t result = {};
            EvaluateSimdCvtMaskToVector<simd16_t>(baseType, &result, arg0.fixed);
            return vns->VNForSimd16Con(result);
        }

#if defined(TARGET_XARCH)
        case TYP_SIMD32:
        {
            simd32_t result = {};
            EvaluateSimdCvtMaskToVector<simd32_t>(baseType, &result, arg0.fixed);
            return vns->VNForSimd32Con(result);
        }

        case TYP_SIMD64:
        {
            simd64_t result = {};
            EvaluateSimdCvtMaskToVector<simd64_t>(baseType, &result, arg0.fixed);
            return vns->VNForSimd64Con(result);
        }
#endif // TARGET_XARCH

        default:
        {
            unreached();
        }
    }
}

ValueNum EvaluateSimdCvtVectorToMask(
    Compiler* compiler, ValueNumStore* vns, var_types simdType, var_types baseType, ValueNum arg0VN)
{
#if defined(TARGET_XARCH)
    simdmask_t result = {};
#endif

    switch (simdType)
    {
#if defined(TARGET_ARM64)
        case TYP_SIMD8:
        case TYP_SIMD12:
            return ValueNumStore::NoVN;

        case TYP_SIMD16:
        {
            simdmaskscalable_t result = {};
            if (!compiler->compExactlyDependsOn(InstructionSet_VectorT128) ||
                !TryEvaluateSimdCvtFixedVectorToScalableMask(baseType, &result, vns->GetConstantSimd16(arg0VN)))
            {
                return ValueNumStore::NoVN;
            }

            return vns->VNForSimdMaskScalableCon(result);
        }

        case TYP_SIMD:
        {
            simdscalable_t     arg0              = vns->GetConstantSimdScalable(arg0VN);
            simdmaskscalable_t scalableMaskValue = {};
            if (!EvaluateSimdCvtScalableVectorToMask(baseType, &scalableMaskValue, arg0))
            {
                return ValueNumStore::NoVN;
            }

            return vns->VNForSimdMaskScalableCon(scalableMaskValue);
        }
#elif defined(TARGET_XARCH)
        case TYP_SIMD8:
        {
            simd8_t arg0 = GetConstantSimd8(vns, baseType, arg0VN);
            EvaluateSimdCvtVectorToMask<simd8_t>(baseType, &result, arg0);
            break;
        }

        case TYP_SIMD12:
        {
            simd12_t arg0 = GetConstantSimd12(vns, baseType, arg0VN);
            EvaluateSimdCvtVectorToMask<simd12_t>(baseType, &result, arg0);
            break;
        }

        case TYP_SIMD16:
        {
            simd16_t arg0 = GetConstantSimd16(vns, baseType, arg0VN);
            EvaluateSimdCvtVectorToMask<simd16_t>(baseType, &result, arg0);
            break;
        }

        case TYP_SIMD32:
        {
            simd32_t arg0 = GetConstantSimd32(vns, baseType, arg0VN);
            EvaluateSimdCvtVectorToMask<simd32_t>(baseType, &result, arg0);
            break;
        }

        case TYP_SIMD64:
        {
            simd64_t arg0 = GetConstantSimd64(vns, baseType, arg0VN);
            EvaluateSimdCvtVectorToMask<simd64_t>(baseType, &result, arg0);
            break;
        }
#endif // TARGET_XARCH

        default:
        {
            unreached();
        }
    }

#if defined(TARGET_XARCH)
    return vns->VNForSimdMaskCon(result);
#endif
}
#endif // FEATURE_MASKED_HW_INTRINSICS

ValueNum ValueNumStore::EvalHWIntrinsicFunUnary(GenTreeHWIntrinsic* tree,
                                                VNFunc              func,
                                                ValueNum            arg0VN,
                                                ValueNum            resultTypeVN)
{
    var_types      type     = tree->TypeGet();
    var_types      baseType = tree->GetSimdBaseType();
    unsigned       simdSize = tree->GetSimdSize();
    NamedIntrinsic ni       = tree->GetHWIntrinsicId();

    if (IsVNConstant(arg0VN))
    {
        bool       isScalar = false;
        genTreeOps oper     = tree->GetOperForHWIntrinsicId(&isScalar);

        if (oper != GT_NONE)
        {
#if defined(FEATURE_MASKED_HW_INTRINSICS)
            if (varTypeIsMask(type))
            {
                simdmaskvalue_t arg0 = GetConstantSimdMaskValue(arg0VN);

#if defined(TARGET_ARM64)
                if (arg0.IsScalable())
                {
                    return VNForFunc(type, func, arg0VN, resultTypeVN);
                }
#endif // TARGET_ARM64

                simdmask_t result = {};
                EvaluateUnaryMask(oper, isScalar, baseType, simdSize, &result, arg0.fixed);
                return VNForSimdMaskCon(result);
            }
#endif // FEATURE_MASKED_HW_INTRINSICS
            ValueNum resultVN = EvaluateUnarySimd(this, oper, isScalar, type, baseType, arg0VN);
            if (resultVN != NoVN)
            {
                return resultVN;
            }

            return VNForFunc(type, func, arg0VN, resultTypeVN);
        }
        else if (tree->OperIsConvertMaskToVector())
        {
#if defined(FEATURE_MASKED_HW_INTRINSICS)
            ValueNum resultVN = EvaluateSimdCvtMaskToVector(this, type, baseType, arg0VN);
            if (resultVN != NoVN)
            {
                return resultVN;
            }

            return VNForFunc(type, func, arg0VN, resultTypeVN);
#else
            unreached();
#endif // !defined(FEATURE_MASKED_HW_INTRINSICS)
        }
        else if (tree->OperIsConvertVectorToMask())
        {
#if defined(FEATURE_MASKED_HW_INTRINSICS)
            var_types simdType = Compiler::getSIMDTypeForSize(simdSize);
            ValueNum  resultVN = EvaluateSimdCvtVectorToMask(m_compiler, this, simdType, baseType, arg0VN);
            if (resultVN != NoVN)
            {
                return resultVN;
            }

            return VNForFunc(type, func, arg0VN, resultTypeVN);
#else
            unreached();
#endif // !defined(FEATURE_MASKED_HW_INTRINSICS)
        }

        switch (ni)
        {
            case NI_Vector_ExtractMostSignificantBits:
#if defined(TARGET_XARCH)
            case NI_X86Base_MoveMask:
            case NI_AVX_MoveMask:
            case NI_AVX2_MoveMask:
#elif defined(TARGET_WASMARCH)
            case NI_PackedSimd_Bitmask:
#endif
            {

#if defined(FEATURE_MASKED_HW_INTRINSICS) || defined(TARGET_WASMARCH)
                simdmask_t simdMaskVal;

                switch (simdSize)
                {
                    case 8:
                    {
                        simd8_t arg0 = GetConstantSimd8(arg0VN);
                        EvaluateExtractMSB<simd8_t>(baseType, &simdMaskVal, arg0);
                        break;
                    }

                    case 16:
                    {
                        simd16_t arg0 = GetConstantSimd16(arg0VN);
                        EvaluateExtractMSB<simd16_t>(baseType, &simdMaskVal, arg0);
                        break;
                    }

#if defined(TARGET_XARCH)
                    case 32:
                    {
                        simd32_t arg0 = GetConstantSimd32(arg0VN);
                        EvaluateExtractMSB<simd32_t>(baseType, &simdMaskVal, arg0);
                        break;
                    }
#endif // TARGET_XARCH

                    default:
                    {
                        unreached();
                    }
                }

                uint32_t elemCount = simdSize / genTypeSize(baseType);
                uint64_t mask      = simdMaskVal.GetRawBits() & simdmask_t::GetBitMask(elemCount);

                assert(varTypeIsInt(type));
                assert(elemCount <= 32);

                return VNForIntCon(static_cast<int32_t>(mask));
#endif // FEATURE_MASKED_HW_INTRINSICS || TARGET_WASMARCH
            }

#ifdef TARGET_XARCH
            case NI_AVX512_MoveMask:
            {
                simdmask_t arg0 = GetConstantSimdMask(arg0VN);

                uint32_t elemCount = simdSize / genTypeSize(baseType);
                uint64_t mask      = arg0.GetRawBits() & simdmask_t::GetBitMask(elemCount);

                if (varTypeIsInt(type))
                {
                    assert(elemCount <= 32);
                    return VNForIntCon(static_cast<int32_t>(mask));
                }
                else
                {
                    assert(varTypeIsLong(type));
                    return VNForLongCon(static_cast<int64_t>(mask));
                }
            }
#endif // TARGET_XARCH

#if defined(TARGET_ARM64)
            case NI_ArmBase_LeadingZeroCount:
#elif defined(TARGET_XARCH)
            case NI_AVX2_LeadingZeroCount:
#endif
            {
                assert(!varTypeIsSmall(type) && !varTypeIsLong(type));

                int32_t  value  = GetConstantInt32(arg0VN);
                uint32_t result = BitOperations::LeadingZeroCount(static_cast<uint32_t>(value));

                return VNForIntCon(static_cast<int32_t>(result));
            }

#ifdef TARGET_ARM64
            case NI_ArmBase_Arm64_LeadingZeroCount:
            {
                assert(varTypeIsInt(type));

                int64_t  value  = GetConstantInt64(arg0VN);
                uint32_t result = BitOperations::LeadingZeroCount(static_cast<uint64_t>(value));

                return VNForIntCon(static_cast<int32_t>(result));
            }
#elif defined(TARGET_XARCH)
            case NI_AVX2_X64_LeadingZeroCount:
            {
                assert(varTypeIsLong(type));

                int64_t  value  = GetConstantInt64(arg0VN);
                uint32_t result = BitOperations::LeadingZeroCount(static_cast<uint64_t>(value));

                return VNForLongCon(static_cast<int64_t>(result));
            }
#elif defined(TARGET_WASMARCH)

#endif // !TARGET_XARCH && !TARGET_ARM64

#if defined(TARGET_ARM64)
            case NI_ArmBase_ReverseElementBits:
            {
                assert(!varTypeIsSmall(type) && !varTypeIsLong(type));

                int32_t  value  = GetConstantInt32(arg0VN);
                uint32_t result = BitOperations::ReverseBits(static_cast<uint32_t>(value));

                return VNForIntCon(static_cast<uint32_t>(result));
            }

            case NI_ArmBase_Arm64_ReverseElementBits:
            {
                assert(varTypeIsLong(type));

                int64_t  value  = GetConstantInt64(arg0VN);
                uint64_t result = BitOperations::ReverseBits(static_cast<uint64_t>(value));

                return VNForLongCon(static_cast<int64_t>(result));
            }

            case NI_Vector_ToVector128:
            case NI_Vector_ToVector128Unsafe:
            {
                simd16_t result = {};
                result.v64[0]   = GetConstantSimd8(arg0VN);
                return VNForSimd16Con(result);
            }

            case NI_Vector_GetLower:
            {
                if (type == TYP_SIMD16)
                {
                    simd16_t result = GetConstantSimdScalable(arg0VN).GetLower128();
                    return VNForSimd16Con(result);
                }

                simd8_t result = GetConstantSimd16(arg0VN).v64[0];
                return VNForSimd8Con(result);
            }

            case NI_Vector_GetUpper:
            {
                simd8_t result = GetConstantSimd16(arg0VN).v64[1];
                return VNForSimd8Con(result);
            }
#endif // TARGET_ARM64

#if defined(TARGET_XARCH)
            case NI_AVX512_LeadingZeroCount:
            {
                return EvaluateUnarySimd(this, GT_LZCNT, /* scalar */ false, type, baseType, arg0VN);
            }

            case NI_AVX2_TrailingZeroCount:
            {
                assert(!varTypeIsSmall(type) && !varTypeIsLong(type));

                int32_t  value  = GetConstantInt32(arg0VN);
                uint32_t result = BitOperations::TrailingZeroCount(static_cast<uint32_t>(value));

                return VNForIntCon(static_cast<int32_t>(result));
            }

            case NI_AVX2_X64_TrailingZeroCount:
            {
                assert(varTypeIsLong(type));

                int64_t  value  = GetConstantInt64(arg0VN);
                uint32_t result = BitOperations::TrailingZeroCount(static_cast<uint64_t>(value));

                return VNForLongCon(static_cast<int64_t>(result));
            }

            case NI_X86Base_PopCount:
            {
                assert(!varTypeIsSmall(type) && !varTypeIsLong(type));

                int32_t  value  = GetConstantInt32(arg0VN);
                uint32_t result = BitOperations::PopCount(static_cast<uint32_t>(value));

                return VNForIntCon(static_cast<int32_t>(result));
            }

            case NI_X86Base_X64_PopCount:
            {
                assert(varTypeIsLong(type));

                int64_t  value  = GetConstantInt64(arg0VN);
                uint32_t result = BitOperations::PopCount(static_cast<uint64_t>(value));

                return VNForLongCon(static_cast<int64_t>(result));
            }

            case NI_X86Base_BitScanForward:
            {
                assert(!varTypeIsSmall(type) && !varTypeIsLong(type));
                int32_t value = GetConstantInt32(arg0VN);

                if (value == 0)
                {
                    // bsf is undefined for 0
                    break;
                }

                uint32_t result = BitOperations::BitScanForward(static_cast<uint32_t>(value));
                return VNForIntCon(static_cast<int32_t>(result));
            }

            case NI_X86Base_X64_BitScanForward:
            {
                assert(varTypeIsLong(type));
                int64_t value = GetConstantInt64(arg0VN);

                if (value == 0)
                {
                    // bsf is undefined for 0
                    break;
                }

                uint32_t result = BitOperations::BitScanForward(static_cast<uint64_t>(value));
                return VNForLongCon(static_cast<int64_t>(result));
            }

            case NI_X86Base_BitScanReverse:
            {
                assert(!varTypeIsSmall(type) && !varTypeIsLong(type));
                int32_t value = GetConstantInt32(arg0VN);

                if (value == 0)
                {
                    // bsr is undefined for 0
                    break;
                }

                uint32_t result = BitOperations::BitScanReverse(static_cast<uint32_t>(value));
                return VNForIntCon(static_cast<int32_t>(result));
            }

            case NI_X86Base_X64_BitScanReverse:
            {
                assert(varTypeIsLong(type));
                int64_t value = GetConstantInt64(arg0VN);

                if (value == 0)
                {
                    // bsr is undefined for 0
                    break;
                }

                uint32_t result = BitOperations::BitScanReverse(static_cast<uint64_t>(value));
                return VNForLongCon(static_cast<int64_t>(result));
            }

            case NI_Vector_ToVector256:
            case NI_Vector_ToVector256Unsafe:
            {
                simd32_t result = {};
                result.v128[0]  = GetConstantSimd16(arg0VN);
                return VNForSimd32Con(result);
            }

            case NI_Vector_ToVector512:
            case NI_Vector_ToVector512Unsafe:
            {
                simd64_t result = {};

                if (simdSize == 16)
                {
                    result.v128[0] = GetConstantSimd16(arg0VN);
                }
                else
                {
                    assert(simdSize == 32);
                    result.v256[0] = GetConstantSimd32(arg0VN);
                }
                return VNForSimd64Con(result);
            }

            case NI_Vector_GetLower:
            {
                if (simdSize == 64)
                {
                    simd32_t result = GetConstantSimd64(arg0VN).v256[0];
                    return VNForSimd32Con(result);
                }
                else
                {
                    assert(simdSize == 32);
                    simd16_t result = GetConstantSimd32(arg0VN).v128[0];
                    return VNForSimd16Con(result);
                }
            }

            case NI_Vector_GetUpper:
            {
                if (simdSize == 64)
                {
                    simd32_t result = GetConstantSimd64(arg0VN).v256[1];
                    return VNForSimd32Con(result);
                }
                else
                {
                    assert(simdSize == 32);
                    simd16_t result = GetConstantSimd32(arg0VN).v128[1];
                    return VNForSimd16Con(result);
                }
            }

            case NI_Vector_GetLower128:
            {
                simd16_t result = GetConstantSimd64(arg0VN).v128[0];
                return VNForSimd16Con(result);
            }
#endif // TARGET_XARCH

            case NI_Vector_AsVector2:
            {
                simd8_t result = GetConstantSimd16(arg0VN).v64[0];
                return VNForSimd8Con(result);
            }

            case NI_Vector_AsVector3:
            {
                simd12_t result = {};
                simd16_t vector = GetConstantSimd16(arg0VN);

                result.f32[0] = vector.f32[0];
                result.f32[1] = vector.f32[1];
                result.f32[2] = vector.f32[2];

                return VNForSimd12Con(result);
            }

            case NI_Vector_AsVector128Unsafe:
            {
                if (TypeOfVN(arg0VN) == TYP_SIMD8)
                {
                    simd16_t result = {};
                    result.v64[0]   = GetConstantSimd8(arg0VN);
                    return VNForSimd16Con(result);
                }
                else
                {
                    assert(TypeOfVN(arg0VN) == TYP_SIMD12);

                    simd16_t result = {};
                    simd12_t vector = GetConstantSimd12(arg0VN);

                    result.f32[0] = vector.f32[0];
                    result.f32[1] = vector.f32[1];
                    result.f32[2] = vector.f32[2];

                    return VNForSimd16Con(result);
                }
            }

            case NI_Vector_ToScalar:
            {
                ValueNum resultVN = EvaluateSimdGetElement(this, TypeOfVN(arg0VN), baseType, arg0VN, 0);
                if (resultVN != NoVN)
                {
                    return resultVN;
                }
                break;
            }

            default:
                break;
        }
    }

    return VNForFunc(type, func, arg0VN, resultTypeVN);
}

ValueNum ValueNumStore::EvalHWIntrinsicFunBinary(
    GenTreeHWIntrinsic* tree, VNFunc func, ValueNum arg0VN, ValueNum arg1VN, ValueNum resultTypeVN)
{
    var_types      type     = tree->TypeGet();
    var_types      baseType = tree->GetSimdBaseType();
    unsigned       simdSize = tree->GetSimdSize();
    NamedIntrinsic ni       = tree->GetHWIntrinsicId();

    ValueNum cnsVN = NoVN;
    ValueNum argVN = NoVN;

    if (IsVNConstant(arg0VN))
    {
        cnsVN = arg0VN;

        if (!IsVNConstant(arg1VN))
        {
            argVN = arg1VN;
        }
    }
    else
    {
        argVN = arg0VN;

        if (IsVNConstant(arg1VN))
        {
            cnsVN = arg1VN;
        }
    }

    if (argVN == NoVN)
    {
        assert(IsVNConstant(arg0VN) && IsVNConstant(arg1VN));

        bool       isScalar = false;
        genTreeOps oper     = tree->GetOperForHWIntrinsicId(&isScalar);

        if (oper != GT_NONE)
        {
            // We shouldn't find AND_NOT, OR_NOT or XOR_NOT nodes since it should only be produced in lowering
            assert((oper != GT_AND_NOT) && (oper != GT_OR_NOT) && (oper != GT_XOR_NOT));

#if defined(FEATURE_MASKED_HW_INTRINSICS)
            if (varTypeIsMask(type))
            {
                if (varTypeIsMask(TypeOfVN(arg0VN)))
                {
                    simdmaskvalue_t arg0 = GetConstantSimdMaskValue(arg0VN);
                    simdmaskvalue_t arg1 = GetConstantSimdMaskValue(arg1VN);

#if defined(TARGET_ARM64)
                    if (arg0.IsScalable() || arg1.IsScalable())
                    {
                        return VNForFunc(type, func, arg0VN, arg1VN, resultTypeVN);
                    }
#endif // TARGET_ARM64

                    simdmask_t result = {};
                    EvaluateBinaryMask(oper, isScalar, baseType, simdSize, &result, arg0.fixed, arg1.fixed);
                    return VNForSimdMaskCon(result);
                }
                else
                {
                    var_types simdType   = Compiler::getSIMDTypeForSize(simdSize);
                    ValueNum  simdResult = EvaluateBinarySimd(this, oper, isScalar, simdType, baseType, arg0VN, arg1VN);
                    if (simdResult != NoVN)
                    {
                        ValueNum resultVN =
                            EvaluateSimdCvtVectorToMask(m_compiler, this, simdType, baseType, simdResult);
                        if (resultVN != NoVN)
                        {
                            return resultVN;
                        }
                    }

                    return VNForFunc(type, func, arg0VN, arg1VN, resultTypeVN);
                }
            }
#endif // FEATURE_MASKED_HW_INTRINSICS

            if ((oper == GT_LSH) || (oper == GT_RSH) || (oper == GT_RSZ))
            {
#if defined(TARGET_XARCH)
                if (TypeOfVN(arg1VN) == TYP_SIMD16)
                {
                    if (!HWIntrinsicInfo::IsVariableShift(ni))
                    {
                        // The xarch shift instructions support taking the shift amount as
                        // a simd16, in which case they take the shift amount from the lower
                        // 64-bits.

                        uint64_t shiftAmount = GetConstantSimd16(arg1VN).u64[0];
                        if (shiftAmount >= (static_cast<uint64_t>(genTypeSize(baseType)) * BITS_PER_BYTE))
                        {
                            // Set to -1 to indicate an explicit overshift
                            shiftAmount = -1;
                        }

                        if (genTypeSize(baseType) != 8)
                        {
                            arg1VN = VNForIntCon(static_cast<int32_t>(shiftAmount));
                        }
                        else
                        {
                            arg1VN = VNForLongCon(static_cast<int64_t>(shiftAmount));
                        }
                    }
                }
#elif defined(TARGET_ARM64)
                var_types auxType = tree->GetAuxiliaryType();
                if (auxType != TYP_UNKNOWN && genTypeSize(auxType) != genTypeSize(baseType))
                {
                    // Handle the "wide elements" variant of shift, where arg1 is a vector of ulongs,
                    // which is looped over to read the shift values. The values can safely be narrowed
                    // to the result type.
                    assert(auxType == TYP_ULONG);
                    assert(tree->TypeIs(TYP_SIMD16));

                    simd16_t arg1 = GetConstantSimd16(arg1VN);

                    simd16_t result = {};
                    NarrowAndDuplicateSimdLong<simd16_t>(baseType, &result, arg1);
                    arg1VN = VNForSimd16Con(result);
                }
#endif // TARGET_XARCH
            }

            ValueNum resultVN = EvaluateBinarySimd(this, oper, isScalar, type, baseType, arg0VN, arg1VN);
            if (resultVN != NoVN)
            {
                return resultVN;
            }

            return VNForFunc(type, func, arg0VN, arg1VN, resultTypeVN);
        }

        switch (ni)
        {
            case NI_Vector_GetElement:
            {
                var_types simdType = TypeOfVN(arg0VN);
                int32_t   index    = GetConstantInt32(arg1VN);

                if (static_cast<uint32_t>(index) >= GenTreeVecCon::ElementCount(genTypeSize(simdType), baseType))
                {
                    // Nothing to fold for out of range indexes
                    break;
                }

                ValueNum resultVN = EvaluateSimdGetElement(this, simdType, baseType, arg0VN, index);
                if (resultVN != NoVN)
                {
                    return resultVN;
                }
                break;
            }

#if defined(TARGET_ARM64)
            case NI_AdvSimd_MultiplyByScalar:
            case NI_AdvSimd_Arm64_MultiplyByScalar:
            {
                // MultiplyByScalar takes a vector as the second operand but only utilizes element 0
                // We need to extract it and then functionally broadcast it up for the evaluation to
                // work as expected.

                arg1VN = EvaluateSimdGetElement(this, TYP_SIMD8, baseType, arg1VN, 0);
                return EvaluateBinarySimd(this, GT_MUL, /* scalar */ false, type, baseType, arg0VN, arg1VN);
            }

            case NI_Vector_WithLower:
            {
                simd16_t result = GetConstantSimd16(arg0VN);
                result.v64[0]   = GetConstantSimd8(arg1VN);
                return VNForSimd16Con(result);
            }

            case NI_Vector_WithUpper:
            {
                simd16_t result = GetConstantSimd16(arg0VN);
                result.v64[1]   = GetConstantSimd8(arg1VN);
                return VNForSimd16Con(result);
            }
#endif // TARGET_ARM64

#if defined(TARGET_XARCH)
            case NI_Vector_WithLower:
            {
                if (simdSize == 64)
                {
                    simd64_t result = GetConstantSimd64(arg0VN);
                    result.v256[0]  = GetConstantSimd32(arg1VN);
                    return VNForSimd64Con(result);
                }
                else
                {
                    assert(simdSize == 32);
                    simd32_t result = GetConstantSimd32(arg0VN);
                    result.v128[0]  = GetConstantSimd16(arg1VN);
                    return VNForSimd32Con(result);
                }
            }

            case NI_Vector_WithUpper:
            {
                if (simdSize == 64)
                {
                    simd64_t result = GetConstantSimd64(arg0VN);
                    result.v256[1]  = GetConstantSimd32(arg1VN);
                    return VNForSimd64Con(result);
                }
                else
                {
                    assert(simdSize == 32);
                    simd32_t result = GetConstantSimd32(arg0VN);
                    result.v128[1]  = GetConstantSimd16(arg1VN);
                    return VNForSimd32Con(result);
                }
            }
#endif // TARGET_XARCH

            default:
                break;
        }
    }
    else if (cnsVN != NoVN)
    {
        bool       isScalar = false;
        genTreeOps oper     = tree->GetOperForHWIntrinsicId(&isScalar);

        // We shouldn't find AND_NOT nodes since it should only be produced in lowering
        assert((oper != GT_AND_NOT) && (oper != GT_OR_NOT) && (oper != GT_XOR_NOT));

        if (isScalar)
        {
            // We don't support folding for scalars when only one input is constant
            // because it means one value is computed and the remaining values are
            // either zeroed or preserved based on the underlying target architecture
            oper = GT_NONE;
        }

        switch (oper)
        {
            case GT_ADD:
            {
                if (varTypeIsFloating(baseType))
                {
                    // Handle `x + NaN == NaN` and `NaN + x == NaN`
                    // This is safe for all floats since we do not fault for sNaN

                    if (VNIsVectorNaN(type, baseType, cnsVN))
                    {
                        return cnsVN;
                    }

                    // Handle `x + -0 == x` and `-0 + x == x`

                    if (VNIsVectorNegativeZero(type, baseType, cnsVN))
                    {
                        return argVN;
                    }

                    // We cannot handle `x + 0 == x` or `0 + x == x` since `-0 + 0 == 0`
                    break;
                }

                // Handle `x + 0 == x` and `0 + x == x`
                ValueNum zeroVN = VNZeroForType(type);

                if (cnsVN == zeroVN)
                {
                    return argVN;
                }
                break;
            }

            case GT_AND:
            {
                // Handle `x & 0 == 0` and `0 & x == 0`
                ValueNum zeroVN = VNZeroForType(type);

                if (cnsVN == zeroVN)
                {
                    return zeroVN;
                }

                // Handle `x & AllBitsSet == x` and `AllBitsSet & x == x`
                ValueNum allBitsVN = VNAllBitsForType(type, simdSize);

                if (cnsVN == allBitsVN)
                {
                    return argVN;
                }
                break;
            }

            case GT_DIV:
            {
                if (varTypeIsFloating(baseType))
                {
                    // Handle `x / NaN == NaN` and `NaN / x == NaN`
                    // This is safe for all floats since we do not fault for sNaN

                    if (VNIsVectorNaN(type, baseType, cnsVN))
                    {
                        return cnsVN;
                    }
                }

                // Handle `x / 1 == x`.
                // This is safe for all floats since we do not fault for sNaN
                ValueNum oneVN;

                if (varTypeIsSIMD(TypeOfVN(arg1VN)))
                {
                    oneVN = VNOneForSimdType(type, baseType);
                }
                else
                {
                    oneVN = VNOneForType(baseType);
                }

                if (arg1VN == oneVN)
                {
                    return arg0VN;
                }
                break;
            }

            case GT_EQ:
            {
                if (varTypeIsFloating(baseType))
                {
                    // Handle `(x == NaN) == false` and `(NaN == x) == false` for floating-point types
                    var_types simdType = Compiler::getSIMDTypeForSize(simdSize);

                    if (VNIsVectorNaN(simdType, baseType, cnsVN))
                    {
                        return VNZeroForType(type);
                    }
                }
                else if (cnsVN == VNAllBitsForType(type, simdSize))
                {
                    // Handle `Equals(PerElementMask, AllBitsSet)` and `Equals(AllBitsSet, PerElementMask)` for
                    // integrals
                    if (IsVectorPerElementMask(argVN, baseType, simdSize))
                    {
                        // We are comparing something that is known per element to be either
                        // AllBitsSet or Zero, with AllBitsSet.
                        //
                        // In such a case:
                        // * `AllBitsSet == AllBitsSet` is true and so produces `AllBitsSet`
                        // * `AllBitsSet == Zero` is false and so produces `Zero`
                        //
                        // This means that we are not changing anything and can just return
                        // the per element mask

                        return argVN;
                    }
                }
                break;
            }

            case GT_GT:
            {
                var_types simdType = Compiler::getSIMDTypeForSize(simdSize);

                if (varTypeIsUnsigned(baseType))
                {
                    // Handle `(0 > x) == false` for unsigned types.
                    if ((cnsVN == arg0VN) && (cnsVN == VNZeroForType(simdType)))
                    {
                        return VNZeroForType(type);
                    }
                }
                else if (varTypeIsFloating(baseType))
                {
                    // Handle `(x > NaN) == false` and `(NaN > x) == false` for floating-point types
                    if (VNIsVectorNaN(simdType, baseType, cnsVN))
                    {
                        return VNZeroForType(type);
                    }
                }
                break;
            }

            case GT_GE:
            {
                var_types simdType = Compiler::getSIMDTypeForSize(simdSize);

                if (varTypeIsUnsigned(baseType))
                {
                    // Handle `x >= 0 == true` for unsigned types.
                    if ((cnsVN == arg1VN) && (cnsVN == VNZeroForType(simdType)))
                    {
                        unsigned elementCount = simdSize / genTypeSize(baseType);
                        return VNAllBitsForType(type, elementCount);
                    }
                }
                else if (varTypeIsFloating(baseType))
                {
                    // Handle `(x >= NaN) == false` and `(NaN >= x) == false` for floating-point types
                    if (VNIsVectorNaN(simdType, baseType, cnsVN))
                    {
                        return VNZeroForType(type);
                    }
                }
                break;
            }

            case GT_LT:
            {
                var_types simdType = Compiler::getSIMDTypeForSize(simdSize);

                if (varTypeIsUnsigned(baseType))
                {
                    // Handle `x < 0 == false` for unsigned types.
                    if ((cnsVN == arg1VN) && (cnsVN == VNZeroForType(simdType)))
                    {
                        return VNZeroForType(type);
                    }
                }
                else if (varTypeIsFloating(baseType))
                {
                    // Handle `(x < NaN) == false` and `(NaN < x) == false` for floating-point types
                    if (VNIsVectorNaN(simdType, baseType, cnsVN))
                    {
                        return VNZeroForType(type);
                    }
                }
                break;
            }

            case GT_LE:
            {
                var_types simdType = Compiler::getSIMDTypeForSize(simdSize);

                if (varTypeIsUnsigned(baseType))
                {
                    // Handle `0 <= x == true` for unsigned types.
                    if ((cnsVN == arg0VN) && (cnsVN == VNZeroForType(simdType)))
                    {
                        unsigned elementCount = simdSize / genTypeSize(baseType);
                        return VNAllBitsForType(type, elementCount);
                    }
                }
                else if (varTypeIsFloating(baseType))
                {
                    // Handle `(x <= NaN) == false` and `(NaN <= x) == false` for floating-point types
                    if (VNIsVectorNaN(simdType, baseType, cnsVN))
                    {
                        return VNZeroForType(type);
                    }
                }
                break;
            }

            case GT_MUL:
            {
                if (!varTypeIsFloating(baseType))
                {
                    // Handle `x * 0 == 0` and `0 * x == 0`
                    // Not safe for floating-point when x == -0.0, NaN, +Inf, -Inf
                    ValueNum zeroVN = VNZeroForType(TypeOfVN(cnsVN));

                    if (cnsVN == zeroVN)
                    {
                        return zeroVN;
                    }
                }
                else
                {
                    // Handle `x * NaN == NaN` and `NaN * x == NaN`
                    // This is safe for all floats since we do not fault for sNaN

                    if (VNIsVectorNaN(type, baseType, cnsVN))
                    {
                        return cnsVN;
                    }

                    // We cannot handle `x *  0 ==  0` or ` 0 * x ==  0` since `-0 *  0 == -0`
                    // We cannot handle `x * -0 == -0` or `-0 * x == -0` since `-0 * -0 ==  0`
                }

                // Handle `x * 1 == x` and `1 * x == x`
                // This is safe for all floats since we do not fault for sNaN
                ValueNum oneVN;

                if (varTypeIsSIMD(TypeOfVN(cnsVN)))
                {
                    oneVN = VNOneForSimdType(type, baseType);
                }
                else
                {
                    oneVN = VNOneForType(baseType);
                }

                if (cnsVN == oneVN)
                {
                    return argVN;
                }
                break;
            }

            case GT_NE:
            {
                var_types simdType = Compiler::getSIMDTypeForSize(simdSize);

                if (varTypeIsFloating(baseType))
                {
                    // Handle `(x != NaN) == true` and `(NaN != x) == true` for floating-point types
                    if (VNIsVectorNaN(simdType, baseType, cnsVN))
                    {
                        unsigned elementCount = simdSize / genTypeSize(baseType);
                        return VNAllBitsForType(type, elementCount);
                    }
                }
                else if (cnsVN == VNZeroForType(type))
                {
                    // Handle `(Mask != Zero) == Mask` and `(Zero != Mask) == Mask` for integral types
                    if (IsVectorPerElementMask(argVN, baseType, simdSize))
                    {
                        // We are comparing something that is known per element to be either
                        // AllBitsSet or Zero, with Zero.
                        //
                        // In such a case:
                        // * `AllBitsSet != Zero` is true and so produces `AllBitsSet`
                        // * `Zero != Zero` is false and so produces `Zero`
                        //
                        // This means that we are not changing anything and can just return
                        // the per element mask

                        return argVN;
                    }
                }
                break;
            }

            case GT_OR:
            {
                // Handle `x | 0 == x` and `0 | x == x`
                ValueNum zeroVN = VNZeroForType(type);

                if (cnsVN == zeroVN)
                {
                    return argVN;
                }

                // Handle `x | ~0 == ~0` and `~0 | x== ~0`
                ValueNum allBitsVN = VNAllBitsForType(type, simdSize);

                if (cnsVN == allBitsVN)
                {
                    return allBitsVN;
                }
                break;
            }

            case GT_ROL:
            case GT_ROR:
            case GT_LSH:
            case GT_RSH:
            case GT_RSZ:
            {
                // Handle `x rol 0 == x` and `0 rol x == 0`
                // Handle `x ror 0 == x` and `0 ror x == 0`
                // Handle `x <<  0 == x` and `0 <<  x == 0`
                // Handle `x >>  0 == x` and `0 >>  x == 0`
                // Handle `x >>> 0 == x` and `0 >>> x == 0`
                ValueNum zeroVN = VNZeroForType(TypeOfVN(cnsVN));

                if (cnsVN == zeroVN)
                {
                    return (cnsVN == arg1VN) ? argVN : zeroVN;
                }
                break;
            }

            case GT_SUB:
            {
                if (varTypeIsFloating(baseType))
                {
                    // Handle `x - NaN == NaN` and `NaN - x == NaN`
                    // This is safe for all floats since we do not fault for sNaN

                    if (VNIsVectorNaN(type, baseType, cnsVN))
                    {
                        return cnsVN;
                    }

                    // We cannot handle `x - -0 == x` since `-0 - -0 == 0`
                }

                // Handle `x - 0 == x`
                ValueNum zeroVN = VNZeroForType(type);

                if (arg1VN == zeroVN)
                {
                    return argVN;
                }
                break;
            }

            case GT_XOR:
            {
                // Handle `x ^ 0 == x` and `0 ^ x == x`
                ValueNum zeroVN = VNZeroForType(type);

                if (cnsVN == zeroVN)
                {
                    return argVN;
                }
                break;
            }

            default:
            {
                break;
            }
        }

        switch (ni)
        {
#ifdef TARGET_ARM64
            case NI_AdvSimd_MultiplyByScalar:
            case NI_AdvSimd_Arm64_MultiplyByScalar:
            {
                assert((TypeOfVN(arg0VN) == type) && (TypeOfVN(arg1VN) == TYP_SIMD8));

                if (!varTypeIsFloating(baseType))
                {
                    // Handle `x * 0 == 0` and `0 * x == 0`
                    // Not safe for floating-point when x == -0.0, NaN, +Inf, -Inf

                    if (cnsVN == arg0VN)
                    {
                        if (cnsVN == VNZeroForType(type))
                        {
                            return cnsVN;
                        }
                    }
                    else
                    {
                        assert(cnsVN == arg1VN);
                        ValueNum scalarVN = EvaluateSimdGetElement(this, TYP_SIMD8, baseType, arg1VN, 0);

                        if (scalarVN == VNZeroForType(baseType))
                        {
                            return VNZeroForType(type);
                        }
                    }
                }
                else
                {
                    // Handle `x * NaN == NaN` and `NaN * x == NaN`
                    // This is safe for all floats since we do not fault for sNaN

                    if (cnsVN == arg0VN)
                    {
                        if (VNIsVectorNaN(type, baseType, cnsVN))
                        {
                            return cnsVN;
                        }
                    }
                    else
                    {
                        assert(cnsVN == arg1VN);
                        ValueNum scalarVN = EvaluateSimdGetElement(this, TYP_SIMD8, baseType, arg1VN, 0);

                        double val;

                        if (baseType == TYP_FLOAT)
                        {
                            val = GetConstantSingle(scalarVN);
                        }
                        else
                        {
                            assert(baseType == TYP_DOUBLE);
                            val = GetConstantDouble(scalarVN);
                        }

                        if (FloatingPointUtils::isNaN(val))
                        {
                            return VNBroadcastForSimdType(type, baseType, scalarVN);
                        }
                    }

                    // We cannot handle `x *  0 ==  0` or ` 0 * x ==  0` since `-0 *  0 == -0`
                    // We cannot handle `x * -0 == -0` or `-0 * x == -0` since `-0 * -0 ==  0`
                }

                // Handle x * 1 => x, but only if the scalar RHS is <1, ...>.
                if (IsVNConstant(arg1VN))
                {
                    ValueNum scalarVN = EvaluateSimdGetElement(this, TYP_SIMD8, baseType, arg1VN, 0);

                    if (scalarVN == VNOneForType(baseType))
                    {
                        return arg0VN;
                    }
                }
                break;
            }
#endif

            case NI_Vector_op_Equality:
            {
                if (varTypeIsFloating(baseType))
                {
                    // Handle `(x == NaN) == false` and `(NaN == x) == false` for floating-point types
                    var_types simdType = Compiler::getSIMDTypeForSize(simdSize);

                    if (VNIsVectorNaN(simdType, baseType, cnsVN))
                    {
                        return VNZeroForType(type);
                    }
                }
                break;
            }

            case NI_Vector_op_Inequality:
            {
                if (varTypeIsFloating(baseType))
                {
                    // Handle `(x != NaN) == true` and `(NaN != x) == true` for floating-point types
                    var_types simdType = Compiler::getSIMDTypeForSize(simdSize);

                    if (VNIsVectorNaN(simdType, baseType, cnsVN))
                    {
                        return VNOneForType(type);
                    }
                }
                break;
            }

            default:
            {
                break;
            }
        }
    }
    else if (arg0VN == arg1VN)
    {
        bool       isScalar = false;
        genTreeOps oper     = tree->GetOperForHWIntrinsicId(&isScalar);

        // We shouldn't find AND_NOT nodes since it should only be produced in lowering
        assert((oper != GT_AND_NOT) && (oper != GT_OR_NOT) && (oper != GT_XOR_NOT));

        if (isScalar)
        {
            // We don't support folding scalars today
            oper = GT_NONE;
        }

        switch (oper)
        {
            case GT_AND:
            {
                // Handle `x & x == x`
                return arg0VN;
            }

            case GT_EQ:
            case GT_GE:
            case GT_LE:
            {
                // We can't handle floating-point due to NaN

                if (varTypeIsIntegral(baseType))
                {
                    unsigned elementCount = simdSize / genTypeSize(baseType);
                    return VNAllBitsForType(type, elementCount);
                }
                break;
            }

            case GT_GT:
            case GT_LT:
            case GT_NE:
            {
                // We can't handle floating-point due to NaN

                if (varTypeIsIntegral(baseType))
                {
                    return VNZeroForType(type);
                }
                break;
            }

            case GT_OR:
            {
                // Handle `x | x == x`
                return arg0VN;
            }

            case GT_SUB:
            {
                if (varTypeIsFloating(baseType))
                {
                    // Not safe for floating-point when x == -0.0, NaN, +Inf, -Inf
                    break;
                }

                // Handle `x - x == 0`
                return VNZeroForType(type);
            }

            case GT_XOR:
            {
                // Handle `x ^ x == 0`
                return VNZeroForType(type);
            }

            default:
                break;
        }

        switch (ni)
        {
            case NI_Vector_op_Equality:
            {
                // We can't handle floating-point due to NaN

                if (varTypeIsIntegral(baseType))
                {
                    return VNOneForType(type);
                }
                break;
            }

            case NI_Vector_op_Inequality:
            {
                // We can't handle floating-point due to NaN

                if (varTypeIsIntegral(baseType))
                {
                    return VNZeroForType(type);
                }
                break;
            }

            default:
            {
                break;
            }
        }
    }

    return VNForFunc(type, func, arg0VN, arg1VN, resultTypeVN);
}

ValueNum EvaluateSimdWithElementFloating(
    ValueNumStore* vns, var_types simdType, var_types baseType, ValueNum arg0VN, int32_t arg1, double arg2)
{
    assert(varTypeIsFloating(baseType));
    assert(vns->IsVNConstant(arg0VN));
    assert(simdType == vns->TypeOfVN(arg0VN));
    assert(static_cast<uint32_t>(arg1) < GenTreeVecCon::ElementCount(genTypeSize(simdType), baseType));

    switch (simdType)
    {
        case TYP_SIMD8:
        {
            simd8_t result = {};
            EvaluateWithElementFloating<simd8_t>(baseType, &result, vns->GetConstantSimd8(arg0VN), arg1, arg2);
            return vns->VNForSimd8Con(result);
        }

        case TYP_SIMD12:
        {
            simd12_t result = {};
            EvaluateWithElementFloating<simd12_t>(baseType, &result, vns->GetConstantSimd12(arg0VN), arg1, arg2);
            return vns->VNForSimd12Con(result);
        }

        case TYP_SIMD16:
        {
            simd16_t result = {};
            EvaluateWithElementFloating<simd16_t>(baseType, &result, vns->GetConstantSimd16(arg0VN), arg1, arg2);
            return vns->VNForSimd16Con(result);
        }

#if defined TARGET_XARCH
        case TYP_SIMD32:
        {
            simd32_t result = {};
            EvaluateWithElementFloating<simd32_t>(baseType, &result, vns->GetConstantSimd32(arg0VN), arg1, arg2);
            return vns->VNForSimd32Con(result);
        }

        case TYP_SIMD64:
        {
            simd64_t result = {};
            EvaluateWithElementFloating<simd64_t>(baseType, &result, vns->GetConstantSimd64(arg0VN), arg1, arg2);
            return vns->VNForSimd64Con(result);
        }
#endif // TARGET_XARCH

        default:
        {
            unreached();
        }
    }
}

ValueNum EvaluateSimdWithElementIntegral(
    ValueNumStore* vns, var_types simdType, var_types baseType, ValueNum arg0VN, int32_t arg1, int64_t arg2)
{
    assert(varTypeIsIntegral(baseType));
    assert(simdType == vns->TypeOfVN(arg0VN));
    assert(vns->IsVNConstant(arg0VN));
    assert(static_cast<uint32_t>(arg1) < GenTreeVecCon::ElementCount(genTypeSize(simdType), baseType));

    switch (simdType)
    {
        case TYP_SIMD8:
        {
            simd8_t result = {};
            EvaluateWithElementIntegral<simd8_t>(baseType, &result, vns->GetConstantSimd8(arg0VN), arg1, arg2);
            return vns->VNForSimd8Con(result);
        }

        case TYP_SIMD12:
        {
            simd12_t result = {};
            EvaluateWithElementIntegral<simd12_t>(baseType, &result, vns->GetConstantSimd12(arg0VN), arg1, arg2);
            return vns->VNForSimd12Con(result);
        }

        case TYP_SIMD16:
        {
            simd16_t result = {};
            EvaluateWithElementIntegral<simd16_t>(baseType, &result, vns->GetConstantSimd16(arg0VN), arg1, arg2);
            return vns->VNForSimd16Con(result);
        }

#if defined TARGET_XARCH
        case TYP_SIMD32:
        {
            simd32_t result = {};
            EvaluateWithElementIntegral<simd32_t>(baseType, &result, vns->GetConstantSimd32(arg0VN), arg1, arg2);
            return vns->VNForSimd32Con(result);
        }

        case TYP_SIMD64:
        {
            simd64_t result = {};
            EvaluateWithElementIntegral<simd64_t>(baseType, &result, vns->GetConstantSimd64(arg0VN), arg1, arg2);
            return vns->VNForSimd64Con(result);
        }
#endif // TARGET_XARCH

        default:
        {
            unreached();
        }
    }
}

ValueNum ValueNumStore::EvalHWIntrinsicFunTernary(
    GenTreeHWIntrinsic* tree, VNFunc func, ValueNum arg0VN, ValueNum arg1VN, ValueNum arg2VN, ValueNum resultTypeVN)
{
    var_types      type     = tree->TypeGet();
    var_types      baseType = tree->GetSimdBaseType();
    unsigned       simdSize = tree->GetSimdSize();
    NamedIntrinsic ni       = tree->GetHWIntrinsicId();

    switch (ni)
    {
#if defined(TARGET_XARCH) || defined(TARGET_WASMARCH)
        case NI_Vector_ConditionalSelect:
#elif defined(TARGET_ARM64)
        case NI_AdvSimd_BitwiseSelect:
        case NI_Sve_ConditionalSelect:
#endif
        {
            if (IsVNConstant(arg0VN))
            {
                // Handle `0 ? x : y`
                ValueNum zeroVN = VNZeroForType(type);

                if (arg0VN == zeroVN)
                {
                    return arg2VN;
                }

                // Handle `AllBitsSet ? x : y`
                ValueNum allBitsVN = VNAllBitsForType(type, simdSize);

                if (arg0VN == allBitsVN)
                {
                    return arg1VN;
                }

                if (IsVNConstant(arg1VN) && IsVNConstant(arg2VN))
                {
                    // (y & x) | (z & ~x)

#if defined(TARGET_ARM64)
                    if (ni == NI_Sve_ConditionalSelect)
                    {
                        assert(TypeOfVN(arg0VN) == TYP_MASK);
                        assert(type == TYP_SIMD16);

                        ValueNum maskVNSimd = EvaluateSimdCvtMaskToVector(this, type, baseType, arg0VN);
                        if (maskVNSimd == NoVN)
                        {
                            break;
                        }

                        simd16_t maskVal = ::GetConstantSimd16(this, baseType, maskVNSimd);

                        simd16_t arg1 = ::GetConstantSimd16(this, baseType, arg1VN);
                        simd16_t arg2 = ::GetConstantSimd16(this, baseType, arg2VN);

                        simd16_t result = {};
                        EvaluateBinarySimd<simd16_t>(GT_AND, false, baseType, &result, arg1, maskVal);
                        ValueNum trueVN = VNForSimd16Con(result);

                        result = {};
                        EvaluateBinarySimd<simd16_t>(GT_AND_NOT, false, baseType, &result, arg2, maskVal);
                        ValueNum falseVN = VNForSimd16Con(result);

                        return EvaluateBinarySimd(this, GT_OR, false, type, baseType, trueVN, falseVN);
                    }
#endif // TARGET_ARM64

                    ValueNum trueVN  = EvaluateBinarySimd(this, GT_AND, false, type, baseType, arg1VN, arg0VN);
                    ValueNum falseVN = EvaluateBinarySimd(this, GT_AND_NOT, false, type, baseType, arg2VN, arg0VN);

                    return EvaluateBinarySimd(this, GT_OR, false, type, baseType, trueVN, falseVN);
                }
            }
            else if (arg1VN == arg2VN)
            {
                // Handle `x ? y : y`
                return arg1VN;
            }
            break;
        }

        case NI_Vector_WithElement:
        {
            if (!IsVNConstant(arg0VN) || !IsVNConstant(arg1VN) || !IsVNConstant(arg2VN))
            {
                break;
            }

            int32_t index = GetConstantInt32(arg1VN);

            if (static_cast<uint32_t>(index) >= GenTreeVecCon::ElementCount(genTypeSize(type), baseType))
            {
                // Nothing to fold for out of range indexes
                break;
            }

            if (varTypeIsFloating(baseType))
            {
                double value;

                if (baseType == TYP_FLOAT)
                {
                    value = GetConstantSingle(arg2VN);
                }
                else
                {
                    value = GetConstantDouble(arg2VN);
                }
                return EvaluateSimdWithElementFloating(this, type, baseType, arg0VN, index, value);
            }
            else
            {
                assert(varTypeIsIntegral(baseType));
                int64_t value;

                if (varTypeIsLong(baseType))
                {
                    value = GetConstantInt64(arg2VN);
                }
                else
                {
                    value = GetConstantInt32(arg2VN);
                }
                return EvaluateSimdWithElementIntegral(this, type, baseType, arg0VN, index, value);
            }
        }

#if defined(TARGET_XARCH)
        case NI_X86Base_BlendVariable:
        case NI_AVX_BlendVariable:
        case NI_AVX2_BlendVariable:
        case NI_AVX512_BlendVariableMask:
        {
            if (IsVNConstant(arg2VN))
            {
                var_types maskType = tree->Op(3)->TypeGet();

                // Handle `0 ? y : z`
                ValueNum zeroVN = VNZeroForType(maskType);

                if (arg2VN == zeroVN)
                {
                    return arg0VN;
                }

                // Handle `AllBitsSet ? y : z`
                ValueNum allBitsVN = VNAllBitsForType(maskType, simdSize / genTypeSize(baseType));

                if (arg2VN == allBitsVN)
                {
                    return arg1VN;
                }
            }
            else if (arg0VN == arg1VN)
            {
                // Handle `x ? y : y`
                return arg0VN;
            }
            break;
        }
#endif // TARGET_XARCH

        default:
        {
            break;
        }
    }

    return VNForFunc(type, func, arg0VN, arg1VN, arg2VN, resultTypeVN);
}

//-------------------------------------------------------------------
// IsVectorPerElementMask: returns true if the ValueNum is a vector per-element mask
//                         (every element has either all bits set or none of them) for the
//                         given simd size and base type.
//
// Arguments:
//    vn           - the value number to check
//    simdBaseType - the base type being checked.
//    simdSize     - the size of the SIMD type of the intrinsic.
//
// Returns:
//     True if vn is a per-element mask compatible with simdBaseType and simdSize
//
bool ValueNumStore::IsVectorPerElementMask(ValueNum vn, var_types simdBaseType, unsigned simdSize)
{
    SmallValueNumSet knownMasks;
    return IsVectorPerElementMask(vn, simdBaseType, simdSize, knownMasks, 0);
}

// Cache successful compound proofs for this query only: mask validity depends on the requested element size.
// As in scalar evolution analysis, limit recursion to 64 levels to bound native stack usage.
bool ValueNumStore::IsVectorPerElementMask(
    ValueNum vn, var_types simdBaseType, unsigned simdSize, SmallValueNumSet& knownMasks, unsigned depth)
{
    // This should be kept in sync with GenTree::IsVectorPerElementMask

    if (knownMasks.Lookup(vn))
    {
        return true;
    }

    const unsigned MaxDepth = 64;
    if (depth >= MaxDepth)
    {
        return false;
    }

    var_types simdType     = TypeOfVN(vn);
    unsigned  elementCount = GenTreeVecCon::ElementCount(simdSize, simdBaseType);

    assert(varTypeIsSIMD(simdType));
    assert(genTypeSize(simdType) == simdSize);

    if (IsVNConstant(vn))
    {
        simd_t simdVal = GetConstantSimd(vn);
        return ElementsAreAllBitsSetOrZero(&simdVal, simdBaseType, elementCount);
    }

    VNFuncApp      funcApp;
    NamedIntrinsic intrinsicId;
    unsigned       intrinsicSimdSize;
    var_types      intrinsicSimdBaseType;

    if (!IsVNHWIntrinsicFunc(vn, &funcApp, &intrinsicId, &intrinsicSimdSize, &intrinsicSimdBaseType))
    {
        return false;
    }

    if (intrinsicSimdSize != simdSize)
    {
        return false;
    }

    if (HWIntrinsicInfo::ReturnsPerElementMask(intrinsicId))
    {
        // When producing a SIMD result, we need for it to
        // have a base type that is the same size or larger
        // as what we expect.
        //
        // Consider for example us expecting `byte` and the
        // intrinsic here produces `ushort`. In that case we
        // expect every byte to be either `0x00` or `0xFF`
        // and the intrinsic produces either `0x0000` or `0xFFFF`
        // and so it meets this need.
        //
        // However, the inverse is not safe as we would expect
        // `0x0000` or `0xFFFF`, but the intrinsic could produce
        // `0x00FF` or `0xFF00` which fails the expectation.

        return genTypeSize(intrinsicSimdBaseType) >= genTypeSize(simdBaseType);
    }

    bool       isScalar = false;
    genTreeOps oper     = GenTreeHWIntrinsic::GetOperForHWIntrinsicId(intrinsicId, simdBaseType, &isScalar);

#if defined(TARGET_ARM64)
    // TODO-Arm64: Remove this once all AdvSimd compare intrinsics are annotated with
    // HW_Flag_ReturnsPerElementMask.
    if (!isScalar && GenTree::OperIsCmpCompare(oper))
    {
        return genTypeSize(intrinsicSimdBaseType) >= genTypeSize(simdBaseType);
    }
#endif // TARGET_ARM64

    bool isMask = false;

    switch (oper)
    {
        case GT_AND:
        case GT_AND_NOT:
        case GT_OR:
        case GT_OR_NOT:
        case GT_XOR:
        case GT_XOR_NOT:
        {
            // We are a binary bitwise operation where both inputs are per-element masks
            //
            // While some cases like OR could combine in ways that produce a usable mask
            // there isn't any way to statically determine this for non-constants and
            // the constant cases should've already been folded.

            isMask = IsVectorPerElementMask(funcApp.GetArg(0), simdBaseType, simdSize, knownMasks, depth + 1) &&
                     IsVectorPerElementMask(funcApp.GetArg(1), simdBaseType, simdSize, knownMasks, depth + 1);
            break;
        }

        case GT_NOT:
        {
            // We are an unary bitwise operation where the input is a per-element mask
            isMask = IsVectorPerElementMask(funcApp.GetArg(0), simdBaseType, simdSize, knownMasks, depth + 1);
            break;
        }

        default:
        {
            assert(!GenTreeHWIntrinsic::OperIsBitwiseHWIntrinsic(oper));
            break;
        }
    }

    if (isMask)
    {
        knownMasks.Add(m_compiler, vn);
    }

    return isMask;
}

#endif // FEATURE_HW_INTRINSICS

ValueNum ValueNumStore::EvalMathFuncUnary(var_types typ, NamedIntrinsic gtMathFN, ValueNum arg0VN)
{
    assert(arg0VN == VNNormalValue(arg0VN));
    assert(m_compiler->IsMathIntrinsic(gtMathFN) || m_compiler->IsBitCountingIntrinsic(gtMathFN));

    // If the math intrinsic is not implemented by target-specific instructions, such as implemented
    // by user calls, then don't do constant folding on it during ReadyToRun. This minimizes precision loss.

    if (IsVNConstant(arg0VN) && (!m_compiler->IsAot() || m_compiler->IsTargetIntrinsic(gtMathFN)))
    {
        if (typ == TYP_DOUBLE)
        {
            // Both operand and its result must be of the same floating point type.
            assert(typ == TypeOfVN(arg0VN));
            double arg0Val = GetConstantDouble(arg0VN);

            double res = 0.0;
            switch (gtMathFN)
            {
                case NI_System_Math_Abs:
                    res = fabs(arg0Val);
                    break;

                case NI_System_Math_Acos:
                    res = acos(arg0Val);
                    break;

                case NI_System_Math_Acosh:
                    res = acosh(arg0Val);
                    break;

                case NI_System_Math_Asin:
                    res = asin(arg0Val);
                    break;

                case NI_System_Math_Asinh:
                    res = asinh(arg0Val);
                    break;

                case NI_System_Math_Atan:
                    res = atan(arg0Val);
                    break;

                case NI_System_Math_Atanh:
                    res = atanh(arg0Val);
                    break;

                case NI_System_Math_Cbrt:
                    res = cbrt(arg0Val);
                    break;

                case NI_System_Math_Ceiling:
                    res = ceil(arg0Val);
                    break;

                case NI_System_Math_Cos:
                    res = cos(arg0Val);
                    break;

                case NI_System_Math_Cosh:
                    res = cosh(arg0Val);
                    break;

                case NI_System_Math_Exp:
                    res = exp(arg0Val);
                    break;

                case NI_System_Math_Floor:
                    res = floor(arg0Val);
                    break;

                case NI_System_Math_Log:
                    res = log(arg0Val);
                    break;

                case NI_System_Math_Log2:
                    res = log2(arg0Val);
                    break;

                case NI_System_Math_Log10:
                    res = log10(arg0Val);
                    break;

                case NI_System_Math_Sin:
                    res = sin(arg0Val);
                    break;

                case NI_System_Math_Sinh:
                    res = sinh(arg0Val);
                    break;

                case NI_System_Math_Round:
                    res = FloatingPointUtils::round(arg0Val);
                    break;

                case NI_System_Math_Sqrt:
                    res = sqrt(arg0Val);
                    break;

                case NI_System_Math_Tan:
                    res = tan(arg0Val);
                    break;

                case NI_System_Math_Tanh:
                    res = tanh(arg0Val);
                    break;

                case NI_System_Math_Truncate:
                    res = trunc(arg0Val);
                    break;

                default:
                    // the above are the only math intrinsics at the time of this writing.
                    unreached();
            }

            return VNForDoubleCon(res);
        }
        else if (typ == TYP_FLOAT)
        {
            // Both operand and its result must be of the same floating point type.
            assert(typ == TypeOfVN(arg0VN));
            float arg0Val = GetConstantSingle(arg0VN);

            float res = 0.0f;
            switch (gtMathFN)
            {
                case NI_System_Math_Abs:
                    res = fabsf(arg0Val);
                    break;

                case NI_System_Math_Acos:
                    res = acosf(arg0Val);
                    break;

                case NI_System_Math_Acosh:
                    res = acoshf(arg0Val);
                    break;

                case NI_System_Math_Asin:
                    res = asinf(arg0Val);
                    break;

                case NI_System_Math_Asinh:
                    res = asinhf(arg0Val);
                    break;

                case NI_System_Math_Atan:
                    res = atanf(arg0Val);
                    break;

                case NI_System_Math_Atanh:
                    res = atanhf(arg0Val);
                    break;

                case NI_System_Math_Cbrt:
                    res = cbrtf(arg0Val);
                    break;

                case NI_System_Math_Ceiling:
                    res = ceilf(arg0Val);
                    break;

                case NI_System_Math_Cos:
                    res = cosf(arg0Val);
                    break;

                case NI_System_Math_Cosh:
                    res = coshf(arg0Val);
                    break;

                case NI_System_Math_Exp:
                    res = expf(arg0Val);
                    break;

                case NI_System_Math_Floor:
                    res = floorf(arg0Val);
                    break;

                case NI_System_Math_Log:
                    res = logf(arg0Val);
                    break;

                case NI_System_Math_Log2:
                    res = log2f(arg0Val);
                    break;

                case NI_System_Math_Log10:
                    res = log10f(arg0Val);
                    break;

                case NI_System_Math_Sin:
                    res = sinf(arg0Val);
                    break;

                case NI_System_Math_Sinh:
                    res = sinhf(arg0Val);
                    break;

                case NI_System_Math_Round:
                    res = FloatingPointUtils::round(arg0Val);
                    break;

                case NI_System_Math_Sqrt:
                    res = sqrtf(arg0Val);
                    break;

                case NI_System_Math_Tan:
                    res = tanf(arg0Val);
                    break;

                case NI_System_Math_Tanh:
                    res = tanhf(arg0Val);
                    break;

                case NI_System_Math_Truncate:
                    res = truncf(arg0Val);
                    break;

                default:
                    // the above are the only math intrinsics at the time of this writing.
                    unreached();
            }

            return VNForFloatCon(res);
        }
        else
        {
            assert((typ == TYP_INT) || ((typ == TYP_LONG) && m_compiler->IsBitCountingIntrinsic(gtMathFN)));
            int res = 0;

            if (gtMathFN == NI_System_Math_ILogB)
            {
                switch (TypeOfVN(arg0VN))
                {
                    case TYP_DOUBLE:
                    {
                        double arg0Val = GetConstantDouble(arg0VN);
                        res            = FloatingPointUtils::ilogb(arg0Val);
                        break;
                    }

                    case TYP_FLOAT:
                    {
                        float arg0Val = GetConstantSingle(arg0VN);
                        res           = FloatingPointUtils::ilogb(arg0Val);
                        break;
                    }

                    default:
                        unreached();
                }
            }
            else if (gtMathFN == NI_System_Math_Round)
            {
                switch (TypeOfVN(arg0VN))
                {
                    case TYP_DOUBLE:
                    {
                        double arg0Val = GetConstantDouble(arg0VN);
                        res            = int(FloatingPointUtils::round(arg0Val));
                        break;
                    }

                    case TYP_FLOAT:
                    {
                        float arg0Val = GetConstantSingle(arg0VN);
                        res           = int(FloatingPointUtils::round(arg0Val));
                        break;
                    }

                    default:
                        unreached();
                }
            }
            else if (gtMathFN == NI_PRIMITIVE_LeadingZeroCount)
            {
                switch (TypeOfVN(arg0VN))
                {
                    case TYP_LONG:
                        res = BitOperations::LeadingZeroCount((uint64_t)GetConstantInt64(arg0VN));
                        break;

                    case TYP_INT:
                        res = BitOperations::LeadingZeroCount((uint32_t)GetConstantInt32(arg0VN));
                        break;

                    default:
                        unreached();
                }
            }
            else if (gtMathFN == NI_PRIMITIVE_TrailingZeroCount)
            {
                switch (TypeOfVN(arg0VN))
                {
                    case TYP_LONG:
                        res = BitOperations::TrailingZeroCount((uint64_t)GetConstantInt64(arg0VN));
                        break;

                    case TYP_INT:
                        res = BitOperations::TrailingZeroCount((uint32_t)GetConstantInt32(arg0VN));
                        break;

                    default:
                        unreached();
                }
            }
            else if (gtMathFN == NI_PRIMITIVE_PopCount)
            {
                switch (TypeOfVN(arg0VN))
                {
                    case TYP_LONG:
                        res = BitOperations::PopCount((uint64_t)GetConstantInt64(arg0VN));
                        break;

                    case TYP_INT:
                        res = BitOperations::PopCount((uint32_t)GetConstantInt32(arg0VN));
                        break;

                    default:
                        unreached();
                }
            }
            else
            {
                unreached();
            }

            return (typ == TYP_LONG) ? VNForLongCon(res) : VNForIntCon(res);
        }
    }
    else
    {
        assert((typ == TYP_DOUBLE) || (typ == TYP_FLOAT) ||
               ((typ == TYP_INT) && ((gtMathFN == NI_System_Math_ILogB) || (gtMathFN == NI_System_Math_Round))) ||
               (((typ == TYP_INT) || (typ == TYP_LONG)) &&
                ((gtMathFN == NI_PRIMITIVE_LeadingZeroCount) || (gtMathFN == NI_PRIMITIVE_TrailingZeroCount) ||
                 (gtMathFN == NI_PRIMITIVE_PopCount))));

        VNFunc vnf = VNF_Boundary;
        switch (gtMathFN)
        {
            case NI_System_Math_Abs:
                vnf = VNF_Abs;
                break;
            case NI_System_Math_Acos:
                vnf = VNF_Acos;
                break;
            case NI_System_Math_Acosh:
                vnf = VNF_Acosh;
                break;
            case NI_System_Math_Asin:
                vnf = VNF_Asin;
                break;
            case NI_System_Math_Asinh:
                vnf = VNF_Asinh;
                break;
            case NI_System_Math_Atan:
                vnf = VNF_Atan;
                break;
            case NI_System_Math_Atanh:
                vnf = VNF_Atanh;
                break;
            case NI_System_Math_Cbrt:
                vnf = VNF_Cbrt;
                break;
            case NI_System_Math_Ceiling:
                vnf = VNF_Ceiling;
                break;
            case NI_System_Math_Cos:
                vnf = VNF_Cos;
                break;
            case NI_System_Math_Cosh:
                vnf = VNF_Cosh;
                break;
            case NI_System_Math_Exp:
                vnf = VNF_Exp;
                break;
            case NI_System_Math_Floor:
                vnf = VNF_Floor;
                break;
            case NI_System_Math_ILogB:
                vnf = VNF_ILogB;
                break;
            case NI_System_Math_Log:
                vnf = VNF_Log;
                break;
            case NI_System_Math_Log2:
                vnf = VNF_Log2;
                break;
            case NI_System_Math_Log10:
                vnf = VNF_Log10;
                break;
            case NI_System_Math_Round:
                if (typ == TYP_DOUBLE)
                {
                    vnf = VNF_RoundDouble;
                }
                else if (typ == TYP_INT)
                {
                    vnf = VNF_RoundInt32;
                }
                else if (typ == TYP_FLOAT)
                {
                    vnf = VNF_RoundSingle;
                }
                else
                {
                    noway_assert(!"Invalid INTRINSIC_Round");
                }
                break;
            case NI_System_Math_Sin:
                vnf = VNF_Sin;
                break;
            case NI_System_Math_Sinh:
                vnf = VNF_Sinh;
                break;
            case NI_System_Math_Sqrt:
                vnf = VNF_Sqrt;
                break;
            case NI_System_Math_Tan:
                vnf = VNF_Tan;
                break;
            case NI_System_Math_Tanh:
                vnf = VNF_Tanh;
                break;
            case NI_System_Math_Truncate:
                vnf = VNF_Truncate;
                break;
            case NI_PRIMITIVE_LeadingZeroCount:
                vnf = VNF_LeadingZeroCount;
                break;
            case NI_PRIMITIVE_TrailingZeroCount:
                vnf = VNF_TrailingZeroCount;
                break;
            case NI_PRIMITIVE_PopCount:
                vnf = VNF_PopCount;
                break;
            default:
                unreached(); // the above are the only math intrinsics at the time of this writing.
        }

        return VNForFunc(typ, vnf, arg0VN);
    }
}

ValueNum ValueNumStore::EvalMathFuncBinary(var_types typ, NamedIntrinsic gtMathFN, ValueNum arg0VN, ValueNum arg1VN)
{
    assert(varTypeIsArithmetic(typ));
    assert(arg0VN == VNNormalValue(arg0VN));
    assert(arg1VN == VNNormalValue(arg1VN));
    assert(m_compiler->IsMathIntrinsic(gtMathFN));

    // If the math intrinsic is not implemented by target-specific instructions, such as implemented
    // by user calls, then don't do constant folding on it during ReadyToRun. This minimizes precision loss.

    if (IsVNConstant(arg0VN) && IsVNConstant(arg1VN) &&
        (!m_compiler->IsAot() || m_compiler->IsTargetIntrinsic(gtMathFN)))
    {
        if (typ == TYP_DOUBLE)
        {
            // Both the first operand and its result must be of the same floating point type.
            assert(typ == TypeOfVN(arg0VN));
            double arg0Val = GetConstantDouble(arg0VN);

            double res = 0.0;
            switch (gtMathFN)
            {
                case NI_System_Math_Atan2:
                {
                    assert(typ == TypeOfVN(arg1VN));
                    double arg1Val = GetConstantDouble(arg1VN);
                    res            = atan2(arg0Val, arg1Val);
                    break;
                }

                case NI_System_Math_Pow:
                {
                    assert(typ == TypeOfVN(arg1VN));
                    double arg1Val = GetConstantDouble(arg1VN);
#if defined(TARGET_ARM) || defined(TARGET_ARM64)
                    // The ARM/ARM64 CRT `pow` returns `0` rather than `arg0Val` for subnormal
                    // `arg0Val` when `arg1Val` is exactly `1`; match the runtime helper fixup
                    // https://github.com/dotnet/runtime/issues/12139
                    res = (arg1Val == 1.0) ? arg0Val : pow(arg0Val, arg1Val);
#else
                    res = pow(arg0Val, arg1Val);
#endif
                    break;
                }

#if defined(TARGET_RISCV64) || defined(TARGET_WASMARCH)
                case NI_System_Math_MaxNative:
                {
                    assert(typ == TypeOfVN(arg1VN));
                    double arg1Val = GetConstantDouble(arg1VN);
#if defined(TARGET_WASMARCH)
                    // WASM lowers MaxNative to a NaN-propagating max instruction.
                    res = FloatingPointUtils::maximum(arg0Val, arg1Val);
#else
                    res = FloatingPointUtils::maximumNumber(arg0Val, arg1Val);
#endif
                    break;
                }

                case NI_System_Math_MinNative:
                {
                    assert(typ == TypeOfVN(arg1VN));
                    double arg1Val = GetConstantDouble(arg1VN);
#if defined(TARGET_WASMARCH)
                    // WASM lowers MinNative to a NaN-propagating min instruction.
                    res = FloatingPointUtils::minimum(arg0Val, arg1Val);
#else
                    res = FloatingPointUtils::minimumNumber(arg0Val, arg1Val);
#endif
                    break;
                }
#endif // TARGET_RISCV64 || TARGET_WASMARCH

                default:
                    // the above are the only binary math intrinsics at the time of this writing.
                    unreached();
            }

            return VNForDoubleCon(res);
        }
        else if (typ == TYP_FLOAT)
        {
            // Both operand and its result must be of the same floating point type.
            assert(typ == TypeOfVN(arg0VN));
            float arg0Val = GetConstantSingle(arg0VN);

            float res = 0.0f;
            switch (gtMathFN)
            {
                case NI_System_Math_Atan2:
                {
                    assert(typ == TypeOfVN(arg1VN));
                    float arg1Val = GetConstantSingle(arg1VN);
                    res           = atan2f(arg0Val, arg1Val);
                    break;
                }

#if defined(TARGET_RISCV64) || defined(TARGET_WASMARCH)
                case NI_System_Math_MaxNative:
                {
                    assert(typ == TypeOfVN(arg1VN));
                    float arg1Val = GetConstantSingle(arg1VN);
#if defined(TARGET_WASMARCH)
                    // WASM lowers MaxNative to a NaN-propagating max instruction.
                    res = FloatingPointUtils::maximum(arg0Val, arg1Val);
#else
                    res = FloatingPointUtils::maximumNumber(arg0Val, arg1Val);
#endif
                    break;
                }

                case NI_System_Math_MinNative:
                {
                    assert(typ == TypeOfVN(arg1VN));
                    float arg1Val = GetConstantSingle(arg1VN);
#if defined(TARGET_WASMARCH)
                    // WASM lowers MinNative to a NaN-propagating min instruction.
                    res = FloatingPointUtils::minimum(arg0Val, arg1Val);
#else
                    res = FloatingPointUtils::minimumNumber(arg0Val, arg1Val);
#endif
                    break;
                }
#endif // TARGET_RISCV64 || TARGET_WASMARCH

                case NI_System_Math_Pow:
                {
                    assert(typ == TypeOfVN(arg1VN));
                    float arg1Val = GetConstantSingle(arg1VN);
#if defined(TARGET_ARM) || defined(TARGET_ARM64)
                    // The ARM/ARM64 CRT `powf` returns `0` rather than `arg0Val` for subnormal
                    // `arg0Val` when `arg1Val` is exactly `1`; match the runtime helper fixup
                    // https://github.com/dotnet/runtime/issues/12139
                    res = (arg1Val == 1.0f) ? arg0Val : powf(arg0Val, arg1Val);
#else
                    res = powf(arg0Val, arg1Val);
#endif
                    break;
                }

                default:
                    // the above are the only binary math intrinsics at the time of this writing.
                    unreached();
            }

            return VNForFloatCon(res);
        }
        else
        {
#ifdef TARGET_RISCV64
            // Both operands and its result must be of the same integer type.
            assert(typ == TypeOfVN(arg0VN));
            assert(typ == TypeOfVN(arg1VN));
            // Note: GetConstantInt64 sign-extends 'uint' but for comparison purposes that's ok
            INT64 arg0Val = GetConstantInt64(arg0VN);
            INT64 arg1Val = GetConstantInt64(arg1VN);
            INT64 result  = 0;

            switch (gtMathFN)
            {
                case NI_System_Math_Min:
                    result = std::min<INT64>(arg0Val, arg1Val);
                    break;

                case NI_System_Math_MinUnsigned:
                    result = std::min<UINT64>(arg0Val, arg1Val);
                    break;

                case NI_System_Math_Max:
                    result = std::max<INT64>(arg0Val, arg1Val);
                    break;

                case NI_System_Math_MaxUnsigned:
                    result = std::max<UINT64>(arg0Val, arg1Val);
                    break;

                default:
                    // the above are the only binary math intrinsics at the time of this writing.
                    unreached();
            }
            return (typ == TYP_LONG) || (typ == TYP_ULONG) ? VNForLongCon(result)
                                                           : VNForIntCon(static_cast<INT32>(result));
#else  // !TARGET_RISCV64
            unreached();
#endif // !TARGET_RISCV64
        }
    }
    else
    {
        VNFunc vnf = VNF_Boundary;

        switch (gtMathFN)
        {
            case NI_System_Math_Atan2:
                vnf = VNF_Atan2;
                break;

#ifdef TARGET_RISCV64
            case NI_System_Math_Max:
                vnf = VNF_MaxInt;
                break;

            case NI_System_Math_MaxUnsigned:
                vnf = VNF_MaxInt_UN;
                break;

            case NI_System_Math_Min:
                vnf = VNF_MinInt;
                break;

            case NI_System_Math_MinUnsigned:
                vnf = VNF_MinInt_UN;
                break;
#endif // TARGET_RISCV64

#if defined(TARGET_RISCV64) || defined(TARGET_WASMARCH)
            case NI_System_Math_MaxNative:
#if defined(TARGET_WASMARCH)
                // WASM lowers MaxNative to a NaN-propagating max instruction.
                vnf = VNF_Max;
#else
                vnf = VNF_MaxNumber;
#endif
                break;

            case NI_System_Math_MinNative:
#if defined(TARGET_WASMARCH)
                // WASM lowers MinNative to a NaN-propagating min instruction.
                vnf = VNF_Min;
#else
                vnf = VNF_MinNumber;
#endif
                break;
#endif // TARGET_RISCV64 || TARGET_WASMARCH

            case NI_System_Math_Pow:
                vnf = VNF_Pow;
                break;

            default:
                // the above are the only binary math intrinsics at the time of this writing.
                unreached();
        }

        return VNForFunc(typ, vnf, arg0VN, arg1VN);
    }
}

bool ValueNumStore::IsVNFunc(ValueNum vn)
{
    if (vn == NoVN)
    {
        return false;
    }
    Chunk* c = m_chunks.GetNoExpand(GetChunkNum(vn));
    switch (c->m_attribs)
    {
        case CEA_Func0:
        case CEA_Func1:
        case CEA_Func2:
        case CEA_Func3:
        case CEA_Func4:
            return true;
        default:
            return false;
    }
}

bool ValueNumStore::GetVNFunc(ValueNum vn, VNFuncApp* funcApp)
{
    if (vn == NoVN)
    {
        return false;
    }

    Chunk*   c      = m_chunks.GetNoExpand(GetChunkNum(vn));
    unsigned offset = ChunkOffset(vn);
    assert(offset < c->m_numUsed);
    static_assert(AreContiguous(CEA_Func0, CEA_Func1, CEA_Func2, CEA_Func3, CEA_Func4));
    unsigned arity = c->m_attribs - CEA_Func0;
    if (arity <= 4)
    {
        static_assert(sizeof(VNFunc) == sizeof(VNDefFuncAppFlexible));
        funcApp->m_arity           = arity;
        VNDefFuncAppFlexible* farg = c->PointerToFuncApp(offset, arity);
        funcApp->m_func            = farg->m_func;
        funcApp->m_args            = farg->m_args;
        return true;
    }

    return false;
}

//----------------------------------------------------------------------------------
// IsVNBinFunc: A specialized version of GetVNFunc that checks if the given ValueNum
//     is the given VNFunc with arity 2. If so, it returns the two operands.
//
// Arguments:
//    vn   - The ValueNum to check.
//    func - The VNFunc to check for.
//    op1  - The first operand (if not null).
//    op2  - The second operand (if not null).
//
// Return Value:
//    true if the given vn is the given VNFunc with two operands.
//
bool ValueNumStore::IsVNBinFunc(ValueNum vn, VNFunc func, ValueNum* op1, ValueNum* op2)
{
    VNFuncApp funcApp;
    if (GetVNFunc(vn, &funcApp) && (funcApp.FuncIs(func)) && (funcApp.GetArity() == 2))
    {
        if (op1 != nullptr)
        {
            *op1 = funcApp.GetArg(0);
        }
        if (op2 != nullptr)
        {
            *op2 = funcApp.GetArg(1);
        }
        return true;
    }
    return false;
}

//----------------------------------------------------------------------------------
// IsVNHWIntrinsicFunc: A specialized version of GetVNFunc that checks if the given ValueNum
//     is a HWIntrinsic. If so, it returns the intrinsicId, simdSize, and simdBaseType.
//
// Arguments:
//    vn              - The ValueNum to check.
//    funcApp         - The function application
//    intrinsicId     - The intrinsic id.
//    simdSize        - The simd size of the intrinsic.
//    simdBaseType    - The simd base type for the intrinsic.
//
// Return Value:
//    true if the given vn is a VNFunc for a HWIntrinsic
//
bool ValueNumStore::IsVNHWIntrinsicFunc(
    ValueNum vn, VNFuncApp* funcApp, NamedIntrinsic* intrinsicId, unsigned* simdSize, var_types* simdBaseType)
{
    assert(funcApp != nullptr);
    assert(intrinsicId != nullptr);
    assert(simdSize != nullptr);
    assert(simdBaseType != nullptr);

#if defined(FEATURE_HW_INTRINSICS)
    if (!GetVNFunc(vn, funcApp))
    {
        return false;
    }

    VNFunc funcId = funcApp->GetFunc();

    if ((funcId < VNF_HWI_FIRST) || (funcId > VNF_HWI_LAST))
    {
        return false;
    }

    *intrinsicId = static_cast<NamedIntrinsic>((funcId - VNF_HWI_FIRST) + (NI_HW_INTRINSIC_START + 1));
    *simdSize    = GetVNHWIntrinsicSizeAndBaseType(*funcApp, simdBaseType);

    return true;
#else
    return false;
#endif // FEATURE_HW_INTRINSICS
}

#if defined(FEATURE_HW_INTRINSICS)
//----------------------------------------------------------------------------------
// GetVNHWIntrinsicSizeAndBaseType: Gets the simdSize and simdBaseType of a HWIntrinsic funcApp
//
// Arguments:
//    funcApp         - The function application
//    simdBaseType    - The simd base type for the intrinsic.
//
// Return Value:
//    The simd size of the intrinsic.
//
uint32_t ValueNumStore::GetVNHWIntrinsicSizeAndBaseType(const VNFuncApp& funcApp, var_types* simdBaseType)
{
    assert((funcApp.GetFunc() >= VNF_HWI_FIRST) && (funcApp.GetFunc() <= VNF_HWI_LAST));
    assert(simdBaseType != nullptr);

    assert(funcApp.GetArity() != 0);
    VNFuncApp simdType;

    // All HWIntrinsic funcApps must encode the simdSize and baseType
    bool succeeded = GetVNFunc(funcApp.GetArg(funcApp.GetArity() - 1), &simdType);
    assert(succeeded);

    assert(simdType.FuncIs(VNF_SimdType));
    assert(simdType.GetArity() == 2);
    assert(IsVNConstant(simdType.GetArg(0)));
    assert(IsVNConstant(simdType.GetArg(1)));

    *simdBaseType = static_cast<var_types>(GetConstantInt32(simdType.GetArg(1)) & SimdTypeMask);
    return static_cast<uint32_t>(GetConstantInt32(simdType.GetArg(0)));
}
#endif // FEATURE_HW_INTRINSICS

bool ValueNumStore::VNIsValid(ValueNum vn)
{
    ChunkNum cn = GetChunkNum(vn);
    if (cn >= m_chunks.Size())
    {
        return false;
    }
    // Otherwise...
    Chunk* c = m_chunks.GetNoExpand(cn);
    return ChunkOffset(vn) < c->m_numUsed;
}

#ifdef DEBUG

void ValueNumStore::vnDump(Compiler* comp, ValueNum vn, bool isPtr)
{
    printf(" {");
    VNPhiDef       phiDef;
    VNMemoryPhiDef memoryPhiDef;
    if (vn == NoVN)
    {
        printf("NoVN");
    }
    else if (IsVNHandle(vn, GTF_ICON_FIELD_SEQ))
    {
        comp->gtDispFieldSeq(FieldSeqVNToFieldSeq(vn), 0);
        printf(" ");
    }
    else if (IsVNHandle(vn))
    {
        ssize_t            val         = ConstantValue<ssize_t>(vn);
        const GenTreeFlags handleFlags = GetHandleFlags(vn);
        printf("Hnd const: 0x%zx %s", (size_t)dspPtr(val), GenTree::gtGetHandleKindString(handleFlags));
        if (!comp->IsAot())
        {
            switch (handleFlags & GTF_ICON_HDL_MASK)
            {
                case GTF_ICON_CLASS_HDL:
                    printf(" %s", comp->eeGetClassName((CORINFO_CLASS_HANDLE)val));
                    break;
                case GTF_ICON_METHOD_HDL:
                    printf(" %s", comp->eeGetMethodFullName((CORINFO_METHOD_HANDLE)val));
                    break;
                case GTF_ICON_FIELD_HDL:
                    printf(" %s", comp->eeGetFieldName((CORINFO_FIELD_HANDLE)val, true));
                    break;
                default:
                    break;
            }
        }
    }
    else if (IsVNConstant(vn))
    {
        var_types vnt = TypeOfVN(vn);
        switch (vnt)
        {
            case TYP_BYTE:
            case TYP_UBYTE:
            case TYP_SHORT:
            case TYP_USHORT:
            case TYP_INT:
            case TYP_UINT:
            {
                int val = ConstantValue<int>(vn);
                if (isPtr)
                {
                    printf("PtrCns[0x%x]", dspPtr(val));
                }
                else
                {
                    printf("IntCns");
                    if ((val > -1000) && (val < 1000))
                    {
                        printf(" %d", val);
                    }
                    else
                    {
                        printf(" 0x%X", val);
                    }
                }
            }
            break;
            case TYP_LONG:
            case TYP_ULONG:
            {
                INT64 val = ConstantValue<INT64>(vn);
                if (isPtr)
                {
                    printf("LngPtrCns: 0x%" PRIx64, (int64_t)dspPtr(val));
                }
                else
                {
                    printf("LngCns");
                    if ((val > -1000) && (val < 1000))
                    {
                        printf(" %lld", (long long)val);
                    }
                    else if ((val & 0xFFFFFFFF00000000LL) == 0)
                    {
                        printf(" 0x%llX", (unsigned long long)val);
                    }
                    else
                    {
                        printf(" 0x%llx", (unsigned long long)val);
                    }
                }
            }
            break;
            case TYP_FLOAT:
                printf("FltCns[%f]", ConstantValue<float>(vn));
                break;
            case TYP_DOUBLE:
                printf("DblCns[%f]", ConstantValue<double>(vn));
                break;
            case TYP_REF:
                if (vn == VNForNull())
                {
                    printf("null");
                }
                else if (vn == VNForVoid())
                {
                    printf("void");
                }
                break;
            case TYP_BYREF:
                printf("byrefVal");
                break;
            case TYP_STRUCT:
                printf("structVal(zero)");
                break;

#ifdef FEATURE_SIMD
            case TYP_SIMD8:
            {
                simd8_t cnsVal = GetConstantSimd8(vn);
                printf("Simd8Cns[0x%08x, 0x%08x]", cnsVal.u32[0], cnsVal.u32[1]);
                break;
            }

            case TYP_SIMD12:
            {
                simd12_t cnsVal = GetConstantSimd12(vn);
                printf("Simd12Cns[0x%08x, 0x%08x, 0x%08x]", cnsVal.u32[0], cnsVal.u32[1], cnsVal.u32[2]);
                break;
            }

            case TYP_SIMD16:
            {
                simd16_t cnsVal = GetConstantSimd16(vn);
                printf("Simd16Cns[0x%08x, 0x%08x, 0x%08x, 0x%08x]", cnsVal.u32[0], cnsVal.u32[1], cnsVal.u32[2],
                       cnsVal.u32[3]);
                break;
            }

#if defined(TARGET_XARCH)
            case TYP_SIMD32:
            {
                simd32_t cnsVal = GetConstantSimd32(vn);
                printf("Simd32Cns[0x%016llx, 0x%016llx, 0x%016llx, 0x%016llx]", (unsigned long long)cnsVal.u64[0],
                       (unsigned long long)cnsVal.u64[1], (unsigned long long)cnsVal.u64[2],
                       (unsigned long long)cnsVal.u64[3]);
                break;
            }

            case TYP_SIMD64:
            {
                simd64_t cnsVal = GetConstantSimd64(vn);
                printf(
                    "Simd64Cns[0x%016llx, 0x%016llx, 0x%016llx, 0x%016llx, 0x%016llx, 0x%016llx, 0x%016llx, 0x%016llx]",
                    (unsigned long long)cnsVal.u64[0], (unsigned long long)cnsVal.u64[1],
                    (unsigned long long)cnsVal.u64[2], (unsigned long long)cnsVal.u64[3],
                    (unsigned long long)cnsVal.u64[4], (unsigned long long)cnsVal.u64[5],
                    (unsigned long long)cnsVal.u64[6], (unsigned long long)cnsVal.u64[7]);
                break;
            }

#elif defined(TARGET_ARM64)
            case TYP_SIMD:
            {
                simdscalable_t cnsVal = GetConstantSimdScalable(vn);
                printf("SimdScalableCns[%-6s ", varTypeName(cnsVal.gtSimdScalableBaseType));

                switch (cnsVal.gtSimdScalableKind)
                {
                    case SimdScalableRepeated:
                        printf("0x%016llx, 0x%016llx, 0x%016llx...]", (unsigned long long)cnsVal.gtSimdScalableIndex,
                               (unsigned long long)cnsVal.gtSimdScalableIndex,
                               (unsigned long long)cnsVal.gtSimdScalableIndex);
                        break;

                    case SimdScalableSequence:
                    {
                        uint64_t index = cnsVal.gtSimdScalableIndex;
                        printf("0x%016llx, ", (unsigned long long)index);
                        index += cnsVal.gtSimdScalableStep;
                        printf("0x%016llx, ", (unsigned long long)index);
                        index += cnsVal.gtSimdScalableStep;
                        printf("0x%016llx...]", (unsigned long long)index);
                        break;
                    }

                    case SimdScalableScalar:
                        printf("0x%016llx, 0x0, 0x0...]", (unsigned long long)cnsVal.gtSimdScalableIndex);
                        break;

                    default:
                        unreached();
                }
                break;
            }

#endif // TARGET_XARCH

#if defined(FEATURE_MASKED_HW_INTRINSICS)
            case TYP_MASK:
            {
                simdmaskvalue_t cnsVal = GetConstantSimdMaskValue(vn);

#if defined(TARGET_ARM64) && defined(DEBUG)
                if (cnsVal.IsScalable())
                {
                    printf("SimdMaskScalableCns[base:%s idx:%u]",
                           varTypeName(cnsVal.scalable.gtSimdMaskScalableBaseType),
                           cnsVal.scalable.gtSimdMaskScalableIndex);
                }
                else
#endif // TARGET_ARM64 && DEBUG
                {
                    printf("SimdMaskCns[0x%08x, 0x%08x]", cnsVal.fixed.u32[0], cnsVal.fixed.u32[1]);
                }
                break;
            }
#endif // FEATURE_MASKED_HW_INTRINSICS
#endif // FEATURE_SIMD

            // These should be unreached.
            default:
                unreached();
        }
    }
    else if (IsVNFunc(vn))
    {
        VNFuncApp funcApp;
        GetVNFunc(vn, &funcApp);
        // A few special cases...
        switch (funcApp.GetFunc())
        {
            case VNF_MapSelect:
                vnDumpMapSelect(comp, &funcApp);
                break;
            case VNF_MapStore:
                vnDumpMapStore(comp, &funcApp);
                break;
            case VNF_MapPhysicalStore:
                vnDumpMapPhysicalStore(comp, &funcApp);
                break;
            case VNF_ValWithExc:
                vnDumpValWithExc(comp, &funcApp);
                break;
            case VNF_MemOpaque:
                vnDumpMemOpaque(comp, &funcApp);
                break;
#ifdef FEATURE_SIMD
            case VNF_SimdType:
                vnDumpSimdType(comp, &funcApp);
                break;
#endif // FEATURE_SIMD
            case VNF_Cast:
            case VNF_CastOvf:
                vnDumpCast(comp, vn);
                break;
            case VNF_BitCast:
                vnDumpBitCast(comp, &funcApp);
                break;
            case VNF_ZeroObj:
                vnDumpZeroObj(comp, &funcApp);
                break;

            default:
                printf("%s(", VNFuncName(funcApp.GetFunc()));
                for (unsigned i = 0; i < funcApp.GetArity(); i++)
                {
                    if (i > 0)
                    {
                        printf(", ");
                    }

                    printf(FMT_VN, funcApp.GetArg(i));

#if FEATURE_VN_DUMP_FUNC_ARGS
                    printf("=");
                    vnDump(comp, funcApp.GetArg(i));
#endif
                }
                printf(")");
        }
    }
    else if (GetPhiDef(vn, &phiDef))
    {
        printf("PhiDef(V%02u d:%u", phiDef.LclNum, phiDef.SsaDef);
        for (unsigned i = 0; i < phiDef.NumArgs; i++)
        {
            printf(", u:%u", phiDef.SsaArgs[i]);
        }
        printf(")");
    }
    else if (GetMemoryPhiDef(vn, &memoryPhiDef))
    {
        printf("MemoryPhiDef(" FMT_BB, memoryPhiDef.Block->bbNum);
        for (unsigned i = 0; i < memoryPhiDef.NumArgs; i++)
        {
            printf(", m:%u", memoryPhiDef.SsaArgs[i]);
        }
        printf(")");
    }
    else
    {
        // Otherwise, just a VN with no structure; print just the VN.
        printf("%x", vn);
    }
    printf("}");
}

// Requires "valWithExc" to be a value with an exception set VNFuncApp.
// Prints a representation of the exception set on standard out.
void ValueNumStore::vnDumpValWithExc(Compiler* comp, VNFuncApp* valWithExc)
{
    assert(valWithExc->FuncIs(VNF_ValWithExc)); // Precondition.

    ValueNum normVN = valWithExc->GetArg(0); // First arg is the VN from normal execution
    ValueNum excVN  = valWithExc->GetArg(1); // Second arg is the set of possible exceptions

    assert(IsVNFunc(excVN));
    VNFuncApp excSeq;
    GetVNFunc(excVN, &excSeq);

    printf("norm=");
    comp->vnPrint(normVN, 1);
    printf(", exc=");
    printf(FMT_VN, excVN);
    vnDumpExcSeq(comp, &excSeq, true);
}

// Requires vn to be VNF_ExcSetCons or VNForEmptyExcSet().
void ValueNumStore::vnDumpExc(Compiler* comp, ValueNum vn)
{
    VNFuncApp funcApp;
    if (vn == VNForEmptyExcSet())
    {
        printf("EmptyExcSet");
    }
    else if (GetVNFunc(vn, &funcApp) && (funcApp.FuncIs(VNF_ExcSetCons)))
    {
        vnDumpExcSeq(comp, &funcApp, true);
    }
    else
    {
        assert(!"Invalid VN passed to vnDumpExc");
    }
}

// Requires "excSeq" to be a ExcSetCons sequence.
// Prints a representation of the set of exceptions on standard out.
void ValueNumStore::vnDumpExcSeq(Compiler* comp, VNFuncApp* excSeq, bool isHead)
{
    assert(excSeq->FuncIs(VNF_ExcSetCons)); // Precondition.

    ValueNum curExc  = excSeq->GetArg(0);
    bool     hasTail = (excSeq->GetArg(1) != VNForEmptyExcSet());

    if (isHead && hasTail)
    {
        printf("(");
    }

    vnDump(comp, curExc);

    if (hasTail)
    {
        printf(", ");
        assert(IsVNFunc(excSeq->GetArg(1)));
        VNFuncApp tail;
        GetVNFunc(excSeq->GetArg(1), &tail);
        vnDumpExcSeq(comp, &tail, false);
    }

    if (isHead && hasTail)
    {
        printf(")");
    }
}

void ValueNumStore::vnDumpMapSelect(Compiler* comp, VNFuncApp* mapSelect)
{
    assert(mapSelect->FuncIs(VNF_MapSelect)); // Precondition.

    ValueNum mapVN   = mapSelect->GetArg(0); // First arg is the map id
    ValueNum indexVN = mapSelect->GetArg(1); // Second arg is the index

    comp->vnPrint(mapVN, 0);
    printf("[");
    comp->vnPrint(indexVN, 0);
    printf("]");
}

void ValueNumStore::vnDumpMapStore(Compiler* comp, VNFuncApp* mapStore)
{
    assert(mapStore->FuncIs(VNF_MapStore)); // Precondition.

    ValueNum mapVN    = mapStore->GetArg(0); // First arg is the map id
    ValueNum indexVN  = mapStore->GetArg(1); // Second arg is the index
    ValueNum newValVN = mapStore->GetArg(2); // Third arg is the new value
    unsigned loopNum  = mapStore->GetArg(3); // Fourth arg is the loop num

    comp->vnPrint(mapVN, 0);
    printf("[");
    comp->vnPrint(indexVN, 0);
    printf(" := ");
    comp->vnPrint(newValVN, 0);
    printf("]");
    if (loopNum != ValueNumStore::NoLoop)
    {
        printf("@" FMT_LP, loopNum);
    }
}

void ValueNumStore::vnDumpPhysicalSelector(ValueNum selector)
{
    unsigned size;
    unsigned offset = DecodePhysicalSelector(selector, &size);

    if (size == 1)
    {
        printf("[%u]", offset);
    }
    else
    {
        printf("[%u:%u]", offset, offset + size - 1);
    }
}

void ValueNumStore::vnDumpMapPhysicalStore(Compiler* comp, VNFuncApp* mapPhysicalStore)
{
    ValueNum mapVN    = mapPhysicalStore->GetArg(0);
    ValueNum selector = mapPhysicalStore->GetArg(1);
    ValueNum valueVN  = mapPhysicalStore->GetArg(2);

    unsigned size;
    unsigned offset    = DecodePhysicalSelector(selector, &size);
    unsigned endOffset = offset + size;

    comp->vnPrint(mapVN, 0);
    vnDumpPhysicalSelector(selector);
    printf(" := ");
    comp->vnPrint(valueVN, 0);
    printf("]");
}

void ValueNumStore::vnDumpMemOpaque(Compiler* comp, VNFuncApp* memOpaque)
{
    assert(memOpaque->FuncIs(VNF_MemOpaque)); // Precondition.
    const unsigned loopNum = memOpaque->GetArg(0);

    if (loopNum == ValueNumStore::NoLoop)
    {
        printf("MemOpaque:NotInLoop");
    }
    else if (loopNum == ValueNumStore::UnknownLoop)
    {
        printf("MemOpaque:Indeterminate");
    }
    else
    {
        printf("MemOpaque:" FMT_LP, loopNum);
    }
}

#ifdef FEATURE_SIMD
void ValueNumStore::vnDumpSimdType(Compiler* comp, VNFuncApp* simdType)
{
    assert(simdType->FuncIs(VNF_SimdType));
    assert(simdType->GetArity() == 2);
    assert(IsVNConstant(simdType->GetArg(0)));
    assert(IsVNConstant(simdType->GetArg(1)));

    int       simdSize      = ConstantValue<int>(simdType->GetArg(0));
    unsigned  encodedTypes  = ConstantValue<unsigned>(simdType->GetArg(1));
    var_types simdBaseType  = static_cast<var_types>(encodedTypes & SimdTypeMask);
    unsigned  auxiliaryType = encodedTypes >> SimdTypeBits;

    printf("%s(simd%d, %s", VNFuncName(simdType->GetFunc()), simdSize,
           (simdBaseType == TYP_UNDEF) ? varTypeName(TYP_UNDEF) : varTypeName(simdBaseType));

    if (auxiliaryType != 0)
    {
        printf(", aux %s", varTypeName(static_cast<var_types>(auxiliaryType - 1)));
    }
    printf(")");
}
#endif // FEATURE_SIMD

void ValueNumStore::vnDumpCast(Compiler* comp, ValueNum castVN)
{
    VNFuncApp cast;
    bool      castFound = GetVNFunc(castVN, &cast);
    assert(castFound && (cast.FuncIs(VNF_Cast, VNF_CastOvf)));

    var_types castToType;
    bool      srcIsUnsigned;
    GetCastOperFromVN(cast.GetArg(1), &castToType, &srcIsUnsigned);

    var_types castFromType = TypeOfVN(cast.GetArg(0));
    var_types resultType   = TypeOfVN(castVN);
    if (srcIsUnsigned)
    {
        castFromType = varTypeToUnsigned(castFromType);
    }

    comp->vnPrint(cast.GetArg(0), 0);

    printf(", ");
    if ((resultType != castToType) && (castToType != castFromType))
    {
        printf("%s <- %s <- %s", varTypeName(resultType), varTypeName(castToType), varTypeName(castFromType));
    }
    else
    {
        printf("%s <- %s", varTypeName(resultType), varTypeName(castFromType));
    }
}

void ValueNumStore::vnDumpBitCast(Compiler* comp, VNFuncApp* bitCast)
{
    var_types srcType    = TypeOfVN(bitCast->GetArg(0));
    unsigned  size       = 0;
    var_types castToType = DecodeBitCastType(bitCast->GetArg(1), &size);

    printf("BitCast<%s", varTypeName(castToType));
    if (castToType == TYP_STRUCT)
    {
        printf("<%u>", size);
    }
    printf(" <- %s>(", varTypeName(srcType));
    comp->vnPrint(bitCast->GetArg(0), 0);
    printf(")");
}

void ValueNumStore::vnDumpZeroObj(Compiler* comp, VNFuncApp* zeroObj)
{
    printf("ZeroObj(");
    comp->vnPrint(zeroObj->GetArg(0), 0);
    ClassLayout* layout = reinterpret_cast<ClassLayout*>(ConstantValue<ssize_t>(zeroObj->GetArg(0)));
    printf(": %s)", layout->GetClassName());
}
#endif // DEBUG

// Static fields, methods.

/* static */ constexpr uint8_t ValueNumStore::GetOpAttribsForArity(genTreeOps oper, GenTreeOperKind kind)
{
    return ((GenTree::StaticOperIs(oper, GT_SELECT) ? 3 : (((kind & GTK_UNOP) >> 1) | ((kind & GTK_BINOP) >> 1)))
            << VNFOA_ArityShift) &
           VNFOA_ArityMask;
}

/* static */ constexpr uint8_t ValueNumStore::GetOpAttribsForGenTree(genTreeOps      oper,
                                                                     bool            commute,
                                                                     bool            illegalAsVNFunc,
                                                                     GenTreeOperKind kind)
{
    return GetOpAttribsForArity(oper, kind) | (static_cast<uint8_t>(commute) << VNFOA_CommutativeShift) |
           (static_cast<uint8_t>(illegalAsVNFunc) << VNFOA_IllegalGenTreeOpShift);
}

/* static */ constexpr uint8_t ValueNumStore::GetOpAttribsForFunc(int arity, bool commute, bool knownNonNull)
{
    return (static_cast<uint8_t>(commute) << VNFOA_CommutativeShift) |
           (static_cast<uint8_t>(knownNonNull) << VNFOA_KnownNonNullShift) |
           ((static_cast<uint8_t>(arity & ~(arity >> 31)) << VNFOA_ArityShift) & VNFOA_ArityMask);
}

const uint8_t ValueNumStore::s_vnfOpAttribs[VNF_COUNT] = {
#define GTNODE(en, st, cm, ivn, ok)                                                                                    \
    GetOpAttribsForGenTree(static_cast<genTreeOps>(GT_##en), cm, ivn, static_cast<GenTreeOperKind>(ok)),
#include "gtlist.h"

    0, // VNF_Boundary

#define ValueNumFuncDef(vnf, arity, commute, knownNonNull) GetOpAttribsForFunc(arity, commute, knownNonNull),
#include "valuenumfuncs.h"
};

static genTreeOps genTreeOpsIllegalAsVNFunc[] = {GT_IND, // When we do heap memory.
                                                 GT_NULLCHECK, GT_QMARK, GT_COLON, GT_LOCKADD, GT_XADD, GT_XCHG,
                                                 GT_CMPXCHG, GT_LCLHEAP, GT_BOX, GT_XORR, GT_XAND, GT_STORE_LCL_VAR,
                                                 GT_STORE_LCL_FLD, GT_STORE_LCL_VARS, GT_STOREIND, GT_STORE_BLK,
                                                 // These need special semantics:
                                                 GT_COMMA, // == second argument (but with exception(s) from first).
                                                 GT_ARR_ADDR, GT_BOUNDS_CHECK,
                                                 GT_BLK,      // May reference heap memory.
                                                 GT_INIT_VAL, // Not strictly a pass-through.
                                                 GT_MDARR_LENGTH,
                                                 GT_MDARR_LOWER_BOUND, // 'dim' value must be considered
                                                 GT_BITCAST,           // Needs to encode the target type.
                                                 GT_NOP,

                                                 // These control-flow operations need no values.
                                                 GT_JTRUE, GT_RETURN, GT_RETURN_SUSPEND, GT_PATCHPOINT,
                                                 GT_PATCHPOINT_FORCED, GT_SWITCH, GT_RETFILT, GT_CKFINITE,
                                                 GT_SWIFT_ERROR_RET};

void ValueNumStore::ValidateValueNumStoreStatics()
{
#if DEBUG
    uint8_t arr[VNF_COUNT] = {};
    for (unsigned i = 0; i < GT_COUNT; i++)
    {
        genTreeOps gtOper = static_cast<genTreeOps>(i);
        unsigned   arity  = 0;
        if (GenTree::OperIsUnary(gtOper))
        {
            arity = 1;
        }
        else if (GenTree::OperIsBinary(gtOper))
        {
            arity = 2;
        }
        else if (GenTree::StaticOperIs(gtOper, GT_SELECT))
        {
            arity = 3;
        }

        arr[i] |= ((arity << VNFOA_ArityShift) & VNFOA_ArityMask);

        if (GenTree::OperIsCommutative(gtOper))
        {
            arr[i] |= VNFOA_Commutative;
        }
    }

    // I so wish this wasn't the best way to do this...

    int vnfNum = VNF_Boundary + 1; // The macro definition below will update this after using it.

#define ValueNumFuncDef(vnf, arity, commute, knownNonNull)                                                             \
    if (commute)                                                                                                       \
        arr[vnfNum] |= VNFOA_Commutative;                                                                              \
    if (knownNonNull)                                                                                                  \
        arr[vnfNum] |= VNFOA_KnownNonNull;                                                                             \
    if (arity > 0)                                                                                                     \
        arr[vnfNum] |= ((arity << VNFOA_ArityShift) & VNFOA_ArityMask);                                                \
    vnfNum++;

#include "valuenumfuncs.h"

    assert(vnfNum == VNF_COUNT);

#define ValueNumFuncSetArity(vnfNum, arity)                                                                            \
    arr[vnfNum] &= ~VNFOA_ArityMask;                               /* clear old arity value   */                       \
    arr[vnfNum] |= ((arity << VNFOA_ArityShift) & VNFOA_ArityMask) /* set the new arity value */

#ifdef FEATURE_HW_INTRINSICS

    for (NamedIntrinsic id = (NamedIntrinsic)(NI_HW_INTRINSIC_START + 1); (id < NI_HW_INTRINSIC_END);
         id                = (NamedIntrinsic)(id + 1))
    {
        if (HWIntrinsicInfo::IsCommutative(id))
        {
            VNFunc func = VNFunc(VNF_HWI_FIRST + (id - NI_HW_INTRINSIC_START - 1));
            arr[func] |= VNFOA_Commutative;
        }
    }

#endif // FEATURE_HW_INTRINSICS

#undef ValueNumFuncSetArity

    for (unsigned i = 0; i < ArrLen(genTreeOpsIllegalAsVNFunc); i++)
    {
        arr[genTreeOpsIllegalAsVNFunc[i]] |= VNFOA_IllegalGenTreeOp;
    }

    assert(ArrLen(arr) == ArrLen(s_vnfOpAttribs));
    for (unsigned i = 0; i < ArrLen(arr); i++)
    {
        assert(arr[i] == s_vnfOpAttribs[i]);
    }
#endif // DEBUG
}

#ifdef DEBUG
// Define the name array.
#define ValueNumFuncDef(vnf, arity, commute, knownNonNull) #vnf,

const char* ValueNumStore::VNFuncNameArr[] = {
#include "valuenumfuncs.h"
};

/* static */ const char* ValueNumStore::VNFuncName(VNFunc vnf)
{
    if (vnf < VNF_Boundary)
    {
        return GenTree::OpName(genTreeOps(vnf));
    }
    else
    {
        return VNFuncNameArr[vnf - (VNF_Boundary + 1)];
    }
}

/* static */ const char* ValueNumStore::VNMapTypeName(var_types type)
{
    switch (type)
    {
        case TYP_HEAP:
            return "heap";
        case TYP_MEM:
            return "mem";
        default:
            return varTypeName(type);
    }
}

static const char* s_reservedNameArr[] = {
    "$VN.Recursive",  // -2  RecursiveVN
    "$VN.No",         // -1  NoVN
    "$VN.Null",       //  0  VNForNull()
    "$VN.Void",       //  1  VNForVoid()
    "$VN.EmptyExcSet" //  2  VNForEmptyExcSet()
};

// Returns the string name of "vn" when it is a reserved value number, nullptr otherwise
// static
const char* ValueNumStore::reservedName(ValueNum vn)
{
    int val = vn - ValueNumStore::RecursiveVN; // Add two, making 'RecursiveVN' equal to zero
    int max = ValueNumStore::SRC_NumSpecialRefConsts - ValueNumStore::RecursiveVN;

    if ((val >= 0) && (val < max))
    {
        return s_reservedNameArr[val];
    }
    return nullptr;
}

#endif // DEBUG

// Returns true if "vn" is a reserved value number

// static
bool ValueNumStore::isReservedVN(ValueNum vn)
{
    int val = vn - ValueNumStore::RecursiveVN; // Adding two, making 'RecursiveVN' equal to zero
    int max = ValueNumStore::SRC_NumSpecialRefConsts - ValueNumStore::RecursiveVN;

    if ((val >= 0) && (val < max))
    {
        return true;
    }
    return false;
}

#ifdef DEBUG
void ValueNumStore::RunTests(Compiler* comp)
{
    VNFunc VNF_Add = GenTreeOpToVNFunc(GT_ADD);

    ValueNumStore* vns    = new (comp->getAllocatorDebugOnly()) ValueNumStore(comp, comp->getAllocatorDebugOnly());
    ValueNum       vnNull = VNForNull();
    assert(vnNull == VNForNull());

    ValueNum vnFor1 = vns->VNForIntCon(1);
    assert(vnFor1 == vns->VNForIntCon(1));
    assert(vns->TypeOfVN(vnFor1) == TYP_INT);
    assert(vns->IsVNConstant(vnFor1));
    assert(vns->ConstantValue<int>(vnFor1) == 1);

    ValueNum vnFor100 = vns->VNForIntCon(100);
    assert(vnFor100 == vns->VNForIntCon(100));
    assert(vnFor100 != vnFor1);
    assert(vns->TypeOfVN(vnFor100) == TYP_INT);
    assert(vns->IsVNConstant(vnFor100));
    assert(vns->ConstantValue<int>(vnFor100) == 100);

    ValueNum vnFor1F = vns->VNForFloatCon(1.0f);
    assert(vnFor1F == vns->VNForFloatCon(1.0f));
    assert(vnFor1F != vnFor1 && vnFor1F != vnFor100);
    assert(vns->TypeOfVN(vnFor1F) == TYP_FLOAT);
    assert(vns->IsVNConstant(vnFor1F));
    assert(vns->ConstantValue<float>(vnFor1F) == 1.0f);

    ValueNum vnFor1D = vns->VNForDoubleCon(1.0);
    assert(vnFor1D == vns->VNForDoubleCon(1.0));
    assert(vnFor1D != vnFor1F && vnFor1D != vnFor1 && vnFor1D != vnFor100);
    assert(vns->TypeOfVN(vnFor1D) == TYP_DOUBLE);
    assert(vns->IsVNConstant(vnFor1D));
    assert(vns->ConstantValue<double>(vnFor1D) == 1.0);

    ValueNum vnRandom1   = vns->VNForExpr(nullptr, TYP_INT);
    ValueNum vnForFunc2a = vns->VNForFunc(TYP_INT, VNF_Add, vnFor1, vnRandom1);
    assert(vnForFunc2a == vns->VNForFunc(TYP_INT, VNF_Add, vnFor1, vnRandom1));
    assert(vnForFunc2a != vnFor1D && vnForFunc2a != vnFor1F && vnForFunc2a != vnFor1 && vnForFunc2a != vnRandom1);
    assert(vns->TypeOfVN(vnForFunc2a) == TYP_INT);
    assert(!vns->IsVNConstant(vnForFunc2a));
    assert(vns->IsVNFunc(vnForFunc2a));
    VNFuncApp fa2a;
    bool      b = vns->GetVNFunc(vnForFunc2a, &fa2a);
    assert(b);
    assert(fa2a.FuncIs(VNF_Add) && fa2a.GetArity() == 2 && fa2a.GetArg(0) == vnRandom1 && fa2a.GetArg(1) == vnFor1);

    ValueNum vnForFunc2b = vns->VNForFunc(TYP_INT, VNF_Add, vnFor1, vnFor100);
    assert(vnForFunc2b == vns->VNForFunc(TYP_INT, VNF_Add, vnFor1, vnFor100));
    assert(vnForFunc2b != vnFor1D && vnForFunc2b != vnFor1F && vnForFunc2b != vnFor1 && vnForFunc2b != vnFor100);
    assert(vns->TypeOfVN(vnForFunc2b) == TYP_INT);
    assert(vns->IsVNConstant(vnForFunc2b));
    assert(vns->ConstantValue<int>(vnForFunc2b) == 101);

    ValueNum array = vns->VNForExpr(nullptr, TYP_REF);
    ValueNum dim   = vns->VNForIntCon(0);
    assert(vns->IsVNNeverNegative(vns->VNForFunc(TYP_INT, VNF_MDArrLength, array, dim)));
    assert(!vns->IsVNNeverNegative(vns->VNForFunc(TYP_INT, VNF_MDArrLowerBound, array, dim)));

    // printf("Did ValueNumStore::RunTests.\n");
}
#endif // DEBUG

class ValueNumberState
{
    Compiler*    m_compiler;
    BitVecTraits m_blockTraits;
    BitVec       m_provenUnreachableBlocks;

public:
    ValueNumberState(Compiler* comp)
        : m_compiler(comp)
        , m_blockTraits(comp->fgBBNumMax + 1, comp)
        , m_provenUnreachableBlocks(BitVecOps::MakeEmpty(&m_blockTraits))
    {
    }

    //------------------------------------------------------------------------
    // SetUnreachable: Mark that a block has been proven unreachable.
    //
    // Parameters:
    //   bb - The block.
    //
    void SetUnreachable(BasicBlock* bb)
    {
        BitVecOps::AddElemD(&m_blockTraits, m_provenUnreachableBlocks, bb->bbNum);
    }

    //------------------------------------------------------------------------
    // IsReachable: Check if a block is reachable. Takes static reachability
    // and proven unreachability into account.
    //
    // Parameters:
    //   bb - The block.
    //
    // Returns:
    //   True if the basic block is potentially reachable. False if the basic
    //   block is definitely not reachable.
    //
    bool IsReachable(BasicBlock* bb)
    {
        return m_compiler->m_dfsTree->Contains(bb) &&
               !BitVecOps::IsMember(&m_blockTraits, m_provenUnreachableBlocks, bb->bbNum);
    }

    //------------------------------------------------------------------------
    // IsReachableThroughPred: Check if a block can be reached through one of
    // its direct predecessors.
    //
    // Parameters:
    //   block     - A block
    //   predBlock - A predecessor of 'block'
    //
    // Returns:
    //   False if 'block' is definitely not reachable through 'predBlock', even
    //   though it is a direct successor of 'predBlock'.
    //
    bool IsReachableThroughPred(BasicBlock* block, BasicBlock* predBlock)
    {
        if (!IsReachable(predBlock))
        {
            return false;
        }

        if (!predBlock->KindIs(BBJ_COND) || predBlock->TrueEdgeIs(predBlock->GetFalseEdge()))
        {
            return true;
        }

        GenTree* lastTree = predBlock->lastStmt()->GetRootNode();
        assert(lastTree->OperIs(GT_JTRUE));

        GenTree* cond = lastTree->gtGetOp1();
        // TODO-Cleanup: Using liberal VNs here is a bit questionable as it
        // adds a cross-phase dependency on RBO to definitely fold this branch
        // away.
        ValueNum normalVN = m_compiler->vnStore->VNNormalValue(cond->GetVN(VNK_Liberal));
        if (!m_compiler->vnStore->IsVNConstant(normalVN))
        {
            return true;
        }

        bool        isTaken         = normalVN != m_compiler->vnStore->VNZeroForType(TYP_INT);
        BasicBlock* unreachableSucc = isTaken ? predBlock->GetFalseTarget() : predBlock->GetTrueTarget();
        return block != unreachableSucc;
    }
};

//------------------------------------------------------------------------
// fgValueNumber: Run value numbering for the entire method
//
// Returns:
//   suitable phase status
//
PhaseStatus Compiler::fgValueNumber()
{
#ifdef DEBUG
    // This could be a JITDUMP, but some people find it convenient to set a breakpoint on the printf.
    if (verbose)
    {
        printf("\n*************** In fgValueNumber()\n");
    }
#endif

    // If we skipped SSA, skip VN as well.
    if (fgSsaPassesCompleted == 0)
    {
        return PhaseStatus::MODIFIED_NOTHING;
    }

    // Allocate the value number store.
    assert(fgVNPassesCompleted > 0 || vnStore == nullptr);
    if (fgVNPassesCompleted == 0)
    {
        CompAllocator allocator(getAllocator(CMK_ValueNumber));
        vnStore = new (allocator) ValueNumStore(this, allocator);
    }
    else
    {
        ValueNumPair noVnp;
        // Make sure the memory SSA names have no value numbers.
        for (unsigned i = 0; i < lvMemoryPerSsaData.GetCount(); i++)
        {
            lvMemoryPerSsaData.GetSsaDefByIndex(i)->m_vnPair = noVnp;
        }
        for (BasicBlock* const blk : Blocks())
        {
            for (Statement* const stmt : blk->NonPhiStatements())
            {
                for (GenTree* const tree : stmt->TreeList())
                {
                    tree->gtVNPair.SetBoth(ValueNumStore::NoVN);
                }
            }
        }
    }

    assert(m_dfsTree != nullptr);
    assert(m_loops != nullptr);

    // The loop indices recorded in memory and opaque VNs refer to these loops. Later phases
    // may consult this map (and the loops it references) for as long as value numbers are
    // considered valid, even after m_loops has been cleared, to conservatively assess
    // whether a VN depends on a loop. Flow changes made after value numbering only remove
    // edges, so these loops can only over-approximate the current ones.
    m_blockToLoop = BlockToNaturalLoopMap::Build(m_loops);
    vnStore->SetLoops(m_loops);
    // Compute the side effects of loops.
    optComputeLoopSideEffects();

    // At the block level, we will use a modified worklist algorithm.  We will have two
    // "todo" sets of unvisited blocks.  Blocks (other than the entry block) are put in a
    // todo set only when some predecessor has been visited, so all blocks have at least one
    // predecessor visited.  The distinction between the two sets is whether *all* predecessors have
    // already been visited.  We visit such blocks preferentially if they exist, since phi definitions
    // in such blocks will have all arguments defined, enabling a simplification in the case that all
    // arguments to the phi have the same VN.  If no such blocks exist, we pick a block with at least
    // one unvisited predecessor.  In this case, we assign a new VN for phi definitions.

    // Start by giving incoming arguments value numbers.
    // Also give must-init vars a zero of their type.
    for (unsigned lclNum = 0; lclNum < lvaCount; lclNum++)
    {
        if (!lvaInSsa(lclNum))
        {
            continue;
        }

        LclVarDsc* varDsc = lvaGetDesc(lclNum);
        assert(varDsc->lvTracked);

        if (varDsc->lvIsParam)
        {
            // We assume that code equivalent to this variable initialization loop
            // has been performed when doing SSA naming, so that all the variables we give
            // initial VNs to here have been given initial SSA definitions there.
            // SSA numbers always start from FIRST_SSA_NUM, and we give the value number to SSA name FIRST_SSA_NUM.
            // We use the VNF_InitVal(i) from here so we know that this value is loop-invariant
            // in all loops.
            ValueNum      initVal = vnStore->VNForFunc(varDsc->TypeGet(), VNF_InitVal, vnStore->VNForIntCon(lclNum));
            LclSsaVarDsc* ssaDef  = varDsc->GetPerSsaData(SsaConfig::FIRST_SSA_NUM);
            ssaDef->m_vnPair.SetBoth(initVal);
            ssaDef->SetBlock(fgFirstBB);
        }
        else if (info.compInitMem || varDsc->lvMustInit || (varTypeIsGC(varDsc) && !varDsc->lvHasExplicitInit) ||
                 VarSetOps::IsMember(this, fgFirstBB->bbLiveIn, varDsc->lvVarIndex))
        {
            // The last clause covers the use-before-def variables (the ones that are live-in to the first block),
            // these are variables that are read before being initialized (at least on some control flow paths)
            // if they are not must-init, then they get VNF_InitVal(i), as with the param case.)
            bool      isZeroed = !fgVarNeedsExplicitZeroInit(lclNum, /* bbInALoop */ false, /* bbIsReturn */ false);
            ValueNum  initVal  = ValueNumStore::NoVN; // We must assign a new value to initVal
            var_types typ      = varDsc->TypeGet();

            if (isZeroed)
            {
                // By default we will zero init these LclVars
                initVal =
                    (typ == TYP_STRUCT) ? vnStore->VNForZeroObj(varDsc->GetLayout()) : vnStore->VNZeroForType(typ);
            }
            else
            {
                initVal = vnStore->VNForFunc(typ, VNF_InitVal, vnStore->VNForIntCon(lclNum));
            }
#ifdef TARGET_X86
            bool isVarargParam = (lclNum == lvaVarargsBaseOfStkArgs || lclNum == lvaVarargsHandleArg);
            if (isVarargParam)
                initVal = vnStore->VNForExpr(fgFirstBB); // a new, unique VN.
#endif
            assert(initVal != ValueNumStore::NoVN);

            LclSsaVarDsc* ssaDef = varDsc->GetPerSsaData(SsaConfig::FIRST_SSA_NUM);
            ssaDef->m_vnPair.SetBoth(initVal);
            ssaDef->SetBlock(fgFirstBB);
        }
    }
    // Give memory an initial value number (about which we know nothing).
    ValueNum memoryInitVal = vnStore->VNForFunc(TYP_HEAP, VNF_InitVal, vnStore->VNForIntCon(-1)); // Use -1 for memory.
    GetMemoryPerSsaData(SsaConfig::FIRST_SSA_NUM)->m_vnPair.SetBoth(memoryInitVal);
#ifdef DEBUG
    if (verbose)
    {
        printf("Memory Initial Value in BB01 is: " FMT_VN "\n", memoryInitVal);
    }
#endif // DEBUG

    ValueNumberState vs(this);
    vnState = &vs;

    // SSA has already computed a post-order taking EH successors into account.
    // Visiting that in reverse will ensure we visit a block's predecessors
    // before itself whenever possible.
    //
    BitVecTraits traits = m_dfsTree->PostOrderTraits();
    BitVec       visitedBlocks(BitVecOps::MakeEmpty(&traits));
    BasicBlock** postOrder      = m_dfsTree->GetPostOrder();
    unsigned     postOrderCount = m_dfsTree->GetPostOrderCount();
    for (unsigned i = postOrderCount; i != 0; i--)
    {
        BasicBlock* const block = postOrder[i - 1];
        fgValueNumberBlocks(block, visitedBlocks, &traits);
    }

#ifdef DEBUG
    JitTestCheckVN();
    fgDebugCheckExceptionSets();
#endif // DEBUG

    fgVNPassesCompleted++;
    vnState = nullptr;

    return PhaseStatus::MODIFIED_EVERYTHING;
}

//------------------------------------------------------------------------
// fgValueNumberBlocks: Run value numbering for a block or blocks in a loop
//
// Arguments:
//   block - block to value number (may already have been numbered)
//   visitedBlocks - blocks that have already had VNs assigned
//   traits - pointer to BitVecTraits describing visitedBlocks
//
// Notes:
//
//   Within the overall reverse post order, we want to ensure we visit all blocks in
//   a loop before any possible loop block successors. So if we visit a loop
//   header, we switch to visiting the loop blocks in RPO, and once we finish
//   that visitation, we try and refine loop header PHIs.
//
void Compiler::fgValueNumberBlocks(BasicBlock* block, BitVec& visitedBlocks, BitVecTraits* traits)
{
    // Because we're not following the strict RPO, we may have already visisted this block.
    //
    if (BitVecOps::IsMember(traits, visitedBlocks, block->bbPostorderNum))
    {
        return;
    }

    JITDUMP("Visiting " FMT_BB "\n", block->bbNum);

    if (block != fgFirstBB)
    {
        bool anyPredReachable = false;
        for (FlowEdge* pred = BlockPredsWithEH(block); pred != nullptr; pred = pred->getNextPredEdge())
        {
            BasicBlock* predBlock = pred->getSourceBlock();
            if (!vnState->IsReachableThroughPred(block, predBlock))
            {
                JITDUMP("  Unreachable through pred " FMT_BB "\n", predBlock->bbNum);
                continue;
            }

            JITDUMP("  Reachable through pred " FMT_BB "\n", predBlock->bbNum);
            anyPredReachable = true;
            break;
        }

        if (!anyPredReachable)
        {
            JITDUMP("  " FMT_BB " was proven unreachable\n", block->bbNum);
            vnState->SetUnreachable(block);
        }
    }

    fgValueNumberBlock(block);

    // Mark block as visited
    //
    BitVecOps::AddElemD(traits, visitedBlocks, block->bbPostorderNum);

    // Is block the head of a loop?
    //
    FlowGraphNaturalLoop* const loop = m_blockToLoop->GetLoop(block);
    if ((loop != nullptr) && (block == loop->GetHeader()))
    {
        // Yes. Visit all other loop blocks using the within-loop RPO.
        //
        loop->VisitLoopBlocksReversePostOrder([&](BasicBlock* block) {
            fgValueNumberBlocks(block, visitedBlocks, traits);
            return BasicBlockVisit::Continue;
        });

        // Re-value number all the PhiDefs in block
        //
        for (Statement* stmt = block->firstStmt(); (stmt != nullptr) && stmt->IsPhiDefnStmt();
             stmt            = stmt->GetNextStmt())
        {
            GenTreeLclVar* const newSsaDef = stmt->GetRootNode()->AsLclVar();
            fgValueNumberPhiDef(newSsaDef, block, /* isUpdate */ true);
        }

        fgValueNumberEquivalentHeaderPhiDefs(block);

        // TODO: Propagate those new VNs to their uses?
        //
    }
}

void Compiler::fgValueNumberBlock(BasicBlock* blk)
{
    compCurBB = blk;

    Statement* stmt = blk->firstStmt();

    // First: visit phis and check to see if all phi args have the same value.
    for (; (stmt != nullptr) && stmt->IsPhiDefnStmt(); stmt = stmt->GetNextStmt())
    {
#ifdef DEBUG
        if (verbose)
        {
            printf("\n***** " FMT_BB ", " FMT_STMT "(before)\n", blk->bbNum, stmt->GetID());
            gtDispTree(stmt->GetRootNode());
            printf("\n");
        }
#endif

        fgValueNumberPhiDef(stmt->GetRootNode()->AsLclVar(), blk);

#ifdef DEBUG
        if (verbose)
        {
            printf("\n***** " FMT_BB ", " FMT_STMT "(after)\n", blk->bbNum, stmt->GetID());
            gtDispTree(stmt->GetRootNode());
            printf("\n");
            if (stmt->GetNextStmt() != nullptr)
            {
                printf("---------\n");
            }
        }
#endif
    }

    ArrayStack<unsigned> phiArgSsaNums(getAllocator(CMK_ValueNumber));
    // Now do the same for each MemoryKind.
    for (MemoryKind memoryKind : allMemoryKinds())
    {
        // Is there a phi for this block?
        if (blk->bbMemorySsaPhiFunc[memoryKind] == nullptr)
        {
            ValueNum newMemoryVN = GetMemoryPerSsaData(blk->bbMemorySsaNumIn[memoryKind])->m_vnPair.GetLiberal();
            fgSetCurrentMemoryVN(memoryKind, newMemoryVN);
        }
        else
        {
            if ((memoryKind == ByrefExposed) && byrefStatesMatchGcHeapStates)
            {
                // The update for GcHeap will copy its result to ByrefExposed.
                assert(memoryKind < GcHeap);
                assert(blk->bbMemorySsaPhiFunc[memoryKind] == blk->bbMemorySsaPhiFunc[GcHeap]);
                continue;
            }

            ValueNum              newMemoryVN;
            FlowGraphNaturalLoop* loop = m_blockToLoop->GetLoop(blk);
            if (bbIsHandlerBeg(blk))
            {
                // We do not model memory SSA faithfully for handling (in particular, we do not model that
                // the handler may see memory states from intermediate points in the enclosed blocks)
                newMemoryVN = vnStore->VNForExpr(blk, TYP_HEAP);
            }
            else if ((loop != nullptr) && (loop->GetHeader() == blk))
            {
                newMemoryVN = fgMemoryVNForLoopSideEffects(memoryKind, blk, loop);
            }
            else
            {
                // Are all the VN's the same?
                BasicBlock::MemoryPhiArg* phiArgs = blk->bbMemorySsaPhiFunc[memoryKind];
                assert(phiArgs != BasicBlock::EmptyMemoryPhiDef);
                // There should be > 1 args to a phi.
                // But OSR might leave around "dead" try entry blocks...
                assert((phiArgs->m_nextArg != nullptr) || opts.IsOSR());
                phiArgSsaNums.Reset();

                JITDUMP("  Building memory phi def for block " FMT_BB ".\n", blk->bbNum);
                ValueNum sameVN = ValueNumStore::NoVN;

                while (phiArgs != nullptr)
                {
                    ValueNum phiArgVN = GetMemoryPerSsaData(phiArgs->GetSsaNum())->m_vnPair.GetLiberal();

                    if (phiArgSsaNums.Height() == 0)
                    {
                        sameVN = phiArgVN;
                    }
                    else
                    {
                        if ((phiArgVN == ValueNumStore::NoVN) || (phiArgVN != sameVN))
                        {
                            sameVN = ValueNumStore::NoVN;
                        }
                    }

                    phiArgSsaNums.Push(phiArgs->GetSsaNum());
                    phiArgs = phiArgs->m_nextArg;
                }
                if (sameVN != ValueNumStore::NoVN)
                {
                    newMemoryVN = sameVN;
                }
                else
                {
                    newMemoryVN = vnStore->VNForMemoryPhiDef(blk, phiArgSsaNums);
                }
            }
            GetMemoryPerSsaData(blk->bbMemorySsaNumIn[memoryKind])->m_vnPair.SetLiberal(newMemoryVN);
            fgSetCurrentMemoryVN(memoryKind, newMemoryVN);
            if ((memoryKind == GcHeap) && byrefStatesMatchGcHeapStates)
            {
                // Keep the CurMemoryVNs in sync
                fgSetCurrentMemoryVN(ByrefExposed, newMemoryVN);
            }
        }
#ifdef DEBUG
        if (verbose)
        {
            printf("The SSA definition for %s (#%d) at start of " FMT_BB " is ", memoryKindNames[memoryKind],
                   blk->bbMemorySsaNumIn[memoryKind], blk->bbNum);
            vnPrint(fgCurMemoryVN[memoryKind], 1);
            printf("\n");
        }
#endif // DEBUG
    }

    // Now iterate over the remaining statements, and their trees.
    for (; stmt != nullptr; stmt = stmt->GetNextStmt())
    {
#ifdef DEBUG
        if (verbose)
        {
            printf("\n***** " FMT_BB ", " FMT_STMT "(before)\n", blk->bbNum, stmt->GetID());
            gtDispTree(stmt->GetRootNode());
            printf("\n");
        }
#endif

        for (GenTree* const tree : stmt->TreeList())
        {
            // Set up ambient var referring to current tree.
            compCurTree = tree;
            fgValueNumberTree(tree);
            compCurTree = nullptr;
        }

#ifdef DEBUG
        if (verbose)
        {
            printf("\n***** " FMT_BB ", " FMT_STMT "(after)\n", blk->bbNum, stmt->GetID());
            gtDispTree(stmt->GetRootNode());
            printf("\n");
            if (stmt->GetNextStmt() != nullptr)
            {
                printf("---------\n");
            }
        }
#endif
    }

    for (MemoryKind memoryKind : allMemoryKinds())
    {
        if ((memoryKind == GcHeap) && byrefStatesMatchGcHeapStates)
        {
            // The update to the shared SSA data will have already happened for ByrefExposed.
            assert(memoryKind > ByrefExposed);
            assert(blk->bbMemorySsaNumOut[memoryKind] == blk->bbMemorySsaNumOut[ByrefExposed]);
            assert(GetMemoryPerSsaData(blk->bbMemorySsaNumOut[memoryKind])->m_vnPair.GetLiberal() ==
                   fgCurMemoryVN[memoryKind]);
            continue;
        }

        if (blk->bbMemorySsaNumOut[memoryKind] != blk->bbMemorySsaNumIn[memoryKind])
        {
            GetMemoryPerSsaData(blk->bbMemorySsaNumOut[memoryKind])->m_vnPair.SetLiberal(fgCurMemoryVN[memoryKind]);
        }
    }

    compCurBB = nullptr;
}

//------------------------------------------------------------------------
// fgValueNumberPhiDef: If a VN'd integer constant has a
// field sequence we want to keep track of, then register it in the side table.
//
// Arguments:
//   newSsaDef - lcl var node representing a phi definition
//   blk - block with the phi
//   isUpdate - true if the phi has already been numbered and this is a renumbering
//
void Compiler::fgValueNumberPhiDef(GenTreeLclVar* newSsaDef, BasicBlock* blk, bool isUpdate)
{
    ArrayStack<unsigned> phiArgSsaNums(getAllocator(CMK_ValueNumber));

    GenTreePhi*  phiNode = newSsaDef->AsLclVar()->Data()->AsPhi();
    ValueNumPair sameVNP;
    VNSet        loopInvariantCache(getAllocator(CMK_ValueNumber));

    for (GenTreePhi::Use& use : phiNode->Uses())
    {
        GenTreePhiArg* phiArg = use.GetNode()->AsPhiArg();
        if ((vnState != nullptr) && !vnState->IsReachableThroughPred(blk, phiArg->gtPredBB))
        {
            JITDUMP("  Phi arg [%06u] is unnecessary; path through pred " FMT_BB " cannot be taken\n",
                    dspTreeID(phiArg), phiArg->gtPredBB->bbNum);

            if ((use.GetNext() != nullptr) || (phiArgSsaNums.Height() > 0))
            {
                continue;
            }

            assert(!vnState->IsReachable(blk) || isUpdate);
            JITDUMP("  ..but no other path can, so we are using it anyway\n");
        }

        ValueNumPair phiArgVNP = lvaGetDesc(phiArg)->GetPerSsaData(phiArg->GetSsaNum())->m_vnPair;

        if (isUpdate && (phiArgVNP != phiArg->gtVNPair))
        {
            FlowGraphNaturalLoop* const blockLoop = m_loops->GetLoopByHeader(blk);
            bool const canUseNewVN = optVNIsLoopInvariant(phiArgVNP.GetConservative(), blockLoop, &loopInvariantCache);

            if (canUseNewVN)
            {
#ifdef DEBUG
                if (verbose)
                {
                    printf("Updating phi arg [%06u] VN from ", dspTreeID(phiArg));
                    vnpPrint(phiArg->gtVNPair, 0);
                    printf(" to ");
                    vnpPrint(phiArgVNP, 0);
                    printf("\n");
                }
#endif
            }
            else
            {
                JITDUMP("Can't update phi arg [%06u] with " FMT_VN " -- varies in " FMT_LP "\n", dspTreeID(phiArg),
                        phiArgVNP.GetConservative(), blockLoop->GetIndex());

                // Code below uses phiArgVNP, reset to the old value
                //
                phiArgVNP = phiArg->gtVNPair;
            }
        }

        phiArg->gtVNPair = phiArgVNP;

        if (phiArgSsaNums.Height() == 0)
        {
            // This is the first PHI argument
            sameVNP = phiArgVNP;
        }
        else
        {
            if ((sameVNP.GetLiberal() != phiArgVNP.GetLiberal()) ||
                (sameVNP.GetConservative() != phiArgVNP.GetConservative()))
            {
                // If this argument's VNs are different from "same" then change "same" to NoVN.
                // Note that this means that if any argument's VN is NoVN then the final result
                // will also be NoVN, which is what we want.
                sameVNP.SetBoth(ValueNumStore::NoVN);
            }
        }

        phiArgSsaNums.Push(phiArg->GetSsaNum());
    }

    LclSsaVarDsc* newSsaDefDsc = lvaGetDesc(newSsaDef)->GetPerSsaData(newSsaDef->GetSsaNum());
    ValueNumPair  newSsaDefVNP = newSsaDefDsc->m_vnPair;

    if (sameVNP.BothDefined())
    {
        // If all the args of the phi had the same value(s, liberal and conservative), then there wasn't really
        // a reason to have the phi -- just pass on that value.
        newSsaDefVNP = sameVNP;
    }
    else
    {
        // They were not the same; we need to create a phi definition.

        bool newPhiDef = true;
        if (isUpdate)
        {
            // For an update, the phi-def usually does not have any new
            // information -- it is still just the list of SSA args from preds.
            // The exception is if we were now able to prove that the block is
            // unreachable from one of the preds.
            VNPhiDef prevPhiDef;
            if (vnStore->GetPhiDef(newSsaDefDsc->m_vnPair.GetLiberal(), &prevPhiDef) &&
                (prevPhiDef.NumArgs == (unsigned)phiArgSsaNums.Height()))
            {
                newPhiDef = false;
            }
        }

        if (newPhiDef)
        {
            newSsaDefVNP.SetBoth(vnStore->VNForPhiDef(newSsaDef->TypeGet(), newSsaDef->GetLclNum(),
                                                      newSsaDef->GetSsaNum(), phiArgSsaNums));
        }
    }

#ifdef DEBUG
    if (isUpdate)
    {
        assert(!newSsaDefDsc->m_updated);
        newSsaDefDsc->m_origVNPair = newSsaDefDsc->m_vnPair;
        newSsaDefDsc->m_updated    = true;
    }
#endif

    newSsaDefDsc->m_vnPair = newSsaDefVNP;

#ifdef DEBUG
    if (verbose)
    {
        printf("SSA PHI definition: set VN of local %d/%d to ", newSsaDef->GetLclNum(), newSsaDef->GetSsaNum());
        vnpPrint(newSsaDefVNP, 1);
        printf(" %s.\n", sameVNP.BothDefined() ? "(all same)" : "");
    }
#endif // DEBUG

    newSsaDef->gtVNPair = vnStore->VNPForVoid();

    phiNode->gtVNPair = newSsaDefVNP;
}

//------------------------------------------------------------------------
// fgValueNumberEquivalentHeaderPhiDefs: Give equivalent phi definitions in a
//   loop header the same value number.
//
// Arguments:
//   header - loop header whose phi definitions have just been renumbered
//
// Notes:
//   Two phis in the same block are equivalent if, for each predecessor, their
//   args have the same value number. Both args from a given pred are values
//   at the end of that pred, so this holds even when the values flowing in on
//   the back edge vary from one iteration to the next.
//
//   The back edge phi args only carry loop invariant VNs (see fgValueNumberPhiDef),
//   so compare the VNs of the SSA defs instead.
//
//   Phis are paired up by a signature computed from their args, and then
//   confirmed by walking both arg lists in lockstep. SSA adds the args to all
//   the phis in a block in the same pred order, so we don't bother matching
//   phis whose args are in different orders.
//
void Compiler::fgValueNumberEquivalentHeaderPhiDefs(BasicBlock* header)
{
    if (bbIsHandlerBeg(header))
    {
        return;
    }

    // Compute the signature of the phi's type and args. Returns false if some
    // arg has no VN, in which case the phi can't be shown to be equivalent.
    //
    auto getSignature = [this](GenTreeLclVar* phiDef, unsigned* signature) -> bool {
        unsigned hash = (unsigned)lvaGetDesc(phiDef)->TypeGet();
        for (GenTreePhi::Use& use : phiDef->Data()->AsPhi()->Uses())
        {
            GenTreePhiArg* const arg = use.GetNode()->AsPhiArg();
            ValueNumPair const   vnp = lvaGetDesc(arg)->GetPerSsaData(arg->GetSsaNum())->m_vnPair;

            if (!vnp.BothDefined())
            {
                return false;
            }

            hash = (hash * 31) + arg->gtPredBB->bbID;
            hash = (hash * 31) + vnp.GetLiberal();
            hash = (hash * 31) + vnp.GetConservative();
        }

        *signature = hash;
        return true;
    };

    auto argsMatch = [this](GenTreeLclVar* phiDef1, GenTreeLclVar* phiDef2) -> bool {
        if (lvaGetDesc(phiDef1)->TypeGet() != lvaGetDesc(phiDef2)->TypeGet())
        {
            return false;
        }

        GenTreePhi::Use* use1 = phiDef1->Data()->AsPhi()->gtUses;
        GenTreePhi::Use* use2 = phiDef2->Data()->AsPhi()->gtUses;

        for (; (use1 != nullptr) && (use2 != nullptr); use1 = use1->GetNext(), use2 = use2->GetNext())
        {
            GenTreePhiArg* const arg1 = use1->GetNode()->AsPhiArg();
            GenTreePhiArg* const arg2 = use2->GetNode()->AsPhiArg();

            if ((arg1->gtPredBB != arg2->gtPredBB) || (lvaGetDesc(arg1)->GetPerSsaData(arg1->GetSsaNum())->m_vnPair !=
                                                       lvaGetDesc(arg2)->GetPerSsaData(arg2->GetSsaNum())->m_vnPair))
            {
                return false;
            }
        }

        return (use1 == nullptr) && (use2 == nullptr);
    };

    typedef JitHashTable<unsigned, JitSmallPrimitiveKeyFuncs<unsigned>, GenTreeLclVar*> SignatureToPhiDefMap;

    // Most headers have at most one candidate, so keep the first one aside and only
    // create the map if there are more.
    //
    GenTreeLclVar*        firstCandidate          = nullptr;
    unsigned              firstCandidateSignature = 0;
    SignatureToPhiDefMap* otherCandidates         = nullptr;

    for (Statement* stmt = header->firstStmt(); (stmt != nullptr) && stmt->IsPhiDefnStmt(); stmt = stmt->GetNextStmt())
    {
        GenTreeLclVar* const phiDef = stmt->GetRootNode()->AsLclVar();
        LclVarDsc* const     varDsc = lvaGetDesc(phiDef);

        if (varTypeIsSmall(varDsc) || varTypeIsStruct(varDsc))
        {
            continue;
        }

        LclSsaVarDsc* const ssaDef = varDsc->GetPerSsaData(phiDef->GetSsaNum());

        VNPhiDef ownPhiDef;
        if (!vnStore->GetPhiDef(ssaDef->m_vnPair.GetLiberal(), &ownPhiDef) ||
            (ownPhiDef.LclNum != phiDef->GetLclNum()) || (ownPhiDef.SsaDef != phiDef->GetSsaNum()))
        {
            // All args had the same VN, so the phi already has that VN.
            continue;
        }

        unsigned signature;
        if (!getSignature(phiDef, &signature))
        {
            continue;
        }

        GenTreeLclVar* otherDef = nullptr;
        if (firstCandidate == nullptr)
        {
            firstCandidate          = phiDef;
            firstCandidateSignature = signature;
            continue;
        }
        else if (signature == firstCandidateSignature)
        {
            otherDef = firstCandidate;
        }
        else
        {
            if (otherCandidates == nullptr)
            {
                otherCandidates = new (this, CMK_ValueNumber) SignatureToPhiDefMap(getAllocator(CMK_ValueNumber));
            }

            if (!otherCandidates->Lookup(signature, &otherDef))
            {
                otherCandidates->Set(signature, phiDef);
                continue;
            }
        }

        if (!argsMatch(phiDef, otherDef))
        {
            continue;
        }

        ValueNumPair const otherVNP = lvaGetDesc(otherDef)->GetPerSsaData(otherDef->GetSsaNum())->m_vnPair;

        JITDUMP("Phi def V%02u.%u in " FMT_BB " is equivalent to V%02u.%u; using its VN ", phiDef->GetLclNum(),
                phiDef->GetSsaNum(), header->bbNum, otherDef->GetLclNum(), otherDef->GetSsaNum());
        JITDUMPEXEC(vnpPrint(otherVNP, 1));
        JITDUMP("\n");

        // Uses in the loop were numbered with the phi's original VN, and may have
        // recorded it as a checked bound.
        //
        vnStore->CopyCheckedBoundFlags(ssaDef->m_vnPair.GetConservative(), otherVNP.GetConservative());

        ssaDef->m_vnPair                  = otherVNP;
        phiDef->Data()->AsPhi()->gtVNPair = otherVNP;
    }
}

//------------------------------------------------------------------------
// fgMemoryVNForLoopSideEffects: Compute the memory value number to use at
//   the start of a loop header.
//
// Arguments:
//   memoryKind - the kind of memory (GcHeap or ByrefExposed)
//   entryBlock - the loop header
//   loop       - the loop; entryBlock must be its header
//
// Returns:
//   The value number for memoryKind on entry to entryBlock.
//
// Notes:
//   The memory states flowing in along the back edges are not known yet when
//   the header is numbered, so instead of a phi this starts from the memory
//   state flowing in from the loop's single predecessor outside the loop, and
//   gives new unique values to the fields and array element types that the
//   loop's side effects say it may modify. If the loop has memory havoc effects,
//   or the header has more than one predecessor outside the loop, the result is
//   a new unique value number.
//
ValueNum Compiler::fgMemoryVNForLoopSideEffects(MemoryKind            memoryKind,
                                                BasicBlock*           entryBlock,
                                                FlowGraphNaturalLoop* loop)
{
#ifdef DEBUG
    if (verbose)
    {
        printf("Computing %s state for block " FMT_BB ", entry block for loop " FMT_LP ":\n",
               memoryKindNames[memoryKind], entryBlock->bbNum, loop->GetIndex());
    }
#endif // DEBUG

    const LoopSideEffects& sideEffs = m_loopSideEffects[loop->GetIndex()];

    // If this loop has memory havoc effects, just use a new, unique VN.
    if (sideEffs.HasMemoryHavoc[memoryKind])
    {
        ValueNum res = vnStore->VNForExpr(entryBlock, TYP_HEAP);
#ifdef DEBUG
        if (verbose)
        {
            printf("  Loop " FMT_LP " has memory havoc effect; heap state is new unique $%x.\n", loop->GetIndex(), res);
        }
#endif // DEBUG
        return res;
    }

    // Otherwise, find the predecessors of the entry block that are not in the loop.
    // If there is only one such, use its memory value as the "base."  If more than one,
    // use a new unique VN.
    // TODO-Cleanup: Ensure canonicalization creates loop preheaders properly for handlers
    // and simplify this logic.
    BasicBlock* nonLoopPred          = nullptr;
    bool        multipleNonLoopPreds = false;
    for (FlowEdge* pred = BlockPredsWithEH(entryBlock); pred != nullptr; pred = pred->getNextPredEdge())
    {
        BasicBlock* predBlock = pred->getSourceBlock();
        if (!loop->ContainsBlock(predBlock))
        {
            if (nonLoopPred == nullptr)
            {
                nonLoopPred = predBlock;
            }
            else
            {
#ifdef DEBUG
                if (verbose)
                {
                    printf("  Entry block has >1 non-loop preds: (at least) " FMT_BB " and " FMT_BB ".\n",
                           nonLoopPred->bbNum, predBlock->bbNum);
                }
#endif // DEBUG
                multipleNonLoopPreds = true;
                break;
            }
        }
    }
    if (multipleNonLoopPreds)
    {
        ValueNum res = vnStore->VNForExpr(entryBlock, TYP_HEAP);
#ifdef DEBUG
        if (verbose)
        {
            printf("  Therefore, memory state is new, fresh $%x.\n", res);
        }
#endif // DEBUG
        return res;
    }
    // Otherwise, there is a single non-loop pred.
    assert(nonLoopPred != nullptr);
    // What is its memory post-state?
    ValueNum newMemoryVN = GetMemoryPerSsaData(nonLoopPred->bbMemorySsaNumOut[memoryKind])->m_vnPair.GetLiberal();
    assert(newMemoryVN != ValueNumStore::NoVN); // We must have processed the single non-loop pred before reaching the
                                                // loop entry.

#ifdef DEBUG
    if (verbose)
    {
        printf("  Init %s state is $%x, with new, fresh VN at:\n", memoryKindNames[memoryKind], newMemoryVN);
    }
#endif // DEBUG
    // Modify "base" by setting all the modified fields/field maps/array maps to unknown values.
    // These annotations apply specifically to the GcHeap, where we disambiguate across such stores.
    if (memoryKind == GcHeap)
    {
        // First the fields/field maps.
        FieldHandleSet* fieldsMod = sideEffs.FieldsModified;
        if (fieldsMod != nullptr)
        {
            for (FieldHandleSet::Node* const ki : FieldHandleSet::KeyValueIteration(fieldsMod))
            {
                CORINFO_FIELD_HANDLE fldHnd    = ki->GetKey();
                FieldKindForVN       fieldKind = ki->GetValue();
                ValueNum             fldHndVN  = vnStore->VNForHandle(ssize_t(fldHnd), GTF_ICON_FIELD_HDL);

#ifdef DEBUG
                if (verbose)
                {
                    char        buffer[128];
                    const char* fldName = eeGetFieldName(fldHnd, false, buffer, sizeof(buffer));
                    printf("     VNForHandle(%s) is " FMT_VN "\n", fldName, fldHndVN);
                }
#endif // DEBUG

                // Instance fields and "complex" statics select "first field maps"
                // with a placeholder type. "Simple" statics select their own types.
                var_types fldMapType = (fieldKind == FieldKindForVN::WithBaseAddr) ? TYP_MEM : eeGetFieldType(fldHnd);

                newMemoryVN = vnStore->VNForMapStore(newMemoryVN, fldHndVN, vnStore->VNForExpr(entryBlock, fldMapType));
            }
        }
        // Now do the array maps.
        ClassHandleSet* elemTypesMod = sideEffs.ArrayElemTypesModified;
        if (elemTypesMod != nullptr)
        {
            for (const CORINFO_CLASS_HANDLE elemClsHnd : ClassHandleSet::KeyIteration(elemTypesMod))
            {
#ifdef DEBUG
                if (verbose)
                {
                    var_types elemTyp = DecodeElemType(elemClsHnd);
                    // If a valid class handle is given when the ElemType is set, DecodeElemType will
                    // return TYP_STRUCT, and elemClsHnd is that handle.
                    // Otherwise, elemClsHnd is NOT a valid class handle, and is the encoded var_types value.
                    if (elemTyp == TYP_STRUCT)
                    {
                        printf("     Array map %s[]\n", eeGetClassName(elemClsHnd));
                    }
                    else
                    {
                        printf("     Array map %s[]\n", varTypeName(elemTyp));
                    }
                }
#endif // DEBUG

                ValueNum elemTypeVN = vnStore->VNForHandle(ssize_t(elemClsHnd), GTF_ICON_CLASS_HDL);
                ValueNum uniqueVN   = vnStore->VNForExpr(entryBlock, TYP_MEM);
                newMemoryVN         = vnStore->VNForMapStore(newMemoryVN, elemTypeVN, uniqueVN);
            }
        }
    }
    else
    {
        // If there were any fields/elements modified, this should have been recorded as havoc
        // for ByrefExposed.
        assert(memoryKind == ByrefExposed);
        assert((sideEffs.FieldsModified == nullptr) || sideEffs.HasMemoryHavoc[memoryKind]);
        assert((sideEffs.ArrayElemTypesModified == nullptr) || sideEffs.HasMemoryHavoc[memoryKind]);
    }

#ifdef DEBUG
    if (verbose)
    {
        printf("  Final %s state is $%x.\n", memoryKindNames[memoryKind], newMemoryVN);
    }
#endif // DEBUG
    return newMemoryVN;
}

void Compiler::fgMutateGcHeap(GenTree* tree DEBUGARG(const char* msg))
{
    // Update the current memory VN, and if we're tracking the heap SSA # caused by this node, record it.
    recordGcHeapStore(tree, vnStore->VNForExpr(compCurBB, TYP_HEAP) DEBUGARG(msg));
}

void Compiler::fgMutateAddressExposedLocal(GenTree* tree DEBUGARG(const char* msg))
{
    // Update the current ByrefExposed VN, and if we're tracking the heap SSA # caused by this node, record it.
    recordAddressExposedLocalStore(tree, vnStore->VNForExpr(compCurBB, TYP_HEAP) DEBUGARG(msg));
}

void Compiler::recordGcHeapStore(GenTree* curTree, ValueNum gcHeapVN DEBUGARG(const char* msg))
{
    // bbMemoryDef must include GcHeap for any block that mutates the GC Heap
    // and GC Heap mutations are also ByrefExposed mutations
    assert((compCurBB->bbMemoryDef & memoryKindSet(GcHeap, ByrefExposed)) == memoryKindSet(GcHeap, ByrefExposed));
    fgSetCurrentMemoryVN(GcHeap, gcHeapVN);

    if (byrefStatesMatchGcHeapStates)
    {
        // Since GcHeap and ByrefExposed share SSA nodes, they need to share
        // value numbers too.
        fgSetCurrentMemoryVN(ByrefExposed, gcHeapVN);
    }
    else
    {
        // GcHeap and ByrefExposed have different defnums and VNs.  We conservatively
        // assume that this GcHeap store may alias any byref load/store, so don't
        // bother trying to record the map/select stuff, and instead just an opaque VN
        // for ByrefExposed
        fgSetCurrentMemoryVN(ByrefExposed, vnStore->VNForExpr(compCurBB, TYP_HEAP));
    }

#ifdef DEBUG
    if (verbose)
    {
        printf("  fgCurMemoryVN[GcHeap] assigned for %s at ", msg);
        Compiler::printTreeID(curTree);
        printf(" to VN: " FMT_VN ".\n", gcHeapVN);
    }
#endif // DEBUG

    // If byrefStatesMatchGcHeapStates is true, then since GcHeap and ByrefExposed share
    // their SSA map entries, the below will effectively update both.
    fgValueNumberRecordMemorySsa(GcHeap, curTree);
}

void Compiler::recordAddressExposedLocalStore(GenTree* curTree, ValueNum memoryVN DEBUGARG(const char* msg))
{
    // This should only happen if GcHeap and ByrefExposed are being tracked separately;
    // otherwise we'd go through recordGcHeapStore.
    assert(!byrefStatesMatchGcHeapStates);

    // bbMemoryDef must include ByrefExposed for any block that mutates an address-exposed local
    assert((compCurBB->bbMemoryDef & memoryKindSet(ByrefExposed)) != 0);
    fgSetCurrentMemoryVN(ByrefExposed, memoryVN);

#ifdef DEBUG
    if (verbose)
    {
        printf("  fgCurMemoryVN[ByrefExposed] assigned for %s at ", msg);
        Compiler::printTreeID(curTree);
        printf(" to VN: " FMT_VN ".\n", memoryVN);
    }
#endif // DEBUG

    fgValueNumberRecordMemorySsa(ByrefExposed, curTree);
}

void Compiler::fgSetCurrentMemoryVN(MemoryKind memoryKind, ValueNum newMemoryVN)
{
    assert(vnStore->VNIsValid(newMemoryVN));
    assert(vnStore->TypeOfVN(newMemoryVN) == TYP_HEAP);
    fgCurMemoryVN[memoryKind] = newMemoryVN;
}

void Compiler::fgValueNumberRecordMemorySsa(MemoryKind memoryKind, GenTree* tree)
{
    unsigned ssaNum;
    if (GetMemorySsaMap(memoryKind)->Lookup(tree, &ssaNum))
    {
        GetMemoryPerSsaData(ssaNum)->m_vnPair.SetLiberal(fgCurMemoryVN[memoryKind]);
#ifdef DEBUG
        if (verbose)
        {
            printf("Node ");
            Compiler::printTreeID(tree);
            printf(" sets %s SSA # %d to VN $%x: ", memoryKindNames[memoryKind], ssaNum, fgCurMemoryVN[memoryKind]);
            vnStore->vnDump(this, fgCurMemoryVN[memoryKind]);
            printf("\n");
        }
#endif // DEBUG
    }
}

// The input 'tree' is a leaf node that is a constant
// Assign the proper value number to the tree
void Compiler::fgValueNumberTreeConst(GenTree* tree)
{
    genTreeOps oper = tree->OperGet();
    var_types  typ  = tree->TypeGet();
    assert(GenTree::OperIsConst(oper));

    switch (typ)
    {
        case TYP_LONG:
        case TYP_ULONG:
        case TYP_INT:
        case TYP_UINT:
        case TYP_USHORT:
        case TYP_SHORT:
        case TYP_BYTE:
        case TYP_UBYTE:
            if (tree->IsIconHandle())
            {
                const GenTreeIntCon* cns         = tree->AsIntCon();
                const GenTreeFlags   handleFlags = tree->GetIconHandleFlag();
                tree->gtVNPair.SetBoth(vnStore->VNForHandle(cns->IconValue(), handleFlags));
                if ((handleFlags == GTF_ICON_CLASS_HDL) && (cns->GetCompileTimeHandle() != 0))
                {
                    // Skip registration when gtCompileTimeHandle is unknown (e.g., the node was created by
                    // BashToConst+gtFlags|=GTF_ICON_CLASS_HDL in optConstantAssertionProp). Overwriting an
                    // existing valid mapping with 0 would poison the map for any constant assertion-based
                    // re-flagging that happens to share the same iconValue as a real embedded handle node.
                    vnStore->AddToEmbeddedHandleMap(cns->IconValue(), cns->GetCompileTimeHandle());
                }
            }
            else if ((typ == TYP_LONG) || (typ == TYP_ULONG))
            {
                tree->gtVNPair.SetBoth(vnStore->VNForLongCon(tree->AsIntConCommon()->IntegralValue()));
            }
            else
            {
                tree->gtVNPair.SetBoth(vnStore->VNForIntCon(int(tree->AsIntConCommon()->IconValue())));
            }

            if (tree->IsCnsIntOrI())
            {
                fgValueNumberRegisterConstFieldSeq(tree->AsIntCon());
            }

            break;

#ifdef FEATURE_SIMD
        case TYP_SIMD8:
        {
            simd8_t simd8Val;
            memcpy(&simd8Val, &tree->AsVecCon()->gtSimdVal, sizeof(simd8_t));

            tree->gtVNPair.SetBoth(vnStore->VNForSimd8Con(simd8Val));
            break;
        }

        case TYP_SIMD12:
        {
            simd12_t simd12Val;
            memcpy(&simd12Val, &tree->AsVecCon()->gtSimdVal, sizeof(simd12_t));

            tree->gtVNPair.SetBoth(vnStore->VNForSimd12Con(simd12Val));
            break;
        }

        case TYP_SIMD16:
        {
            simd16_t simd16Val;
            memcpy(&simd16Val, &tree->AsVecCon()->gtSimdVal, sizeof(simd16_t));

            tree->gtVNPair.SetBoth(vnStore->VNForSimd16Con(simd16Val));
            break;
        }

#if defined(TARGET_XARCH)
        case TYP_SIMD32:
        {
            simd32_t simd32Val;
            memcpy(&simd32Val, &tree->AsVecCon()->gtSimdVal, sizeof(simd32_t));

            tree->gtVNPair.SetBoth(vnStore->VNForSimd32Con(simd32Val));
            break;
        }

        case TYP_SIMD64:
        {
            simd64_t simd64Val;
            memcpy(&simd64Val, &tree->AsVecCon()->gtSimdVal, sizeof(simd64_t));

            tree->gtVNPair.SetBoth(vnStore->VNForSimd64Con(simd64Val));
            break;
        }

#elif defined(TARGET_ARM64)
        case TYP_SIMD:
        {
            simdscalable_t simdVal = tree->AsVecCon()->gtSimdScalableVal;

            tree->gtVNPair.SetBoth(vnStore->VNForSimdScalableCon(simdVal));
            break;
        }

#endif // TARGET_XARCH

#if defined(FEATURE_MASKED_HW_INTRINSICS)
        case TYP_MASK:
        {
#if defined(TARGET_ARM64)
            simdmaskscalable_t simdmaskVal = tree->AsMskCon()->gtSimdScalableMaskVal;

            tree->gtVNPair.SetBoth(vnStore->VNForSimdMaskScalableCon(simdmaskVal));
            break;
#else
            simdmask_t simdmaskVal;
            memcpy(&simdmaskVal, &tree->AsMskCon()->gtSimdMaskVal, sizeof(simdmask_t));

            tree->gtVNPair.SetBoth(vnStore->VNForSimdMaskCon(simdmaskVal));
            break;
#endif // TARGET_ARM64
        }
#endif // FEATURE_MASKED_HW_INTRINSICS
#endif // FEATURE_SIMD

        case TYP_FLOAT:
        {
            float f32Cns = FloatingPointUtils::convertToSingle(tree->AsDblCon()->DconValue());
            tree->gtVNPair.SetBoth(vnStore->VNForFloatCon(f32Cns));
            break;
        }

        case TYP_DOUBLE:
        {
            tree->gtVNPair.SetBoth(vnStore->VNForDoubleCon(tree->AsDblCon()->DconValue()));
            break;
        }

        case TYP_REF:
            if (tree->AsIntConCommon()->IconValue() == 0)
            {
                tree->gtVNPair.SetBoth(ValueNumStore::VNForNull());
            }
            else
            {
                tree->gtVNPair.SetBoth(
                    vnStore->VNForHandle(ssize_t(tree->AsIntConCommon()->IconValue()), tree->GetIconHandleFlag()));

                fgValueNumberRegisterConstFieldSeq(tree->AsIntCon());
            }
            break;

        case TYP_BYREF:
            if (tree->AsIntConCommon()->IconValue() == 0)
            {
                tree->gtVNPair.SetBoth(ValueNumStore::VNForNull());
            }
            else
            {
                assert(tree->IsCnsIntOrI());

                if (tree->IsIconHandle())
                {
                    tree->gtVNPair.SetBoth(
                        vnStore->VNForHandle(ssize_t(tree->AsIntConCommon()->IconValue()), tree->GetIconHandleFlag()));

                    fgValueNumberRegisterConstFieldSeq(tree->AsIntCon());
                }
                else
                {
                    tree->gtVNPair.SetBoth(vnStore->VNForByrefCon((target_size_t)tree->AsIntConCommon()->IconValue()));
                }
            }
            break;

        default:
            unreached();
    }
}

//------------------------------------------------------------------------
// fgValueNumberRegisterConstFieldSeq: If a VN'd integer constant has a
// field sequence we want to keep track of, then register it in the side table.
//
// Arguments:
//   tree - the integer constant
//
void Compiler::fgValueNumberRegisterConstFieldSeq(GenTreeIntCon* tree)
{
    if (tree->GetFieldSeq() == nullptr)
    {
        return;
    }

    if (tree->GetFieldSeq()->GetKind() != FieldSeq::FieldKind::SimpleStaticKnownAddress)
    {
        return;
    }

    // For now we're interested only in SimpleStaticKnownAddress
    vnStore->AddToFieldAddressToFieldSeqMap(tree->gtVNPair.GetLiberal(), tree->GetFieldSeq());
}

//------------------------------------------------------------------------
// IsByrefStoreForwardingType: Can a store of this type to unknown memory be forwarded to a later load?
//
// Arguments:
//    type - The store or load type
//
// Return Value:
//    True for primitive types the target operates on as a single value.
//
static bool IsByrefStoreForwardingType(var_types type)
{
    switch (type)
    {
        case TYP_INT:
        case TYP_FLOAT:
        case TYP_DOUBLE:
            return true;
        case TYP_LONG:
            return LOWER_DECOMPOSE_LONGS == 0;
        case TYP_REF:
        case TYP_BYREF:
            return true;
        default:
            return false;
    }
}

//------------------------------------------------------------------------
// fgValueNumberStore: Does value numbering for a store.
//
// While this method does indeed give a VN to the store tree itself, its
// main objective is to update the various state that holds values, i.e.
// the per-SSA VNs for tracked variables and the heap states for analyzable
// (to fields and arrays) stores.
//
// Arguments:
//    tree - the store tree
//
void Compiler::fgValueNumberStore(GenTree* store)
{
    assert(store->OperIsStore());

    GenTree* value = store->Data();

    // Only normal values are to be stored in SSA defs, VN maps, etc.
    ValueNumPair valueExcSet;
    ValueNumPair valueVNPair;
    vnStore->VNPUnpackExc(value->gtVNPair, &valueVNPair, &valueExcSet);
    assert(valueVNPair.BothDefined());

    // Is the type being stored different from the type computed by "value"?
    if (value->TypeGet() != store->TypeGet())
    {
        if (store->OperIsInitBlkOp())
        {
            ValueNum initObjVN;
            if (value->IsIntegralConst(0))
            {
                initObjVN = vnStore->VNForZeroObj(store->GetLayout(this));
            }
            else
            {
                initObjVN = vnStore->VNForExpr(compCurBB, TYP_STRUCT);
            }

            valueVNPair.SetBoth(initObjVN);
        }
        else if (varTypeIsGC(value))
        {
            // A GC reference reinterpreted as another type (an unsafe IL store of a TYP_REF, or one of
            // morph's "Cast away GC" temps) is a raw address snapshot that is only valid until the
            // referent can next move, so give each store its own VN rather than letting CSE share one.
            valueVNPair.SetBoth(vnStore->VNForExpr(compCurBB, store->TypeGet()));
        }
        else
        {
            // This means that there is an implicit cast on the value.
            // We will add a cast function to reflect its possible narrowing.
            valueVNPair = vnStore->VNPairForCast(valueVNPair, store->TypeGet(), value->TypeGet());
        }
    }

    // Now, record the new VN for the store (performing the indicated "state update").
    switch (store->OperGet())
    {
        case GT_STORE_LCL_VAR:
        case GT_STORE_LCL_FLD:
        {
            bool normalize = store->OperIs(GT_STORE_LCL_FLD);
            auto visitDef  = [=](const auto& def) {
                fgValueNumberLocalStore(store, def, valueVNPair, normalize);
                return GenTree::VisitResult::Continue;
            };
            store->VisitLogicalLocalDefs(this, visitDef);
        }
        break;

        case GT_STOREIND:
        case GT_STORE_BLK:
        {
            if (store->AsIndir()->IsVolatile())
            {
                // For Volatile store indirection, first mutate GcHeap/ByrefExposed
                fgMutateGcHeap(store DEBUGARG("GTF_IND_VOLATILE - store"));
            }

            GenTree*  addr = store->AsIndir()->Addr();
            VNFuncApp funcApp;
            ValueNum  addrVN       = addr->gtVNPair.GetLiberal();
            bool      addrIsVNFunc = vnStore->GetVNFunc(vnStore->VNNormalValue(addrVN), &funcApp);

            GenTreeLclVarCommon* lclVarTree = nullptr;
            ssize_t              offset     = 0;
            ValueSize            storeSize  = store->AsIndir()->ValueSize();
            GenTree*             baseAddr   = nullptr;
            FieldSeq*            fldSeq     = nullptr;

            if (addrIsVNFunc && (funcApp.FuncIs(VNF_PtrToStatic)))
            {
                baseAddr = nullptr; // All VNF_PtrToStatic statics are currently "simple".
                fldSeq   = vnStore->FieldSeqVNToFieldSeq(funcApp.GetArg(1));
                offset   = vnStore->ConstantValue<ssize_t>(funcApp.GetArg(2));

                fgValueNumberFieldStore(store, baseAddr, fldSeq, offset, storeSize, valueVNPair.GetLiberal());
            }
            else if (addrIsVNFunc && (funcApp.FuncIs(VNF_PtrToArrElem)))
            {
                fgValueNumberArrayElemStore(store, &funcApp, storeSize, valueVNPair.GetLiberal());
            }
            else if (addr->IsFieldAddr(this, &baseAddr, &fldSeq, &offset))
            {
                assert(fldSeq != nullptr);
                fgValueNumberFieldStore(store, baseAddr, fldSeq, offset, storeSize, valueVNPair.GetLiberal());
            }
            else
            {
                assert(!store->HasAnyLocalDefs(this));
                if (store->OperIs(GT_STOREIND) && IsByrefStoreForwardingType(store->TypeGet()) &&
                    (value->TypeGet() == store->TypeGet()) && !store->AsIndir()->IsVolatile() &&
                    !(addrIsVNFunc && funcApp.FuncIs(VNF_PtrToLoc)))
                {
                    // Keep the rest of memory opaque; only an exact, same-type load can reuse this value.
                    ValueNum memoryVN =
                        vnStore->VNForFunc(TYP_HEAP, VNF_ByrefExposedStore, vnStore->VNNormalValue(addrVN),
                                           vnStore->VNNormalValue(addr->gtVNPair.GetConservative()),
                                           valueVNPair.GetLiberal(), vnStore->VNForExpr(compCurBB, TYP_HEAP));
                    recordGcHeapStore(store, memoryVN DEBUGARG("byref store"));
                    if (!byrefStatesMatchGcHeapStates)
                    {
                        // recordGcHeapStore made ByrefExposed opaque, but this store is also its current state.
                        fgSetCurrentMemoryVN(ByrefExposed, memoryVN);
                        fgValueNumberRecordMemorySsa(ByrefExposed, store);
                    }
                }
                else
                {
                    fgMutateGcHeap(store DEBUGARG("assign-of-IND"));
                }
            }
        }
        break;

        default:
            unreached();
    }

    // Stores produce no values, and as such are given the "Void" VN.
    ValueNumPair storeExcSet = valueExcSet;
    if (store->OperIsIndir())
    {
        storeExcSet = vnStore->VNPUnionExcSet(store->AsIndir()->Addr()->gtVNPair, storeExcSet);
    }
    store->gtVNPair = vnStore->VNPWithExc(vnStore->VNPForVoid(), storeExcSet);
}

//------------------------------------------------------------------------
// fgValueNumberSsaVarDef: Perform value numbering for an SSA variable use.
//
// Arguments:
//    lcl - the LCL_VAR node
//
void Compiler::fgValueNumberSsaVarDef(GenTreeLclVarCommon* lcl)
{
    assert(lcl->OperIs(GT_LCL_VAR) && lcl->HasSsaName());

    unsigned   lclNum = lcl->GetLclNum();
    LclVarDsc* varDsc = lvaGetDesc(lclNum);

    ValueNumPair wholeLclVarVNP = varDsc->GetPerSsaData(lcl->GetSsaNum())->m_vnPair;
    assert(wholeLclVarVNP.BothDefined());

    // Account for type mismatches.
    if (genActualType(varDsc) != genActualType(lcl))
    {
        if (genTypeSize(varDsc) != genTypeSize(lcl))
        {
            assert(varDsc->TypeIs(TYP_LONG) && lcl->TypeIs(TYP_INT));
            lcl->gtVNPair = vnStore->VNPairForCast(wholeLclVarVNP, lcl->TypeGet(), varDsc->TypeGet());
        }
        else
        {
            assert((varDsc->TypeIs(TYP_I_IMPL) && lcl->TypeIs(TYP_BYREF)) ||
                   (varDsc->TypeIs(TYP_BYREF) && lcl->TypeIs(TYP_I_IMPL)));
            lcl->gtVNPair = wholeLclVarVNP;
        }
    }
    else
    {
        lcl->gtVNPair = wholeLclVarVNP;
    }
}

//----------------------------------------------------------------------------------
// fgGetStaticFieldSeqAndAddress: Try to obtain a constant address with a FieldSeq from the
//    given tree. It can be either INT_CNS or e.g. ADD(INT_CNS, ADD(INT_CNS, INT_CNS))
//    tree where only one of the constants is expected to have a field sequence.
//
// Arguments:
//    vnStore    - ValueNumStore object
//    tree       - tree node to inspect
//    byteOffset - [Out] resulting byte offset
//    pFseq      - [Out] field sequence
//
// Return Value:
//    true if the given tree is a static field address
//
/* static */
bool Compiler::fgGetStaticFieldSeqAndAddress(ValueNumStore* vnStore,
                                             GenTree*       tree,
                                             ssize_t*       byteOffset,
                                             FieldSeq**     pFseq)
{
    VNFuncApp funcApp;
    if (vnStore->GetVNFunc(tree->gtVNPair.GetLiberal(), &funcApp) && (funcApp.FuncIs(VNF_PtrToStatic)))
    {
        FieldSeq* fseq = vnStore->FieldSeqVNToFieldSeq(funcApp.GetArg(1));
        // TODO-Cleanup: We may see null field seqs here due to how the base of
        // boxed statics are VN'd. We should get rid of this case.
        if ((fseq != nullptr) && (fseq->GetKind() == FieldSeq::FieldKind::SimpleStatic))
        {
            *byteOffset = vnStore->ConstantValue<ssize_t>(funcApp.GetArg(2));
            *pFseq      = fseq;
            return true;
        }
    }

    // Special cases for NativeAOT:
    //   ADD(ICON_STATIC, CNS_INT)                // nonGC-static base
    //   ADD(IND(ICON_STATIC_ADDR_PTR), CNS_INT)  // GC-static base
    // where CNS_INT has field sequence corresponding to field's offset
    if (tree->OperIs(GT_ADD) && tree->gtGetOp2()->IsCnsIntOrI() && !tree->gtGetOp2()->IsIconHandle())
    {
        GenTreeIntCon* cns2 = tree->gtGetOp2()->AsIntCon();
        if ((cns2->GetFieldSeq() != nullptr) && (cns2->GetFieldSeq()->GetKind() == FieldSeq::FieldKind::SimpleStatic))
        {
            *byteOffset = cns2->IconValue() - cns2->GetFieldSeq()->GetOffset();
            *pFseq      = cns2->GetFieldSeq();
            return true;
        }
    }

    // Accumulate final offset
    ssize_t val = 0;
    while (tree->OperIs(GT_ADD))
    {
        GenTree* op1   = tree->gtGetOp1();
        GenTree* op2   = tree->gtGetOp2();
        ValueNum op1vn = op1->gtVNPair.GetLiberal();
        ValueNum op2vn = op2->gtVNPair.GetLiberal();

        if (op1->gtVNPair.BothEqual() && vnStore->IsVNConstant(op1vn) && !vnStore->IsVNHandle(op1vn) &&
            varTypeIsIntegral(vnStore->TypeOfVN(op1vn)))
        {
            val += vnStore->CoercedConstantValue<ssize_t>(op1vn);
            tree = op2;
        }
        else if (op2->gtVNPair.BothEqual() && vnStore->IsVNConstant(op2vn) && !vnStore->IsVNHandle(op2vn) &&
                 varTypeIsIntegral(vnStore->TypeOfVN(op2vn)))
        {
            val += vnStore->CoercedConstantValue<ssize_t>(op2vn);
            tree = op1;
        }
        else
        {
            // We only inspect constants and additions
            return false;
        }
    }

    // Base address is expected to be static field's address
    ValueNum treeVN = tree->gtVNPair.GetLiberal();
    if (tree->gtVNPair.BothEqual() && vnStore->IsVNConstant(treeVN))
    {
        FieldSeq* fldSeq = vnStore->GetFieldSeqFromAddress(treeVN);
        if (fldSeq != nullptr)
        {
            assert(fldSeq->GetKind() == FieldSeq::FieldKind::SimpleStaticKnownAddress);
            *pFseq      = fldSeq;
            *byteOffset = vnStore->CoercedConstantValue<ssize_t>(treeVN) - fldSeq->GetOffset() + val;
            return true;
        }
    }

    return false;
}

//----------------------------------------------------------------------------------
// GetImmutableDataFromAddress: Given a tree representing an address, try to obtain
//    the actual content of the value stored at that address (of the given size).
//    The value is expected to be immutable (invariant).
//
// Arguments:
//    address - tree node representing the address
//    size    - size of the value to read
//    alloc   - allocator to use
//    ppValue - [out] resulting value
//
// Return Value:
//    true if the value was successfully obtained, false otherwise
//
bool Compiler::GetImmutableDataFromAddress(GenTree* address, int size, CompAllocator alloc, uint8_t** ppValue)
{
    assert(vnStore != nullptr);

    ssize_t   byteOffset = 0;
    FieldSeq* fieldSeq   = nullptr;

    // See if 'src' is a non-gc object handle.
    CORINFO_OBJECT_HANDLE obj = NO_OBJECT_HANDLE;
    if (GetObjectHandleAndOffset(address, &byteOffset, &obj) && ((size_t)byteOffset <= INT32_MAX))
    {
        assert(obj != NO_OBJECT_HANDLE);
        if (!info.compCompHnd->isObjectImmutable(obj))
        {
            return false;
        }
        *ppValue = new (alloc) uint8_t[(size_t)size];
        return info.compCompHnd->getObjectContent(obj, *ppValue, size, (int)byteOffset);
    }

    // See if 'src' is some static read-only field (including RVA)
    if (fgGetStaticFieldSeqAndAddress(vnStore, address, &byteOffset, &fieldSeq) && ((size_t)byteOffset <= INT32_MAX))
    {
        CORINFO_FIELD_HANDLE fld = fieldSeq->GetFieldHandle();
        if (fld == nullptr)
        {
            return false;
        }
        *ppValue = new (alloc) uint8_t[(size_t)size];
        return info.compCompHnd->getStaticFieldContent(fld, *ppValue, size, (int)byteOffset);
    }

    return false;
}

//----------------------------------------------------------------------------------
// GetObjectHandleAndOffset: Try to obtain a constant object handle with an offset from
//    the given tree.
//
// Arguments:
//    tree       - tree node to inspect
//    byteOffset - [Out] resulting byte offset
//    pObj       - [Out] constant object handle
//
// Return Value:
//    true if the given tree is a ObjHandle + CNS
//
bool Compiler::GetObjectHandleAndOffset(GenTree* tree, ssize_t* byteOffset, CORINFO_OBJECT_HANDLE* pObj)
{
    if (!tree->gtVNPair.BothEqual())
    {
        return false;
    }

    ValueNum treeVN = tree->gtVNPair.GetLiberal();
    if (treeVN == ValueNumStore::NoVN)
    {
        return false;
    }

    target_ssize_t offset = 0;
    vnStore->PeelOffsets(&treeVN, &offset);

    if (vnStore->IsVNObjHandle(treeVN))
    {
        *pObj       = vnStore->ConstantObjHandle(treeVN);
        *byteOffset = offset;
        return true;
    }
    return false;
}

//----------------------------------------------------------------------------------
// fgValueNumberConstLoad: Try to detect const_immutable_array[cns_index] tree
//    and apply a constant VN representing given element at cns_index in that array.
//
// Arguments:
//    tree - the GT_IND node
//
// Return Value:
//    true if the pattern was recognized and a new VN is assigned
//
bool Compiler::fgValueNumberConstLoad(GenTreeIndir* tree)
{
    if (!tree->gtVNPair.BothEqual())
    {
        return false;
    }

    // First, let's check if we can detect RVA[const_index] pattern to fold, e.g.:
    //
    //   static ReadOnlySpan<sbyte> RVA => new sbyte[] { -100, 100 }
    //
    //   sbyte GetVal() => RVA[1]; // fold to '100'
    //
    ssize_t               byteOffset     = 0;
    FieldSeq*             fieldSeq       = nullptr;
    CORINFO_OBJECT_HANDLE obj            = nullptr;
    int                   size           = (int)genTypeSize(tree->TypeGet());
    const int             maxElementSize = sizeof(simd_t);

    if (!tree->TypeIs(TYP_BYREF, TYP_STRUCT) &&
        fgGetStaticFieldSeqAndAddress(vnStore, tree->gtGetOp1(), &byteOffset, &fieldSeq))
    {
        CORINFO_FIELD_HANDLE fieldHandle = fieldSeq->GetFieldHandle();
        if ((fieldHandle != nullptr) && (size > 0) && (size <= maxElementSize) && ((size_t)byteOffset < INT_MAX))
        {
            uint8_t buffer[maxElementSize] = {0};
            if (info.compCompHnd->getStaticFieldContent(fieldHandle, buffer, size, (int)byteOffset))
            {
                ValueNum vn = vnStore->VNForGenericCon(tree->TypeGet(), buffer);
                tree->gtVNPair.SetBoth(vn);
                return true;
            }
        }
    }
    else if (!tree->TypeIs(TYP_REF, TYP_BYREF, TYP_STRUCT) &&
             GetObjectHandleAndOffset(tree->gtGetOp1(), &byteOffset, &obj))
    {
        // See if we can fold IND(ADD(FrozenObj, CNS)) to a constant
        assert(obj != nullptr);
        if ((size > 0) && (size <= maxElementSize) && ((size_t)byteOffset < INT_MAX))
        {
            uint8_t buffer[maxElementSize] = {0};
            if (info.compCompHnd->getObjectContent(obj, buffer, size, (int)byteOffset))
            {
                // If we have IND<size_t>(frozenObj) then it means we're reading object type
                // so make sure we report the constant as class handle
                if ((size == TARGET_POINTER_SIZE) && (byteOffset == 0))
                {
                    // In case of 64bit jit emitting 32bit codegen this handle will be 64bit
                    // value holding 32bit handle with upper half zeroed (hence, "= NULL").
                    // It's done to match the current crossgen/ILC behavior.
                    CORINFO_CLASS_HANDLE rawHandle = NULL;
                    memcpy(&rawHandle, buffer, TARGET_POINTER_SIZE);

                    void* pEmbedClsHnd;
                    void* embedClsHnd = (void*)info.compCompHnd->embedClassHandle(rawHandle, &pEmbedClsHnd);
                    if (pEmbedClsHnd == nullptr)
                    {
                        // getObjectContent doesn't support reading handles for AOT (NativeAOT) yet
                        tree->gtVNPair.SetBoth(vnStore->VNForHandle((ssize_t)embedClsHnd, GTF_ICON_CLASS_HDL));
                        return true;
                    }
                }
                else
                {
                    ValueNum vn = vnStore->VNForGenericCon(tree->TypeGet(), buffer);
                    assert(!vnStore->IsVNObjHandle(vn));
                    tree->gtVNPair.SetBoth(vn);
                    return true;
                }
            }
        }
    }

    // Throughput check, the logic below is only for USHORT (char)
    if (!tree->OperIs(GT_IND) || !tree->TypeIs(TYP_USHORT))
    {
        return false;
    }

    ValueNum  addrVN = tree->gtGetOp1()->gtVNPair.GetLiberal();
    VNFuncApp funcApp;
    if (!vnStore->GetVNFunc(addrVN, &funcApp))
    {
        return false;
    }

    // Is given VN representing a frozen object handle
    auto isCnsObjHandle = [](ValueNumStore* vnStore, ValueNum vn, CORINFO_OBJECT_HANDLE* handle) -> bool {
        if (vnStore->IsVNObjHandle(vn))
        {
            *handle = vnStore->ConstantObjHandle(vn);
            return true;
        }
        return false;
    };

    CORINFO_OBJECT_HANDLE objHandle = NO_OBJECT_HANDLE;
    size_t                index     = -1;

    // First, let see if we have PtrToArrElem
    if (funcApp.FuncIs(VNF_PtrToArrElem))
    {
        ValueNum arrVN  = funcApp.GetArg(1);
        ValueNum inxVN  = funcApp.GetArg(2);
        ssize_t  offset = vnStore->ConstantValue<ssize_t>(funcApp.GetArg(3));

        if (isCnsObjHandle(vnStore, arrVN, &objHandle) && (offset == 0) && vnStore->IsVNConstant(inxVN))
        {
            index = vnStore->CoercedConstantValue<size_t>(inxVN);
        }
    }
    else if (funcApp.FuncIs(VNF_ADD))
    {
        target_ssize_t dataOffset = 0;
        vnStore->PeelOffsets(&addrVN, &dataOffset);
        ValueNum baseVN = addrVN;

        if (isCnsObjHandle(vnStore, baseVN, &objHandle) && (dataOffset >= (ssize_t)OFFSETOF__CORINFO_String__chars) &&
            ((dataOffset % 2) == 0))
        {
            static_assert((OFFSETOF__CORINFO_String__chars % 2) == 0);
            index = (dataOffset - OFFSETOF__CORINFO_String__chars) / 2;
        }
    }

    USHORT charValue;
    if (((size_t)index < INT_MAX) && (objHandle != NO_OBJECT_HANDLE) &&
        info.compCompHnd->getStringChar(objHandle, (int)index, &charValue))
    {
        JITDUMP("Folding \"cns_str\"[%d] into %u", (int)index, (unsigned)charValue);

        tree->gtVNPair.SetBoth(vnStore->VNForIntCon(charValue));
        return true;
    }
    return false;
}

void Compiler::fgValueNumberTree(GenTree* tree)
{
    genTreeOps oper = tree->OperGet();
    var_types  typ  = tree->TypeGet();

    // Set when a forwarded load reads the address its forwarding store already dereferenced.
    bool addressAlreadyDereferenced = false;

    if (GenTree::OperIsConst(oper))
    {
        fgValueNumberTreeConst(tree);
    }
    else if (GenTree::OperIsLeaf(oper))
    {
        switch (oper)
        {
            case GT_LCL_ADDR:
            {
                unsigned lclNum  = tree->AsLclFld()->GetLclNum();
                unsigned lclOffs = tree->AsLclFld()->GetLclOffs();

                // For async functions resumption will give locals a new
                // address. We model that with a "frame version" argument that
                // changes inside async functions, but that is unchanged in
                // normal methods.
                ValueNum frameVersion =
                    compIsAsync() ? vnStore->VNForExpr(compCurBB, TYP_INT) : vnStore->VNZeroForType(TYP_INT);
                tree->gtVNPair.SetBoth(vnStore->VNForFunc(TYP_BYREF, VNF_PtrToLoc, vnStore->VNForIntCon(lclNum),
                                                          vnStore->VNForIntPtrCon(lclOffs), frameVersion));
                assert(lvaGetDesc(lclNum)->IsAddressExposed() || lvaGetDesc(lclNum)->IsDefinedViaAddress());
            }
            break;

            case GT_LCL_VAR:
            {
                GenTreeLclVarCommon* lcl    = tree->AsLclVarCommon();
                unsigned             lclNum = lcl->GetLclNum();
                LclVarDsc*           varDsc = lvaGetDesc(lclNum);

                if (lcl->HasSsaName())
                {
                    fgValueNumberSsaVarDef(lcl);
                }
                else if (varDsc->IsAddressExposed())
                {
                    // Address-exposed locals are part of ByrefExposed.
                    ValueNum loadVN = fgValueNumberByrefExposedLocalLoad(lcl->TypeGet(), lclNum, lcl->GetLclOffs());

                    lcl->gtVNPair.SetLiberal(loadVN);
                    lcl->gtVNPair.SetConservative(vnStore->VNForExpr(compCurBB, lcl->TypeGet()));
                }
                else
                {
                    // An untracked local, and other odd cases.
                    lcl->gtVNPair.SetBoth(vnStore->VNForExpr(compCurBB, lcl->TypeGet()));
                }

                // Treat Span lengths like array lengths: comparisons against them are worth analyzing.
                if (varDsc->IsNeverNegative() && lcl->TypeIs(TYP_INT))
                {
                    ValueNum lenVN = vnStore->VNConservativeNormalValue(lcl->gtVNPair);
                    if (!vnStore->IsVNConstant(lenVN))
                    {
                        vnStore->SetVNIsCheckedBound(lenVN);
                    }
                }
            }
            break;

            case GT_LCL_FLD:
            {
                GenTreeLclFld* lclFld = tree->AsLclFld();
                unsigned       lclNum = lclFld->GetLclNum();
                LclVarDsc*     varDsc = lvaGetDesc(lclNum);

                if (lclFld->HasSsaName())
                {
                    ValueNumPair lclVarValue = varDsc->GetPerSsaData(lclFld->GetSsaNum())->m_vnPair;
                    lclFld->gtVNPair = vnStore->VNPairForLoad(lclVarValue, lvaLclValueSize(lclNum), lclFld->TypeGet(),
                                                              lclFld->GetLclOffs(), lclFld->GetValueSize());
                }
                else if (varDsc->IsAddressExposed())
                {
                    // Address-exposed locals are part of ByrefExposed.
                    ValueNum loadVN =
                        fgValueNumberByrefExposedLocalLoad(lclFld->TypeGet(), lclNum, lclFld->GetLclOffs());

                    lclFld->gtVNPair.SetLiberal(loadVN);
                    lclFld->gtVNPair.SetConservative(vnStore->VNForExpr(compCurBB, lclFld->TypeGet()));
                }
                else
                {
                    // An untracked local, and other odd cases.
                    lclFld->gtVNPair.SetBoth(vnStore->VNForExpr(compCurBB, lclFld->TypeGet()));
                }

                // Treat Span lengths like array lengths: comparisons against them are worth analyzing.
                if (gtIsSpanLength(tree))
                {
                    ValueNum lenVN = vnStore->VNConservativeNormalValue(tree->gtVNPair);
                    if (!vnStore->IsVNConstant(lenVN))
                    {
                        vnStore->SetVNIsCheckedBound(lenVN);
                    }
                }
            }
            break;

            case GT_CATCH_ARG:
            case GT_ASYNC_CONTINUATION:
            case GT_CONTINUATION_MEMBER_OFFSET:
            case GT_SWIFT_ERROR:
                // We know nothing about the value of these.
                tree->gtVNPair.SetBoth(vnStore->VNForExpr(compCurBB, tree->TypeGet()));
                break;

            case GT_MEMORYBARRIER: // Leaf
                // For MEMORYBARRIER add an arbitrary side effect on GcHeap/ByrefExposed.
                fgMutateGcHeap(tree DEBUGARG("MEMORYBARRIER"));
                tree->gtVNPair = vnStore->VNPForVoid();
                break;

            // These do not represent values.
            case GT_NO_OP:
            case GT_NOP:
            case GT_GCPOLL:
            case GT_JMP:   // Control flow
            case GT_LABEL: // Control flow
                tree->gtVNPair = vnStore->VNPForVoid();
                break;

            case GT_PHI_ARG:
                // This one is special because we should never process it in this method: it should
                // always be taken care of, when needed, during pre-processing of a blocks phi definitions.
                assert(!"PHI_ARG in fgValueNumberTree");
                break;

            default:
                unreached();
        }
    }
    else if (GenTree::OperIsSimple(oper))
    {
        if ((oper == GT_IND) || (oper == GT_BLK))
        {
            // So far, we handle cases in which the address is a ptr-to-local, or if it's
            // a pointer to an object field or array element.  Other cases become uses of
            // the current ByrefExposed value and the pointer value, so that at least we
            // can recognize redundant loads with no stores between them.
            GenTree*  addr       = tree->AsIndir()->Addr();
            FieldSeq* fldSeq     = nullptr;
            GenTree*  baseAddr   = nullptr;
            bool      isVolatile = (tree->gtFlags & GTF_IND_VOLATILE) != 0;

            // See if the addr has any exceptional part.
            ValueNumPair addrNvnp;
            ValueNumPair addrXvnp;
            vnStore->VNPUnpackExc(addr->gtVNPair, &addrNvnp, &addrXvnp);

            if (tree->gtFlags & GTF_IND_INVARIANT)
            {
                assert(!isVolatile); // We don't expect both volatile and invariant

                bool returnsTypeHandle = false;
                if ((oper == GT_IND) && addr->TypeIs(TYP_REF) && tree->TypeIs(TYP_I_IMPL))
                {
                    // We try to access GC object's type, let's see if we know the exact type already
                    // First, we're trying to do that via gtGetClassHandle.
                    //
                    bool                 isExact   = false;
                    bool                 isNonNull = false;
                    CORINFO_CLASS_HANDLE handle    = gtGetClassHandle(addr, &isExact, &isNonNull);
                    if (isExact && (handle != NO_CLASS_HANDLE))
                    {
                        JITDUMP("IND(obj) is actually a class handle for %s\n", eeGetClassName(handle));
                        // Filter out all shared generic instantiations
                        if (!eeIsSharedInst(handle))
                        {
                            void* pEmbedClsHnd;
                            void* embedClsHnd = (void*)info.compCompHnd->embedClassHandle(handle, &pEmbedClsHnd);
                            if (pEmbedClsHnd == nullptr)
                            {
                                // Skip indirect handles for now since this path is mostly for PGO scenarios
                                assert(embedClsHnd != nullptr);
                                ValueNum handleVN = vnStore->VNForHandle((ssize_t)embedClsHnd, GTF_ICON_CLASS_HDL);
                                tree->gtVNPair    = vnStore->VNPWithExc(ValueNumPair(handleVN, handleVN), addrXvnp);

                                if (tree->IndirMayFault(this))
                                {
                                    // The value is known, but the load still dereferences "addr" and can
                                    // raise NullReferenceException. It has to be recorded here because
                                    // fgValueNumberAddExceptionSetForIndirection skips indirections whose
                                    // value numbers are constants.
                                    tree->gtVNPair = vnStore->VNPWithExc(tree->gtVNPair,
                                                                         fgValueNumberIndirNullCheckExceptions(addr));
                                }

                                returnsTypeHandle = true;
                            }
                        }
                    }
                    else
                    {
                        // Then, let's see if we can find JitNew at least
                        VNFuncApp  funcApp;
                        const bool addrIsVNFunc = vnStore->GetVNFunc(addrNvnp.GetLiberal(), &funcApp);
                        if (addrIsVNFunc && (funcApp.FuncIs(VNF_JitNew)) && addrNvnp.BothEqual())
                        {
                            tree->gtVNPair =
                                vnStore->VNPWithExc(ValueNumPair(funcApp.GetArg(0), funcApp.GetArg(0)), addrXvnp);
                            returnsTypeHandle = true;
                        }
                    }
                }

                if (!returnsTypeHandle)
                {
                    // TYP_REF check to improve TP since we mostly target invariant loads of
                    // frozen objects here
                    if (addr->TypeIs(TYP_REF) && fgValueNumberConstLoad(tree->AsIndir()))
                    {
                        // VN is assigned inside fgValueNumberConstLoad
                    }
                    else if (addr->IsIconHandle(GTF_ICON_STATIC_BOX_PTR))
                    {
                        // Indirections off of addresses for boxed statics represent bases for
                        // the address of the static itself. Here we will use "nullptr" for the
                        // field sequence and assume the actual static field will be appended to
                        // it later, as part of numbering the method table pointer offset addition.
                        assert(addrNvnp.BothEqual() && (addrXvnp == vnStore->VNPForEmptyExcSet()));
                        ValueNum boxAddrVN  = addrNvnp.GetLiberal();
                        ValueNum fieldSeqVN = vnStore->VNForFieldSeq(nullptr);
                        ValueNum offsetVN   = vnStore->VNForIntPtrCon(-TARGET_POINTER_SIZE);
                        ValueNum staticAddrVN =
                            vnStore->VNForFunc(tree->TypeGet(), VNF_PtrToStatic, boxAddrVN, fieldSeqVN, offsetVN);
                        tree->gtVNPair = ValueNumPair(staticAddrVN, staticAddrVN);
                    }
                    else // TODO-VNTypes: this code needs to encode the types of the indirections.
                    {
                        // Is this invariant indirect expected to always return a non-null value?
                        VNFunc loadFunc =
                            ((tree->gtFlags & GTF_IND_NONNULL) != 0) ? VNF_InvariantNonNullLoad : VNF_InvariantLoad;

                        // Special case: for initialized non-null 'static readonly' fields we want to keep field
                        // sequence to be able to fold their value
                        if ((loadFunc == VNF_InvariantNonNullLoad) && addr->IsIconHandle(GTF_ICON_CONST_PTR) &&
                            (addr->AsIntCon()->GetFieldSeq() != nullptr) &&
                            (addr->AsIntCon()->GetFieldSeq()->GetOffset() == addr->AsIntCon()->IconValue()))
                        {
                            addrNvnp.SetBoth(vnStore->VNForFieldSeq(addr->AsIntCon()->GetFieldSeq()));
                        }

                        tree->gtVNPair = vnStore->VNPairForFunc(tree->TypeGet(), loadFunc, addrNvnp);
                        tree->gtVNPair = vnStore->VNPWithExc(tree->gtVNPair, addrXvnp);
                    }
                }
            }
            else if (isVolatile)
            {
                // We just mutate GcHeap/ByrefExposed if isVolatile is true, and then do the read as normal.
                //
                // This allows:
                //   1: read s;
                //   2: volatile read s;
                //   3: read s;
                //
                // We should never assume that the values read by 1 and 2 are the same (because the heap was mutated
                // in between them)... but we *should* be able to prove that the values read in 2 and 3 are the
                // same.
                //
                fgMutateGcHeap(tree DEBUGARG("GTF_IND_VOLATILE - read"));

                // The value read by the GT_IND can immediately change
                ValueNum newUniq = vnStore->VNForExpr(compCurBB, tree->TypeGet());
                tree->gtVNPair   = vnStore->VNPWithExc(ValueNumPair(newUniq, newUniq), addrXvnp);
            }
            else
            {
                var_types loadType = tree->TypeGet();
                ssize_t   offset   = 0;
                VNFuncApp funcApp{VNF_COUNT};

                if (fgValueNumberConstLoad(tree->AsIndir()))
                {
                    // VN is assigned inside fgValueNumberConstLoad
                }
                else if (vnStore->GetVNFunc(addrNvnp.GetLiberal(), &funcApp) && (funcApp.FuncIs(VNF_PtrToStatic)))
                {
                    fldSeq = vnStore->FieldSeqVNToFieldSeq(funcApp.GetArg(1));
                    offset = vnStore->ConstantValue<ssize_t>(funcApp.GetArg(2));

                    // Note VNF_PtrToStatic statics are currently always "simple".
                    fgValueNumberFieldLoad(tree, /* baseAddr */ nullptr, fldSeq, offset);
                }
                else if (vnStore->GetVNFunc(addrNvnp.GetLiberal(), &funcApp) && (funcApp.FuncIs(VNF_PtrToArrElem)))
                {
                    fgValueNumberArrayElemLoad(tree, &funcApp);
                }
                else if (addr->IsFieldAddr(this, &baseAddr, &fldSeq, &offset))
                {
                    assert(fldSeq != nullptr);
                    fgValueNumberFieldLoad(tree, baseAddr, fldSeq, offset);
                }
                else // We don't know where the address points, so it is an ByrefExposed load.
                {
                    ValueNum addrVN = addr->gtVNPair.GetLiberal();
                    ValueNum loadVN;
                    if (IsByrefStoreForwardingType(typ) && vnStore->GetVNFunc(fgCurMemoryVN[ByrefExposed], &funcApp) &&
                        funcApp.FuncIs(VNF_ByrefExposedStore) &&
                        (funcApp.GetArg(0) == vnStore->VNNormalValue(addrVN)) &&
                        (vnStore->TypeOfVN(funcApp.GetArg(2)) == typ))
                    {
                        loadVN = funcApp.GetArg(2);
                        if (m_blockToLoop->GetLoop(compCurBB) != nullptr)
                        {
                            optRecordLoopMemoryDependence(tree, compCurBB, fgCurMemoryVN[ByrefExposed]);
                        }

                        // The store faults first on a null address, so this load cannot. This must hold for
                        // the actual address, not just its liberal value.
                        addressAlreadyDereferenced = funcApp.GetArg(1) == addrNvnp.GetConservative();
                    }
                    else
                    {
                        loadVN = fgValueNumberByrefExposedLoad(typ, addrVN);
                    }

                    tree->gtVNPair.SetLiberal(loadVN);
                    tree->gtVNPair.SetConservative(vnStore->VNForExpr(compCurBB, tree->TypeGet()));
                }

                tree->gtVNPair = vnStore->VNPWithExc(tree->gtVNPair, addrXvnp);
            }

            // Treat Span lengths like array lengths: comparisons against them are worth analyzing.
            if (gtIsSpanLength(tree))
            {
                ValueNum lenVN = vnStore->VNConservativeNormalValue(tree->gtVNPair);
                if (!vnStore->IsVNConstant(lenVN))
                {
                    vnStore->SetVNIsCheckedBound(lenVN);
                }
            }
        }
        else if (tree->OperIs(GT_CAST))
        {
            fgValueNumberCastTree(tree);
        }
#ifndef TARGET_64BIT
        else if (tree->OperIs(GT_MUL_LONG))
        {
            ValueNumPair op1vnp;
            ValueNumPair op1Xvnp;
            vnStore->VNPUnpackExc(tree->AsOp()->gtOp1->gtVNPair, &op1vnp, &op1Xvnp);

            ValueNumPair op2vnp;
            ValueNumPair op2Xvnp;
            vnStore->VNPUnpackExc(tree->AsOp()->gtOp2->gtVNPair, &op2vnp, &op2Xvnp);
            ValueNumPair excSetPair = vnStore->VNPExcSetUnion(op1Xvnp, op2Xvnp);

            ValueNumPair castOp1VNP = vnStore->VNPairForCast(op1vnp, TYP_LONG, TYP_INT, tree->IsUnsigned(), false);
            ValueNumPair castOp2VNP = vnStore->VNPairForCast(op2vnp, TYP_LONG, TYP_INT, tree->IsUnsigned(), false);
            ValueNumPair normalPair = vnStore->VNPairForFunc(TYP_LONG, VNFunc(GT_MUL), castOp1VNP, castOp2VNP);
            tree->gtVNPair          = vnStore->VNPWithExc(normalPair, excSetPair);
        }
#endif
        else if (tree->OperIs(GT_INTRINSIC))
        {
            fgValueNumberIntrinsic(tree);
        }
        else // Look up the VNFunc for the node
        {
            VNFunc vnf = GetVNFuncForNode(tree);

            if (ValueNumStore::VNFuncIsLegal(vnf))
            {
                if (GenTree::OperIsUnary(oper))
                {
                    assert(tree->gtGetOp1() != nullptr);
                    ValueNumPair op1VNP;
                    ValueNumPair op1VNPx;
                    vnStore->VNPUnpackExc(tree->AsOp()->gtOp1->gtVNPair, &op1VNP, &op1VNPx);

                    // If we are fetching the array length for an array ref that came from global memory
                    // then for CSE safety we must use the conservative value number for both
                    //
                    if (tree->OperIsArrLength() && ((tree->AsOp()->gtOp1->gtFlags & GTF_GLOB_REF) != 0))
                    {
                        // use the conservative value number for both when computing the VN for the ARR_LENGTH
                        op1VNP.SetBoth(op1VNP.GetConservative());
                    }

                    tree->gtVNPair = vnStore->VNPWithExc(vnStore->VNPairForFunc(tree->TypeGet(), vnf, op1VNP), op1VNPx);
                }
                else // we have a binary oper
                {
                    assert(GenTree::OperIsBinary(oper));

                    // Handle a few special cases: if we add a field offset constant to a PtrToXXX, we will get back a
                    // new
                    // PtrToXXX.

                    ValueNumPair op1vnp;
                    ValueNumPair op1Xvnp;
                    vnStore->VNPUnpackExc(tree->AsOp()->gtOp1->gtVNPair, &op1vnp, &op1Xvnp);

                    ValueNumPair op2vnp;
                    ValueNumPair op2Xvnp;
                    vnStore->VNPUnpackExc(tree->AsOp()->gtOp2->gtVNPair, &op2vnp, &op2Xvnp);
                    ValueNumPair excSetPair = vnStore->VNPExcSetUnion(op1Xvnp, op2Xvnp);

                    ValueNum newVN = ValueNumStore::NoVN;

                    // Check for the addition of a field offset constant
                    //
                    if ((oper == GT_ADD) && !tree->gtOverflowEx())
                    {
                        newVN = vnStore->ExtendPtrVN(tree->AsOp()->gtOp1, tree->AsOp()->gtOp2);
                    }

                    if (newVN != ValueNumStore::NoVN)
                    {
                        // We don't care about differences between liberal and conservative for pointer values.
                        tree->gtVNPair = vnStore->VNPWithExc(ValueNumPair(newVN, newVN), excSetPair);
                    }
                    else
                    {
                        VNFunc       vnf        = GetVNFuncForNode(tree);
                        ValueNumPair normalPair = vnStore->VNPairForFunc(tree->TypeGet(), vnf, op1vnp, op2vnp);
                        tree->gtVNPair          = vnStore->VNPWithExc(normalPair, excSetPair);
                        // For overflow checking operations the VNF_OverflowExc will be added below
                        // by fgValueNumberAddExceptionSet
                    }
                }
            }
            else // ValueNumStore::VNFuncIsLegal returns false
            {
                // Some of the genTreeOps that aren't legal VNFuncs so they get special handling.
                switch (oper)
                {
                    case GT_STORE_LCL_VAR:
                    case GT_STORE_LCL_FLD:
                    case GT_STOREIND:
                    case GT_STORE_BLK:
                        fgValueNumberStore(tree);
                        break;

                    case GT_STORE_LCL_VARS:
                    {
                        GenTree*     value  = tree->Data();
                        ValueNumPair normal = vnStore->VNPNormalPair(value->gtVNPair);
                        tree->VisitLogicalLocalDefs(this, [=](const auto& def) {
                            fgValueNumberLocalStore(tree, def, normal, true);
                            return GenTree::VisitResult::Continue;
                        });
                        tree->gtVNPair =
                            vnStore->VNPWithExc(ValueNumPair(ValueNumStore::VNForVoid(), ValueNumStore::VNForVoid()),
                                                vnStore->VNPExceptionSet(value->gtVNPair));
                        break;
                    }

                    case GT_COMMA:
                    {
                        ValueNumPair op1Xvnp = vnStore->VNPExceptionSet(tree->AsOp()->gtOp1->gtVNPair);
                        tree->gtVNPair       = vnStore->VNPWithExc(tree->AsOp()->gtOp2->gtVNPair, op1Xvnp);
                    }
                    break;

                    case GT_ARR_ADDR:
                        fgValueNumberArrIndexAddr(tree->AsArrAddr());
                        break;

                    case GT_MDARR_LENGTH:
                    case GT_MDARR_LOWER_BOUND:
                    {
                        VNFunc   mdarrVnf = (oper == GT_MDARR_LENGTH) ? VNF_MDArrLength : VNF_MDArrLowerBound;
                        GenTree* arrRef   = tree->AsMDArr()->ArrRef();
                        unsigned dim      = tree->AsMDArr()->Dim();

                        ValueNumPair arrVNP;
                        ValueNumPair arrVNPx;
                        vnStore->VNPUnpackExc(arrRef->gtVNPair, &arrVNP, &arrVNPx);

                        // If we are fetching the array length for an array ref that came from global memory
                        // then for CSE safety we must use the conservative value number for both.
                        //
                        if ((arrRef->gtFlags & GTF_GLOB_REF) != 0)
                        {
                            arrVNP.SetBoth(arrVNP.GetConservative());
                        }

                        ValueNumPair intPair;
                        intPair.SetBoth(vnStore->VNForIntCon(dim));

                        ValueNumPair normalPair = vnStore->VNPairForFunc(tree->TypeGet(), mdarrVnf, arrVNP, intPair);

                        tree->gtVNPair = vnStore->VNPWithExc(normalPair, arrVNPx);
                        break;
                    }

                    case GT_BOUNDS_CHECK:
                    {
                        ValueNumPair vnpIndex  = tree->AsBoundsChk()->GetIndex()->gtVNPair;
                        ValueNumPair vnpArrLen = tree->AsBoundsChk()->GetArrayLength()->gtVNPair;

                        ValueNumPair vnpExcSet = ValueNumStore::VNPForEmptyExcSet();

                        // And collect the exceptions  from Index and ArrLen
                        vnpExcSet = vnStore->VNPUnionExcSet(vnpIndex, vnpExcSet);
                        vnpExcSet = vnStore->VNPUnionExcSet(vnpArrLen, vnpExcSet);

                        // A bounds check node has no value, but may throw exceptions.
                        tree->gtVNPair = vnStore->VNPWithExc(vnStore->VNPForVoid(), vnpExcSet);

                        // next add the bounds check exception set for the current tree node
                        fgValueNumberAddExceptionSet(tree);

                        // Record non-constant value numbers that are used as arguments to bounds checks, so that
                        // assertion prop will know that comparisons against them are worth analyzing.
                        ValueNum indexVN =
                            vnStore->VNNormalValue(tree->AsBoundsChk()->GetIndex()->gtVNPair.GetConservative());
                        if ((indexVN != ValueNumStore::NoVN) && !vnStore->IsVNConstant(indexVN))
                        {
                            vnStore->SetVNIsCheckedBound(indexVN, true);
                        }

                        ValueNum lengthVN =
                            vnStore->VNNormalValue(tree->AsBoundsChk()->GetArrayLength()->gtVNPair.GetConservative());
                        if ((lengthVN != ValueNumStore::NoVN) && !vnStore->IsVNConstant(lengthVN))
                        {
                            vnStore->SetVNIsCheckedBound(lengthVN);
                        }
                    }
                    break;

                    case GT_XORR: // Binop
                    case GT_XAND: // Binop
                    case GT_XADD: // Binop
                    case GT_XCHG: // Binop
                    {
                        // For XADD and XCHG other intrinsics add an arbitrary side effect on GcHeap/ByrefExposed.
                        fgMutateGcHeap(tree DEBUGARG("Interlocked intrinsic"));

                        ValueNumPair vnpExcSet = ValueNumStore::VNPForEmptyExcSet();
                        vnpExcSet              = vnStore->VNPUnionExcSet(tree->AsIndir()->Addr()->gtVNPair, vnpExcSet);
                        vnpExcSet              = vnStore->VNPUnionExcSet(tree->AsIndir()->Data()->gtVNPair, vnpExcSet);

                        // The normal value is a new unique VN. The null reference exception will be added below.
                        tree->gtVNPair = vnStore->VNPUniqueWithExc(tree->TypeGet(), vnpExcSet);
                        break;
                    }

                    // These unary nodes do not produce values. Note that for NULLCHECK the
                    // additional exception will be added below by "fgValueNumberAddExceptionSet".
                    case GT_JTRUE:
                    case GT_SWITCH:
                    case GT_RETURN:
                    case GT_RETFILT:
                    case GT_RETURN_SUSPEND:
                    case GT_NULLCHECK:
                        if (tree->gtGetOp1() != nullptr)
                        {
                            tree->gtVNPair = vnStore->VNPWithExc(vnStore->VNPForVoid(),
                                                                 vnStore->VNPExceptionSet(tree->gtGetOp1()->gtVNPair));
                        }
                        else
                        {
                            tree->gtVNPair = vnStore->VNPForVoid();
                        }
                        break;

                    // GT_SWIFT_ERROR_RET is similar to GT_RETURN, but it's a binary node, and its return value is op2.
                    case GT_SWIFT_ERROR_RET:
                        if (tree->gtGetOp2() != nullptr)
                        {
                            // We have a return value and an error value.
                            ValueNumPair vnp;
                            ValueNumPair op1Xvnp;
                            ValueNumPair op2Xvnp;
                            vnStore->VNPUnpackExc(tree->gtGetOp1()->gtVNPair, &vnp, &op1Xvnp);
                            vnStore->VNPUnpackExc(tree->gtGetOp2()->gtVNPair, &vnp, &op2Xvnp);

                            const ValueNumPair excSetPair = vnStore->VNPExcSetUnion(op1Xvnp, op2Xvnp);
                            tree->gtVNPair                = vnStore->VNPWithExc(vnStore->VNPForVoid(), excSetPair);
                        }
                        else
                        {
                            // We only have the error value.
                            tree->gtVNPair = vnStore->VNPWithExc(vnStore->VNPForVoid(),
                                                                 vnStore->VNPExceptionSet(tree->gtGetOp1()->gtVNPair));
                        }
                        break;

                    // BOX and CKFINITE are passthrough nodes (like NOP). We'll add the exception for the latter later.
                    case GT_BOX:
                    case GT_CKFINITE:
                        tree->gtVNPair = tree->gtGetOp1()->gtVNPair;
                        break;

                    // These unary nodes will receive a unique VN.
                    // TODO-CQ: model INIT_VAL properly.
                    case GT_LCLHEAP:
                    case GT_INIT_VAL:
                        tree->gtVNPair =
                            vnStore->VNPUniqueWithExc(tree->TypeGet(),
                                                      vnStore->VNPExceptionSet(tree->gtGetOp1()->gtVNPair));
                        break;

                    case GT_BITCAST:
                    {
                        fgValueNumberBitCast(tree);
                        break;
                    }

                    default:
                        assert(!"Unhandled node in fgValueNumberTree");
                        tree->gtVNPair.SetBoth(vnStore->VNForExpr(compCurBB, tree->TypeGet()));
                        break;
                }
            }
        }

        // next we add any exception sets for the current tree node
        if (!addressAlreadyDereferenced)
        {
            fgValueNumberAddExceptionSet(tree);
        }
    }
    else
    {
        assert(GenTree::OperIsSpecial(oper));

        // TBD: We must handle these individually.  For now:
        switch (oper)
        {
            case GT_CALL:
                fgValueNumberCall(tree->AsCall());
                break;

#ifdef FEATURE_HW_INTRINSICS
            case GT_HWINTRINSIC:
                fgValueNumberHWIntrinsic(tree->AsHWIntrinsic());
                break;
#endif // FEATURE_HW_INTRINSICS

            case GT_CMPXCHG: // Specialop
            {
                // For CMPXCHG and other intrinsics add an arbitrary side effect on GcHeap/ByrefExposed.
                fgMutateGcHeap(tree DEBUGARG("Interlocked intrinsic"));

                GenTreeCmpXchg* const cmpXchg = tree->AsCmpXchg();

                assert(tree->OperIsImplicitIndir()); // special node with an implicit indirections

                GenTree* location  = cmpXchg->Addr();
                GenTree* value     = cmpXchg->Data();
                GenTree* comparand = cmpXchg->Comparand();

                ValueNumPair vnpExcSet = ValueNumStore::VNPForEmptyExcSet();

                // Collect the exception sets from our operands
                vnpExcSet = vnStore->VNPUnionExcSet(location->gtVNPair, vnpExcSet);
                vnpExcSet = vnStore->VNPUnionExcSet(value->gtVNPair, vnpExcSet);
                vnpExcSet = vnStore->VNPUnionExcSet(comparand->gtVNPair, vnpExcSet);

                // The normal value is a new unique VN.
                tree->gtVNPair = vnStore->VNPUniqueWithExc(tree->TypeGet(), vnpExcSet);

                // add the null check exception for 'location' to the tree's value number
                fgValueNumberAddExceptionSetForIndirection(tree, location);
                break;
            }

            case GT_ARR_ELEM:
                unreached(); // we expect these to be gone by the time value numbering runs
                break;

            // FIELD_LIST is an R-value that we currently don't model.
            case GT_FIELD_LIST:
                tree->gtVNPair.SetBoth(vnStore->VNForExpr(compCurBB, tree->TypeGet()));
                for (GenTreeFieldList::Use& use : tree->AsFieldList()->Uses())
                {
                    tree->gtVNPair =
                        vnStore->VNPWithExc(tree->gtVNPair, vnStore->VNPExceptionSet(use.GetNode()->gtVNPair));
                }
                break;

            case GT_SELECT:
            {
                GenTreeConditional* const conditional = tree->AsConditional();

                ValueNumPair condvnp;
                ValueNumPair condXvnp;
                vnStore->VNPUnpackExc(conditional->gtCond->gtVNPair, &condvnp, &condXvnp);

                ValueNumPair op1vnp;
                ValueNumPair op1Xvnp;
                vnStore->VNPUnpackExc(conditional->gtOp1->gtVNPair, &op1vnp, &op1Xvnp);

                ValueNumPair op2vnp;
                ValueNumPair op2Xvnp;
                vnStore->VNPUnpackExc(conditional->gtOp2->gtVNPair, &op2vnp, &op2Xvnp);

                // Collect the exception sets.
                ValueNumPair vnpExcSet = vnStore->VNPExcSetUnion(condXvnp, op1Xvnp);
                vnpExcSet              = vnStore->VNPExcSetUnion(vnpExcSet, op2Xvnp);

                // Get the normal value using the VN func.
                VNFunc vnf = GetVNFuncForNode(tree);
                assert(ValueNumStore::VNFuncIsLegal(vnf));
                ValueNumPair normalPair = vnStore->VNPairForFunc(tree->TypeGet(), vnf, condvnp, op1vnp, op2vnp);

                // Attach the combined exception set
                tree->gtVNPair = vnStore->VNPWithExc(normalPair, vnpExcSet);

                break;
            }

            default:
                assert(!"Unhandled special node in fgValueNumberTree");
                tree->gtVNPair.SetBoth(vnStore->VNForExpr(compCurBB, tree->TypeGet()));
                break;
        }
    }
#ifdef DEBUG
    if (verbose)
    {
        if (tree->gtVNPair.GetLiberal() != ValueNumStore::NoVN)
        {
            printf("N%03u ", tree->gtSeqNum);
            printTreeID(tree);
            printf(" ");
            gtDispNodeName(tree);
            if (tree->OperIsLocalStore())
            {
                gtDispLocal(tree->AsLclVarCommon(), nullptr);
            }
            else if (tree->OperIsLeaf())
            {
                gtDispLeaf(tree, nullptr);
            }
            printf(" => ");
            vnpPrint(tree->gtVNPair, 1);
            printf("\n");
        }
    }
#endif // DEBUG
}

void Compiler::fgValueNumberIntrinsic(GenTree* tree)
{
    assert(tree->OperIs(GT_INTRINSIC));
    GenTreeIntrinsic* intrinsic = tree->AsIntrinsic();
    ValueNumPair      arg0VNP, arg1VNP;
    ValueNumPair      arg0VNPx = ValueNumStore::VNPForEmptyExcSet();
    ValueNumPair      arg1VNPx = ValueNumStore::VNPForEmptyExcSet();

    vnStore->VNPUnpackExc(intrinsic->AsOp()->gtOp1->gtVNPair, &arg0VNP, &arg0VNPx);

    if (intrinsic->AsOp()->gtOp2 != nullptr)
    {
        vnStore->VNPUnpackExc(intrinsic->AsOp()->gtOp2->gtVNPair, &arg1VNP, &arg1VNPx);
    }

    if (IsMathIntrinsic(intrinsic->gtIntrinsicName) || IsBitCountingIntrinsic(intrinsic->gtIntrinsicName))
    {
        // GT_INTRINSIC is a currently a subtype of binary operators. But most of
        // the math intrinsics are actually unary operations.

        if (intrinsic->AsOp()->gtOp2 == nullptr)
        {
            intrinsic->gtVNPair =
                vnStore->VNPWithExc(vnStore->EvalMathFuncUnary(tree->TypeGet(), intrinsic->gtIntrinsicName, arg0VNP),
                                    arg0VNPx);
        }
        else
        {
            ValueNumPair newVNP =
                vnStore->EvalMathFuncBinary(tree->TypeGet(), intrinsic->gtIntrinsicName, arg0VNP, arg1VNP);
            ValueNumPair excSet = vnStore->VNPExcSetUnion(arg0VNPx, arg1VNPx);
            intrinsic->gtVNPair = vnStore->VNPWithExc(newVNP, excSet);
        }
    }
    else if ((intrinsic->gtIntrinsicName == NI_PRIMITIVE_SaturateToInt8) ||
             (intrinsic->gtIntrinsicName == NI_PRIMITIVE_SaturateToInt16) ||
             (intrinsic->gtIntrinsicName == NI_PRIMITIVE_SaturateToUInt8) ||
             (intrinsic->gtIntrinsicName == NI_PRIMITIVE_SaturateToUInt16))
    {
        // Unary integer-domain saturating conversions used by morph for non-FEATURE_HW_INTRINSICS
        // float/double -> small integral cast lowering. Model as an opaque unary VN function so
        // CSE/PRE work correctly without attempting constant folding here.
        assert(intrinsic->AsOp()->gtOp2 == nullptr);
        VNFunc vnf = VNF_Boundary;
        switch (intrinsic->gtIntrinsicName)
        {
            case NI_PRIMITIVE_SaturateToInt8:
                vnf = VNF_SaturateToInt8;
                break;
            case NI_PRIMITIVE_SaturateToInt16:
                vnf = VNF_SaturateToInt16;
                break;
            case NI_PRIMITIVE_SaturateToUInt8:
                vnf = VNF_SaturateToUInt8;
                break;
            case NI_PRIMITIVE_SaturateToUInt16:
                vnf = VNF_SaturateToUInt16;
                break;
            default:
                unreached();
        }
        intrinsic->gtVNPair = vnStore->VNPWithExc(vnStore->VNPairForFunc(intrinsic->TypeGet(), vnf, arg0VNP), arg0VNPx);
    }
    else if (intrinsic->gtIntrinsicName == NI_PRIMITIVE_Log2)
    {
        intrinsic->gtVNPair = vnStore->VNPUniqueWithExc(intrinsic->TypeGet(), arg0VNPx);
    }
    else
    {
        assert(intrinsic->gtIntrinsicName == NI_System_Object_GetType);

        // Try to fold obj.GetType() if we know the exact type of obj.
        bool                 isExact   = false;
        bool                 isNonNull = false;
        CORINFO_CLASS_HANDLE cls       = gtGetClassHandle(tree->gtGetOp1(), &isExact, &isNonNull);
        if ((cls != NO_CLASS_HANDLE) && isExact)
        {
            CORINFO_OBJECT_HANDLE typeObj = info.compCompHnd->getRuntimeTypePointer(cls);
            if (typeObj != nullptr)
            {
                ValueNum     handleVN = vnStore->VNForHandle((ssize_t)typeObj, GTF_ICON_OBJ_HDL);
                ValueNumPair excSet   = arg0VNPx;
                if (!isNonNull)
                {
                    // We know the exact type, but not that obj is non-null, so obj.GetType() may still
                    // throw a NullReferenceException. Fold the (non-exceptional) result to the exact
                    // runtime type handle while preserving the null check in the exception set - otherwise
                    // the constant value would suppress the NRE (see fgValueNumberAddExceptionSetForIndirection).
                    excSet = vnStore->VNPExcSetUnion(excSet, fgValueNumberIndirNullCheckExceptions(tree->gtGetOp1()));
                }
                intrinsic->gtVNPair = vnStore->VNPWithExc(ValueNumPair(handleVN, handleVN), excSet);
                return;
            }
        }

        intrinsic->gtVNPair =
            vnStore->VNPWithExc(vnStore->VNPairForFunc(intrinsic->TypeGet(), VNF_ObjGetType, arg0VNP), arg0VNPx);
    }
}

//------------------------------------------------------------------------
// fgValueNumberArrIndexAddr: Numbers the ARR_ADDR tree using VNF_PtrToArrElem.
//
// Arguments:
//    arrAddr - The GT_ARR_ADDR tree to number
//
void Compiler::fgValueNumberArrIndexAddr(GenTreeArrAddr* arrAddr)
{
    GenTree* arr   = nullptr;
    ValueNum inxVN = ValueNumStore::NoVN;
    arrAddr->ParseArrayAddress(this, &arr, &inxVN);

    if (arr == nullptr)
    {
        JITDUMP("    *** ARR_ADDR -- an unparsable array expression, assigning a new, unique VN\n");
        arrAddr->gtVNPair = vnStore->VNPUniqueWithExc(TYP_BYREF, vnStore->VNPExceptionSet(arrAddr->Addr()->gtVNPair));
        return;
    }

    // Get the element type equivalence class representative.
    var_types            elemType       = arrAddr->GetElemType();
    CORINFO_CLASS_HANDLE elemStructType = arrAddr->GetElemClassHandle();
    CORINFO_CLASS_HANDLE elemTypeEq     = EncodeElemType(elemType, elemStructType);
    ValueNum             elemTypeEqVN   = vnStore->VNForHandle(ssize_t(elemTypeEq), GTF_ICON_CLASS_HDL);
    JITDUMP("    VNForHandle(arrElemType: %s) is " FMT_VN "\n",
            (elemType == TYP_STRUCT) ? eeGetClassName(elemStructType) : varTypeName(elemType), elemTypeEqVN);

    ValueNum arrVN    = vnStore->VNNormalValue(arr->GetVN(VNK_Liberal));
    inxVN             = vnStore->VNNormalValue(inxVN);
    ValueNum offsetVN = vnStore->VNForIntPtrCon(0);

    ValueNum     arrAddrVN  = vnStore->VNForFunc(TYP_BYREF, VNF_PtrToArrElem, elemTypeEqVN, arrVN, inxVN, offsetVN);
    ValueNumPair arrAddrVNP = ValueNumPair(arrAddrVN, arrAddrVN);
    arrAddr->gtVNPair       = vnStore->VNPWithExc(arrAddrVNP, vnStore->VNPExceptionSet(arrAddr->Addr()->gtVNPair));
}

#ifdef FEATURE_HW_INTRINSICS
void Compiler::fgValueNumberHWIntrinsic(GenTreeHWIntrinsic* tree)
{
    NamedIntrinsic intrinsicId   = tree->GetHWIntrinsicId();
    GenTree*       addr          = nullptr;
    const bool     isMemoryLoad  = tree->OperIsMemoryLoad(&addr);
    const bool     isMemoryStore = !isMemoryLoad && tree->OperIsMemoryStore(&addr);

    // We do not model HWI stores precisely.
    if (isMemoryStore)
    {
        fgMutateGcHeap(tree DEBUGARG("HWIntrinsic - MemoryStore"));
    }
#if defined(TARGET_XARCH)
    else if (HWIntrinsicInfo::HasSpecialSideEffect_Barrier(intrinsicId))
    {
        // This is modeled the same as GT_MEMORYBARRIER
        fgMutateGcHeap(tree DEBUGARG("HWIntrinsic - Barrier"));
    }
#endif // TARGET_XARCH

    ValueNumPair excSetPair = ValueNumStore::VNPForEmptyExcSet();
    ValueNumPair normalPair = ValueNumPair();

    const size_t opCount = tree->GetOperandCount();

    if ((opCount > 3) || ((JitConfig.JitDisableSimdVN() & 2) == 2) ||
        HWIntrinsicInfo::HasSpecialSideEffect(intrinsicId))
    {
        // TODO-CQ: allow intrinsics with > 3 operands to be properly VN'ed.
        normalPair = vnStore->VNPairForExpr(compCurBB, tree->TypeGet());

        for (GenTree* operand : tree->Operands())
        {
            excSetPair = vnStore->VNPUnionExcSet(operand->gtVNPair, excSetPair);
        }
    }
    else
    {
        // The auxiliary type distinguishes overloads with the same operand bits, such as gather index widths.
        VNFunc   func = GetVNFuncForNode(tree);
        ValueNum simdTypeVN =
            vnStore->VNForSimdType(tree->GetSimdSize(), tree->GetSimdBaseType(), tree->GetAuxiliaryType());
        ValueNumPair resultTypeVNPair(simdTypeVN, simdTypeVN);

        JITDUMP("    simdTypeVN is ");
        JITDUMPEXEC(vnPrint(simdTypeVN, 1));
        JITDUMP("\n");

        auto getOperandVNs = [this, addr](GenTree* operand, ValueNumPair* pNormVNPair, ValueNumPair* pExcVNPair) {
            vnStore->VNPUnpackExc(operand->gtVNPair, pNormVNPair, pExcVNPair);

            // If we have a load operation we will use the fgValueNumberByrefExposedLoad
            // method to assign a value number that depends upon the current heap state.
            //
            if (operand == addr)
            {
                // We need to "insert" the "ByrefExposedLoad" VN somewhere here. We choose
                // to do so by effectively altering the semantics of "addr" operands, making
                // them represent "the load", on top of which the HWI func itself is applied.
                // This is a workaround, but doing this "properly" would entail adding the
                // heap and type VNs to HWI load funcs themselves.
                var_types loadType = operand->TypeGet();
                ValueNum  loadVN   = fgValueNumberByrefExposedLoad(loadType, pNormVNPair->GetLiberal());

                pNormVNPair->SetLiberal(loadVN);
                pNormVNPair->SetConservative(vnStore->VNForExpr(compCurBB, loadType));
            }
        };

        // There are some HWINTRINSICS operations that have zero args, i.e.  NI_Vector_Zero
        if (opCount == 0)
        {
            // There are zero arg HWINTRINSICS operations that encode the result type, i.e.  Vector128_AllBitSet
            normalPair = vnStore->VNPairForFunc(tree->TypeGet(), func, resultTypeVNPair);
            assert(vnStore->VNFuncArity(func) == 1);
        }
        else // HWINTRINSIC unary or binary or ternary operator.
        {
            ValueNumPair op1vnp;
            ValueNumPair op1Xvnp;
            getOperandVNs(tree->Op(1), &op1vnp, &op1Xvnp);

            if (opCount == 1)
            {
                ValueNum normalLVN =
                    vnStore->EvalHWIntrinsicFunUnary(tree, func, op1vnp.GetLiberal(), resultTypeVNPair.GetLiberal());
                ValueNum normalCVN;

                if (op1vnp.BothEqual())
                {
                    normalCVN = normalLVN;
                }
                else
                {
                    normalCVN = vnStore->EvalHWIntrinsicFunUnary(tree, func, op1vnp.GetConservative(),
                                                                 resultTypeVNPair.GetConservative());
                }

                normalPair = ValueNumPair(normalLVN, normalCVN);
                excSetPair = op1Xvnp;
            }
            else
            {
                ValueNumPair op2vnp;
                ValueNumPair op2Xvnp;
                getOperandVNs(tree->Op(2), &op2vnp, &op2Xvnp);

                if (opCount == 2)
                {
                    ValueNum normalLVN =
                        vnStore->EvalHWIntrinsicFunBinary(tree, func, op1vnp.GetLiberal(), op2vnp.GetLiberal(),
                                                          resultTypeVNPair.GetLiberal());
                    ValueNum normalCVN;

                    if (op1vnp.BothEqual() && op2vnp.BothEqual())
                    {
                        normalCVN = normalLVN;
                    }
                    else
                    {
                        normalCVN = vnStore->EvalHWIntrinsicFunBinary(tree, func, op1vnp.GetConservative(),
                                                                      op2vnp.GetConservative(),
                                                                      resultTypeVNPair.GetConservative());
                    }

                    normalPair = ValueNumPair(normalLVN, normalCVN);
                    excSetPair = vnStore->VNPExcSetUnion(op1Xvnp, op2Xvnp);
                }
                else
                {
                    assert(opCount == 3);

                    ValueNumPair op3vnp;
                    ValueNumPair op3Xvnp;
                    getOperandVNs(tree->Op(3), &op3vnp, &op3Xvnp);

                    ValueNum normalLVN =
                        vnStore->EvalHWIntrinsicFunTernary(tree, func, op1vnp.GetLiberal(), op2vnp.GetLiberal(),
                                                           op3vnp.GetLiberal(), resultTypeVNPair.GetLiberal());
                    ValueNum normalCVN;

                    if (op1vnp.BothEqual() && op2vnp.BothEqual() && op3vnp.BothEqual())
                    {
                        normalCVN = normalLVN;
                    }
                    else
                    {
                        normalCVN =
                            vnStore->EvalHWIntrinsicFunTernary(tree, func, op1vnp.GetConservative(),
                                                               op2vnp.GetConservative(), op3vnp.GetConservative(),
                                                               resultTypeVNPair.GetConservative());
                    }

                    normalPair = ValueNumPair(normalLVN, normalCVN);

                    excSetPair = vnStore->VNPExcSetUnion(op1Xvnp, op2Xvnp);
                    excSetPair = vnStore->VNPExcSetUnion(excSetPair, op3Xvnp);
                }
            }
        }
    }

    // Vector division can throw both arithmetic overflow, if signed, and divide by zero exceptions
    if (intrinsicId == NI_Vector_op_Division)
    {
        assert(opCount == 2);
        assert(varTypeIsInt(tree->GetSimdBaseType()));

        genTreeOps   oper = varTypeIsSigned(tree->GetSimdBaseType()) ? GT_DIV : GT_UDIV;
        ValueNumPair divisionExc =
            fgValueNumberDivisionExceptions(oper, tree->Op(1), tree->Op(2), tree->GetSimdBaseType());
        excSetPair = vnStore->VNPExcSetUnion(excSetPair, divisionExc);
    }

    // Some intrinsics should always be unique
    bool makeUnique = false;

    if (tree->OperIsConvertMaskToVector())
    {
        // We want to ensure that we get a TYP_MASK local to
        // ensure the relevant optimizations can kick in

        makeUnique = true;
    }

    if (makeUnique)
    {
        tree->gtVNPair = vnStore->VNPUniqueWithExc(tree->TypeGet(), excSetPair);
    }
    else
    {
        tree->gtVNPair = vnStore->VNPWithExc(normalPair, excSetPair);
    }

    // Currently, the only exceptions these intrinsics could throw are NREs.
    //
    if (isMemoryLoad || isMemoryStore)
    {
        // Most load operations are simple "IND<SIMD>(addr)" equivalents. However, there are exceptions such as AVX
        // "gather" operations, where the "effective" address - one from which the actual load will be performed and
        // NullReferenceExceptions are associated with does not match the value of "addr". We will punt handling those
        // precisely for now.
        switch (intrinsicId)
        {
#ifdef TARGET_XARCH
            case NI_X86Base_MaskMove:
            case NI_AVX_MaskStore:
            case NI_AVX2_MaskStore:
            case NI_AVX_MaskLoad:
            case NI_AVX2_MaskLoad:
            case NI_AVX2_GatherVector128:
            case NI_AVX2_GatherVector256:
            case NI_AVX2_GatherMaskVector128:
            case NI_AVX2_GatherMaskVector256:
            {
                ValueNumPair uniqAddrVNPair   = vnStore->VNPairForExpr(compCurBB, TYP_BYREF);
                ValueNumPair uniqExcVNPair    = vnStore->VNPairForFunc(TYP_REF, VNF_NullPtrExc, uniqAddrVNPair);
                ValueNumPair uniqExcSetVNPair = vnStore->VNPExcSetSingleton(uniqExcVNPair);

                tree->gtVNPair = vnStore->VNPWithExc(tree->gtVNPair, uniqExcSetVNPair);
            }
            break;
#endif // TARGET_XARCH

            default:
                fgValueNumberAddExceptionSetForIndirection(tree, addr);
                break;
        }
    }
}
#endif // FEATURE_HW_INTRINSICS

void Compiler::fgValueNumberCastTree(GenTree* tree)
{
    assert(tree->OperIs(GT_CAST));

    ValueNumPair srcVNPair        = tree->AsOp()->gtOp1->gtVNPair;
    var_types    castToType       = tree->CastToType();
    var_types    castFromType     = tree->CastFromType();
    bool         srcIsUnsigned    = tree->IsUnsigned();
    bool         hasOverflowCheck = tree->gtOverflowEx();

    assert(genActualType(castToType) == genActualType(tree->TypeGet())); // Ensure that the resultType is correct

    tree->gtVNPair = vnStore->VNPairForCast(srcVNPair, castToType, castFromType, srcIsUnsigned, hasOverflowCheck);
}

// Compute the ValueNumber for a cast operation
ValueNum ValueNumStore::VNForCast(ValueNum  srcVN,
                                  var_types castToType,
                                  var_types castFromType,
                                  bool      srcIsUnsigned, /* = false */
                                  bool      hasOverflowCheck)   /* = false */
{

    if ((castFromType == TYP_I_IMPL) && (castToType == TYP_BYREF) && IsVNHandle(srcVN))
    {
        // Omit cast for (h)CNS_INT [TYP_I_IMPL -> TYP_BYREF]
        return srcVN;
    }

    // The resulting type after performing the cast is always widened to a supported IL stack size
    var_types resultType = genActualType(castToType);

    // For integral unchecked casts, only the "int -> long" upcasts use
    // "srcIsUnsigned", to decide whether to use sign or zero extension.
    if (!hasOverflowCheck && !varTypeIsFloating(castToType) && (genTypeSize(castToType) <= genTypeSize(castFromType)))
    {
        srcIsUnsigned = false;
    }

    ValueNum srcExcVN;
    ValueNum srcNormVN;
    VNUnpackExc(srcVN, &srcNormVN, &srcExcVN);

    VNFunc   castFunc     = hasOverflowCheck ? VNF_CastOvf : VNF_Cast;
    ValueNum castTypeVN   = VNForCastOper(castToType, srcIsUnsigned);
    ValueNum resultNormVN = VNForFunc(resultType, castFunc, srcNormVN, castTypeVN);
    ValueNum resultExcVN  = srcExcVN;

    // Add an exception, except if folding took place.
    // We only fold checked casts that do not overflow.
    if (hasOverflowCheck && !IsVNConstant(resultNormVN))
    {
        ValueNum ovfChk = VNForFunc(TYP_REF, VNF_ConvOverflowExc, srcNormVN, castTypeVN);
        resultExcVN     = VNExcSetUnion(VNExcSetSingleton(ovfChk), srcExcVN);
    }

    ValueNum resultVN = VNWithExc(resultNormVN, resultExcVN);

    return resultVN;
}

// Compute the ValueNumberPair for a cast operation
ValueNumPair ValueNumStore::VNPairForCast(ValueNumPair srcVNPair,
                                          var_types    castToType,
                                          var_types    castFromType,
                                          bool         srcIsUnsigned, /* = false */
                                          bool         hasOverflowCheck)      /* = false */
{
    ValueNum srcLibVN = srcVNPair.GetLiberal();
    ValueNum srcConVN = srcVNPair.GetConservative();

    ValueNum castLibVN = VNForCast(srcLibVN, castToType, castFromType, srcIsUnsigned, hasOverflowCheck);
    ValueNum castConVN;

    if (srcVNPair.BothEqual())
    {
        castConVN = castLibVN;
    }
    else
    {
        castConVN = VNForCast(srcConVN, castToType, castFromType, srcIsUnsigned, hasOverflowCheck);
    }

    return {castLibVN, castConVN};
}

//------------------------------------------------------------------------
// fgValueNumberBitCast: Value number a bitcast.
//
// Arguments:
//    tree - The tree performing the bitcast
//
void Compiler::fgValueNumberBitCast(GenTree* tree)
{
    assert(tree->OperIs(GT_BITCAST));

    ValueNumPair srcVNPair  = tree->gtGetOp1()->gtVNPair;
    var_types    castToType = tree->TypeGet();

    ValueNumPair srcNormVNPair;
    ValueNumPair srcExcVNPair;
    vnStore->VNPUnpackExc(srcVNPair, &srcNormVNPair, &srcExcVNPair);

    ValueNumPair resultNormVNPair =
        vnStore->VNPairForBitCast(srcNormVNPair, castToType, ValueSize::FromJitType(castToType));
    ValueNumPair resultExcVNPair = srcExcVNPair;

    tree->gtVNPair = vnStore->VNPWithExc(resultNormVNPair, resultExcVNPair);
}

//------------------------------------------------------------------------
// EncodeBitCastType: Encode the target type of a bitcast.
//
// In most cases, it is sufficient to simply encode the numerical value of
// "castToType", as "size" will be implicitly encoded in the source VN's
// type. There is one instance where this is not true: small structs, as
// numbering, much like IR, does not support "true" small types. Thus, we
// encode structs (all of them, for simplicity) specially.
//
// Arguments:
//    castToType - The target type
//    size       - Its size
//
// Return Value:
//    Value number representing the target type.
//
ValueNum ValueNumStore::EncodeBitCastType(var_types castToType, ValueSize size)
{
    if (!size.IsExact())
    {
        assert(varTypeHasUnknownSize(castToType));
        return VNForIntCon(castToType);
    }

    unsigned exactSize = size.GetExact();

    if (castToType != TYP_STRUCT)
    {
        assert(exactSize == genTypeSize(castToType));
        return VNForIntCon(castToType);
    }

    assert(exactSize != 0);
    return VNForIntCon(TYP_COUNT + exactSize);
}

//------------------------------------------------------------------------
// DecodeBitCastType: Decode the target type of a bitcast.
//
// Decodes VNs produced by "EncodeBitCastType".
//
// Arguments:
//    castToTypeVN - VN representing the target type
//    pSize        - [out] parameter for the size of the target type
//
// Return Value:
//    The target type.
//
var_types ValueNumStore::DecodeBitCastType(ValueNum castToTypeVN, unsigned* pSize)
{
    unsigned encodedType = ConstantValue<unsigned>(castToTypeVN);

    if (encodedType < TYP_COUNT)
    {
        var_types castToType = static_cast<var_types>(encodedType);

        *pSize = genTypeSize(castToType);
        return castToType;
    }

    *pSize = encodedType - TYP_COUNT;
    return TYP_STRUCT;
}

//------------------------------------------------------------------------
// VNForBitCast: Get the VN representing bitwise reinterpretation of types.
//
// Arguments:
//    srcVN      - (VN of) the value being cast from
//    castToType - The type being cast to
//    size       - Size of the target type
//
// Return Value:
//    The value number representing "IND<castToType>(ADDR(srcVN))". Notably,
//    this includes the special sign/zero-extension semantic for small types.
//
// Notes:
//    Bitcasts play a very significant role of representing identity (entire)
//    selections and stores in the physical maps: when we have to "normalize"
//    the types, we need something that represents a "nop" in the selection
//    process, and "VNF_BitCast" is that function. See also the notes for
//    "VNForLoadStoreBitCast".
//
ValueNum ValueNumStore::VNForBitCast(ValueNum srcVN, var_types castToType, ValueSize size)
{
    // BitCast<type one>(BitCast<type two>(x)) => BitCast<type one>(x).
    // This ensures we do not end up with pathologically long chains of
    // bitcasts in physical maps. We could do a similar optimization in
    // "VNForMapPhysical[Store|Select]"; we presume that's not worth it,
    // and it is better TP-wise to skip bitcasts "lazily" when doing the
    // selection, as the scenario where they are expected to be common,
    // single-field structs, implies short selection chains.
    VNFuncApp srcVNFunc{VNF_COUNT};
    if (GetVNFunc(srcVN, &srcVNFunc) && (srcVNFunc.FuncIs(VNF_BitCast)))
    {
        srcVN = srcVNFunc.GetArg(0);
    }

    var_types srcType = TypeOfVN(srcVN);

    if (srcType == castToType)
    {
        return srcVN;
    }

    assert((castToType != TYP_STRUCT) || (srcType != TYP_STRUCT));

    if (srcVNFunc.FuncIs(VNF_ZeroObj))
    {
        return VNZeroForType(castToType);
    }

    // Null is all zero bits.
    if ((srcVN == VNForNull()) && (castToType != TYP_STRUCT))
    {
        return VNZeroForType(castToType);
    }

    return VNForFunc(castToType, VNF_BitCast, srcVN, EncodeBitCastType(castToType, size));
}

//------------------------------------------------------------------------
// VNPairForBitCast: VNForBitCast applied to a ValueNumPair.
//
ValueNumPair ValueNumStore::VNPairForBitCast(ValueNumPair srcVNPair, var_types castToType, ValueSize size)
{
    ValueNum srcLibVN = srcVNPair.GetLiberal();
    ValueNum srcConVN = srcVNPair.GetConservative();

    ValueNum bitCastLibVN = VNForBitCast(srcLibVN, castToType, size);
    ValueNum bitCastConVN;

    if (srcVNPair.BothEqual())
    {
        bitCastConVN = bitCastLibVN;
    }
    else
    {
        bitCastConVN = VNForBitCast(srcConVN, castToType, size);
    }

    return ValueNumPair(bitCastLibVN, bitCastConVN);
}

void Compiler::fgValueNumberHelperCallFunc(GenTreeCall* call, VNFunc vnf, ValueNumPair vnpExc)
{
    unsigned nArgs = ValueNumStore::VNFuncArity(vnf);
    assert(vnf != VNF_Boundary);
    CallArgs* args                    = &call->gtArgs;
    bool      generateUniqueVN        = false;
    bool      useEntryPointAddrAsArg0 = false;

    switch (vnf)
    {
        case VNF_JitNew:
        {
            generateUniqueVN = true;
            vnpExc           = ValueNumStore::VNPForEmptyExcSet();
        }
        break;

        case VNF_JitNewArr:
        case VNF_JitNewLclArr:
        {
            generateUniqueVN  = true;
            ValueNumPair vnp1 = vnStore->VNPNormalPair(args->GetUserArgByIndex(1)->GetNode()->gtVNPair);

            // The New Array helper may throw an overflow exception
            vnpExc = vnStore->VNPExcSetSingleton(vnStore->VNPairForFunc(TYP_REF, VNF_NewArrOverflowExc, vnp1));
        }
        break;

        case VNF_JitNewMdArr:
        {
            // TODO-MDArray: support value numbering new MD array helper
            generateUniqueVN = true;
        }
        break;

        case VNF_Box:
        case VNF_BoxNullable:
        {
            // Generate unique VN so, VNForFunc generates a unique value number for box nullable.
            // Alternatively instead of using vnpUniq below in VNPairForFunc(...),
            // we could use the value number of what the byref arg0 points to.
            //
            // But retrieving the value number of what the byref arg0 points to is quite a bit more work
            // and doing so only very rarely allows for an additional optimization.
            generateUniqueVN = true;
        }
        break;

        case VNF_JitReadyToRunNew:
        {
            generateUniqueVN        = true;
            vnpExc                  = ValueNumStore::VNPForEmptyExcSet();
            useEntryPointAddrAsArg0 = true;
        }
        break;

        case VNF_JitReadyToRunNewArr:
        case VNF_JitReadyToRunNewLclArr:
        {
            generateUniqueVN  = true;
            ValueNumPair vnp1 = vnStore->VNPNormalPair(args->GetUserArgByIndex(0)->GetNode()->gtVNPair);

            // The New Array helper may throw an overflow exception
            vnpExc = vnStore->VNPExcSetSingleton(vnStore->VNPairForFunc(TYP_REF, VNF_NewArrOverflowExc, vnp1));
            useEntryPointAddrAsArg0 = true;
        }
        break;

        case VNF_ReadyToRunStaticBaseGC:
        case VNF_ReadyToRunStaticBaseNonGC:
        case VNF_ReadyToRunStaticBaseThread:
        case VNF_ReadyToRunStaticBaseThreadNoctor:
        case VNF_ReadyToRunStaticBaseThreadNonGC:
        case VNF_ReadyToRunGenericStaticBase:
        case VNF_ReadyToRunIsInstanceOf:
        case VNF_ReadyToRunCastClass:
        case VNF_ReadyToRunGenericHandle:
        case VNF_ReadyToRunVirtualFuncPtr:
        {
            useEntryPointAddrAsArg0 = true;
        }
        break;

        default:
        {
            assert(s_helperCallProperties.IsPure(call->GetHelperNum()));

#ifdef DEBUG
            for (CallArg& arg : call->gtArgs.Args())
            {
                assert(!arg.AbiInfo.IsPassedByReference() &&
                       "Helpers taking implicit byref arguments should not be marked as pure");
            }
#endif
        }
        break;
    }

    if (generateUniqueVN)
    {
        nArgs--;
    }

    ValueNumPair vnpUniq;
    if (generateUniqueVN)
    {
        // Generate unique VN so, VNForFunc generates a unique value number.
        vnpUniq.SetBoth(vnStore->VNForExpr(compCurBB, call->TypeGet()));
    }

    if (call->GetIndirectionCellArgKind() != WellKnownArg::None)
    {
        // If we are VN'ing a call with indirection cell arg (e.g. because this
        // is a helper in a R2R compilation) then morph should already have
        // added this arg, so we do not need to use EntryPointAddrAsArg0
        // because the indirection cell itself allows us to disambiguate.
        useEntryPointAddrAsArg0 = false;
    }

    CallArg* curArg = args->Args().begin().GetArg();

#if defined(TARGET_WASMARCH)
    if (curArg->GetWellKnownArg() == WellKnownArg::WasmShadowStackPointer)
    {
        // Ignore the Wasm shadow stack pointer argument.
        //
        curArg = curArg->GetNext();
    }
#endif // defined(TARGET_WASMARCH)

    if (nArgs == 0)
    {
        if (generateUniqueVN)
        {
            call->gtVNPair = vnStore->VNPairForFunc(call->TypeGet(), vnf, vnpUniq);
        }
        else
        {
            call->gtVNPair.SetBoth(vnStore->VNForFunc(call->TypeGet(), vnf));
        }
    }
    else
    {
        // Has at least one argument.
        ValueNumPair vnp0;
        ValueNumPair vnp0x = ValueNumStore::VNPForEmptyExcSet();
#ifdef FEATURE_READYTORUN
        if (useEntryPointAddrAsArg0)
        {
            ssize_t  addrValue  = (ssize_t)call->gtEntryPoint.addr;
            ValueNum callAddrVN = vnStore->VNForHandle(addrValue, GTF_ICON_FTN_ADDR);
            vnp0                = ValueNumPair(callAddrVN, callAddrVN);
        }
        else
#endif // FEATURE_READYTORUN
        {
            assert(!useEntryPointAddrAsArg0);
            ValueNumPair vnp0wx = curArg->GetNode()->gtVNPair;
            vnStore->VNPUnpackExc(vnp0wx, &vnp0, &vnp0x);

            // Also include in the argument exception sets
            vnpExc = vnStore->VNPExcSetUnion(vnpExc, vnp0x);

            curArg = curArg->GetNext();
        }
        if (nArgs == 1)
        {
            if (generateUniqueVN)
            {
                call->gtVNPair = vnStore->VNPairForFunc(call->TypeGet(), vnf, vnp0, vnpUniq);
            }
            else
            {
                call->gtVNPair = vnStore->VNPairForFunc(call->TypeGet(), vnf, vnp0);
            }
        }
        else
        {
            // Has at least two arguments.
            ValueNumPair vnp1wx = curArg->GetNode()->gtVNPair;
            ValueNumPair vnp1;
            ValueNumPair vnp1x;
            vnStore->VNPUnpackExc(vnp1wx, &vnp1, &vnp1x);
            vnpExc = vnStore->VNPExcSetUnion(vnpExc, vnp1x);

            curArg = curArg->GetNext();
            if (nArgs == 2)
            {
                if (generateUniqueVN)
                {
                    call->gtVNPair = vnStore->VNPairForFunc(call->TypeGet(), vnf, vnp0, vnp1, vnpUniq);
                }
                else
                {
                    call->gtVNPair = vnStore->VNPairForFunc(call->TypeGet(), vnf, vnp0, vnp1);
                }
            }
            else
            {
                ValueNumPair vnp2wx = curArg->GetNode()->gtVNPair;
                ValueNumPair vnp2;
                ValueNumPair vnp2x;
                vnStore->VNPUnpackExc(vnp2wx, &vnp2, &vnp2x);
                vnpExc = vnStore->VNPExcSetUnion(vnpExc, vnp2x);

                curArg = curArg->GetNext();
                assert(nArgs == 3); // Our current maximum.
                assert((curArg == nullptr) || (curArg->GetWellKnownArg() == WellKnownArg::WasmPortableEntryPoint));
                if (generateUniqueVN)
                {
                    call->gtVNPair = vnStore->VNPairForFunc(call->TypeGet(), vnf, vnp0, vnp1, vnp2, vnpUniq);
                }
                else
                {
                    call->gtVNPair = vnStore->VNPairForFunc(call->TypeGet(), vnf, vnp0, vnp1, vnp2);
                }
            }
        }
        // Add the accumulated exceptions.
        call->gtVNPair = vnStore->VNPWithExc(call->gtVNPair, vnpExc);
    }

#if defined(TARGET_WASMARCH)
    if (!generateUniqueVN && (curArg != nullptr))
    {
        // We should have processed all arguments except for the PE arg, which we can ignore
        assert(curArg->GetWellKnownArg() == WellKnownArg::WasmPortableEntryPoint);
    }
#else
    // All arguments should be processed or we generate unique VN and do not care.
    assert(curArg == nullptr || generateUniqueVN);
#endif
}

//--------------------------------------------------------------------------------
// fgValueNumberSpecialIntrinsic: Value number a special intrinsic
//
// Arguments:
//    call - The call node with the special intrinsic flag set
//
// Return Value:
//    true if the intrinsic was handled, false otherwise (needs to be handled just like a regular call)
//
bool Compiler::fgValueNumberSpecialIntrinsic(GenTreeCall* call)
{
    assert(call->IsSpecialIntrinsic());

    switch (lookupNamedIntrinsic(call->gtCallMethHnd))
    {
        case NI_System_String_FastAllocateString:
        {
            assert(call->gtArgs.CountUserArgs() == 2);

            GenTree* methodTableArg = call->gtArgs.GetUserArgByIndex(0)->GetNode();
            GenTree* lengthArg      = call->gtArgs.GetUserArgByIndex(1)->GetNode();

            // Unpack the exception sets of the arguments, as we will need to include them in the result.
            ValueNumPair methodTableVNP;
            ValueNumPair methodTableExc;
            ValueNumPair lengthVNP;
            ValueNumPair lengthExc;
            vnStore->VNPUnpackExc(methodTableArg->gtVNPair, &methodTableVNP, &methodTableExc);
            vnStore->VNPUnpackExc(lengthArg->gtVNPair, &lengthVNP, &lengthExc);

            // Union the exception sets of the arguments with the potential exceptions of the intrinsic itself.
            // NOTE: if the length is known to be within [0..CORINFO_String_MaxLength] we can skip it.
            ValueNumPair overflowVnp =
                vnStore->VNPExcSetSingleton(vnStore->VNPairForFunc(TYP_REF, VNF_NewStringOverflowExc, lengthVNP));
            ValueNumPair vnpExc =
                vnStore->VNPExcSetUnion(vnStore->VNPExcSetUnion(methodTableExc, lengthExc), overflowVnp);

            // Lastly, we need to generate a unique VN for this intrinsic, as it always returns a new string instance.
            ValueNumPair uniqueVNP;
            uniqueVNP.SetBoth(vnStore->VNForExpr(compCurBB, call->TypeGet()));

            // Now we can compute the VN for the call itself.
            ValueNumPair vnp =
                vnStore->VNPairForFunc(call->TypeGet(), VNF_StrFastAllocate, methodTableVNP, lengthVNP, uniqueVNP);
            call->gtVNPair = vnStore->VNPWithExc(vnp, vnpExc);

            fgMutateGcHeap(call DEBUGARG("NI_System_String_FastAllocateString"));
            return true;
        }

        case NI_System_Type_GetTypeFromHandle:
        {
            // Optimize Type.GetTypeFromHandle(TypeHandleToRuntimeTypeHandle(clsHandle)) to a frozen handle.
            // This, technically, works regardless of whether RuntimeTypeHandle is RuntimeType-based wrapper
            // or not, but we expect this to be hit only for the TYP_I_IMPL case (NativeAOT).
            assert(GetRuntimeHandleUnderlyingType() == TYP_I_IMPL);

            VNFuncApp bitcastFuncApp;
            ValueNum  argVN = call->gtArgs.GetUserArgByIndex(0)->GetNode()->gtVNPair.GetConservative();
            if (!vnStore->GetVNFunc(argVN, &bitcastFuncApp) || (!bitcastFuncApp.FuncIs(VNF_BitCast)))
            {
                break;
            }

            VNFuncApp typeHandleFuncApp;
            if (!vnStore->GetVNFunc(bitcastFuncApp.GetArg(0), &typeHandleFuncApp) ||
                (!typeHandleFuncApp.FuncIs(VNF_TypeHandleToRuntimeTypeHandle)) ||
                !vnStore->IsVNTypeHandle(typeHandleFuncApp.GetArg(0)))
            {
                break;
            }

            ValueNum clsVN     = typeHandleFuncApp.GetArg(0);
            ssize_t  clsHandle = 0;

            // EmbeddedHandleMapLookup may return false (no entry) or true with a 0 handle when the
            // backing iconNode was produced by BashToConst (i.e., it has no compile-time handle).
            // Either way, we cannot resolve the runtime type, so bail.
            if (!vnStore->EmbeddedHandleMapLookup(vnStore->ConstantValue<ssize_t>(clsVN), &clsHandle) ||
                (clsHandle == 0))
            {
                break;
            }

            CORINFO_OBJECT_HANDLE obj = info.compCompHnd->getRuntimeTypePointer((CORINFO_CLASS_HANDLE)clsHandle);
            if (obj != nullptr)
            {
                call->gtVNPair.SetBoth(vnStore->VNForHandle((ssize_t)obj, GTF_ICON_OBJ_HDL));
                return true;
            }
        }
        break;

        default:
            break;
    }
    return false;
}

void Compiler::fgValueNumberCall(GenTreeCall* call)
{
    if (call->IsHelperCall())
    {
        bool modHeap = fgValueNumberHelperCall(call);

        if (modHeap)
        {
            // For now, arbitrary side effect on GcHeap/ByrefExposed.
            fgMutateGcHeap(call DEBUGARG("HELPER - modifies heap"));
        }
    }
    else
    {
        if (call->TypeIs(TYP_VOID))
        {
            call->gtVNPair.SetBoth(ValueNumStore::VNForVoid());

            // For now, arbitrary side effect on GcHeap/ByrefExposed.
            fgMutateGcHeap(call DEBUGARG("CALL"));
        }
        else if (!call->IsSpecialIntrinsic() || !fgValueNumberSpecialIntrinsic(call))
        {
            call->gtVNPair.SetBoth(vnStore->VNForExpr(compCurBB, call->TypeGet()));

            // For now, arbitrary side effect on GcHeap/ByrefExposed.
            fgMutateGcHeap(call DEBUGARG("CALL"));
        }
    }

    // Async calls define the "resumed" indicator: it is set to 1 when the call
    // suspends and we are later resumed in this frame, and is left alone
    // otherwise. Thus we know the value after the call is 1 if the call always
    // suspends, or if the indicator was already known to be 1 before it.
    GenTreeLclVarCommon* asyncResumedLclAddr = gtCallGetDefinedAsyncResumedLclAddr(call);
    ValueNumPair         asyncResumedVNP;
    if (asyncResumedLclAddr != nullptr)
    {
        if (call->GetAsyncInfo().AlwaysSuspends)
        {
            JITDUMP("Call [%06u] always suspends; establishing always resumed state for V%02u\n", dspTreeID(call),
                    asyncResumedLclAddr->GetLclNum());
            asyncResumedVNP.SetBoth(vnStore->VNOneForType(TYP_I_IMPL));
        }
        else
        {
            CallArg* resumedUseArg = call->gtArgs.FindWellKnownArg(WellKnownArg::AsyncResumedUse);
            if (resumedUseArg != nullptr)
            {
                // The arg is usually a TYP_INT use of the TYP_I_IMPL indicator var.
                assert(genActualTypeIsInt(resumedUseArg->GetNode()));

                // The indicator is monotonic, so it stays 1 for whichever kinds
                // it was already known to be 1 for.
                ValueNumKind vnKinds[2] = {VNK_Liberal, VNK_Conservative};
                for (ValueNumKind vnKind : vnKinds)
                {
                    ValueNum resumedUseVN = vnStore->VNNormalValue(resumedUseArg->GetNode()->GetVN(vnKind));
                    if (vnStore->IsVNConstant(resumedUseVN) && (vnStore->CoercedConstantValue<int>(resumedUseVN) == 1))
                    {
                        JITDUMP("Call [%06u] propagates always resumed state for V%02u (%s VN)\n", dspTreeID(call),
                                asyncResumedLclAddr->GetLclNum(), vnKind == VNK_Liberal ? "liberal" : "conservative");
                        asyncResumedVNP.Set(vnKind, vnStore->VNOneForType(TYP_I_IMPL));
                    }
                }
            }
        }
    }

    // If the call generates any definitions, for example because it uses "return buffer", then VN the local
    // as well.
    auto visitDef = [=](const auto& def) {
        ValueNumPair storeValue;
        if (def.GetDefNode() == asyncResumedLclAddr)
        {
            storeValue = asyncResumedVNP;
        }

        if (!storeValue.BothDefined())
        {
            // Use the same new unique VN for any kind we do not know the value of.
            ValueNum newVN = vnStore->VNForExpr(compCurBB, lvaGetDesc(def.GetLclNum())->TypeGet());
            if (storeValue.GetLiberal() == ValueNumStore::NoVN)
            {
                storeValue.SetLiberal(newVN);
            }
            if (storeValue.GetConservative() == ValueNumStore::NoVN)
            {
                storeValue.SetConservative(newVN);
            }
        }

        fgValueNumberLocalStore(call, def, storeValue);
        return GenTree::VisitResult::Continue;
    };

    call->VisitLogicalLocalDefs(this, visitDef);
}

void Compiler::fgValueNumberCastHelper(GenTreeCall* call)
{
    CorInfoHelpFunc helpFunc         = call->GetHelperNum();
    var_types       castToType       = TYP_UNDEF;
    var_types       castFromType     = TYP_UNDEF;
    bool            srcIsUnsigned    = false;
    bool            hasOverflowCheck = false;

    switch (helpFunc)
    {
        case CORINFO_HELP_LNG2FLT:
            castToType   = TYP_FLOAT;
            castFromType = TYP_LONG;
            break;

        case CORINFO_HELP_LNG2DBL:
            castToType   = TYP_DOUBLE;
            castFromType = TYP_LONG;
            break;

        case CORINFO_HELP_ULNG2FLT:
            castToType    = TYP_FLOAT;
            castFromType  = TYP_LONG;
            srcIsUnsigned = true;
            break;

        case CORINFO_HELP_ULNG2DBL:
            castToType    = TYP_DOUBLE;
            castFromType  = TYP_LONG;
            srcIsUnsigned = true;
            break;

        case CORINFO_HELP_DBL2INT_OVF:
            castToType       = TYP_INT;
            castFromType     = TYP_DOUBLE;
            hasOverflowCheck = true;
            break;

        case CORINFO_HELP_DBL2LNG:
            castToType   = TYP_LONG;
            castFromType = TYP_DOUBLE;
            break;

        case CORINFO_HELP_DBL2LNG_OVF:
            castToType       = TYP_LONG;
            castFromType     = TYP_DOUBLE;
            hasOverflowCheck = true;
            break;

        case CORINFO_HELP_DBL2UINT_OVF:
            castToType       = TYP_UINT;
            castFromType     = TYP_DOUBLE;
            hasOverflowCheck = true;
            break;

        case CORINFO_HELP_DBL2ULNG:
            castToType   = TYP_ULONG;
            castFromType = TYP_DOUBLE;
            break;

        case CORINFO_HELP_DBL2ULNG_OVF:
            castToType       = TYP_ULONG;
            castFromType     = TYP_DOUBLE;
            hasOverflowCheck = true;
            break;

        default:
            unreached();
    }

    ValueNumPair argVNP  = call->gtArgs.GetUserArgByIndex(0)->GetNode()->gtVNPair;
    ValueNumPair castVNP = vnStore->VNPairForCast(argVNP, castToType, castFromType, srcIsUnsigned, hasOverflowCheck);

    call->SetVNs(castVNP);
}

VNFunc Compiler::fgValueNumberJitHelperMethodVNFunc(CorInfoHelpFunc helpFunc)
{
    assert(s_helperCallProperties.IsPure(helpFunc) || s_helperCallProperties.IsAllocator(helpFunc));

    VNFunc vnf = VNF_Boundary; // An illegal value...
    switch (helpFunc)
    {
        // These translate to other function symbols:
        case CORINFO_HELP_DIV:
            vnf = VNF_DIV;
            break;
        case CORINFO_HELP_MOD:
            vnf = VNF_MOD;
            break;
        case CORINFO_HELP_UDIV:
            vnf = VNF_UDIV;
            break;
        case CORINFO_HELP_UMOD:
            vnf = VNF_UMOD;
            break;
        case CORINFO_HELP_LLSH:
            vnf = VNF_LSH;
            break;
        case CORINFO_HELP_LRSH:
            vnf = VNF_RSH;
            break;
        case CORINFO_HELP_LRSZ:
            vnf = VNF_RSZ;
            break;
        case CORINFO_HELP_LMUL:
            vnf = VNF_MUL;
            break;
        case CORINFO_HELP_LMUL_OVF:
            vnf = VNF_MUL_OVF;
            break;
        case CORINFO_HELP_ULMUL_OVF:
            vnf = VNF_MUL_UN_OVF;
            break;
        case CORINFO_HELP_LDIV:
            vnf = VNF_DIV;
            break;
        case CORINFO_HELP_LMOD:
            vnf = VNF_MOD;
            break;
        case CORINFO_HELP_ULDIV:
            vnf = VNF_UDIV;
            break;
        case CORINFO_HELP_ULMOD:
            vnf = VNF_UMOD;
            break;
        case CORINFO_HELP_FLTREM:
            vnf = VNF_MOD;
            break;
        case CORINFO_HELP_DBLREM:
            vnf = VNF_MOD;
            break;

        // These allocation operations probably require some augmentation -- perhaps allocSiteId,
        // something about array length...
        case CORINFO_HELP_NEWFAST:
        case CORINFO_HELP_NEWSFAST:
        case CORINFO_HELP_NEWSFAST_FINALIZE:
        case CORINFO_HELP_NEWSFAST_ALIGN8:
        case CORINFO_HELP_NEWSFAST_ALIGN8_VC:
        case CORINFO_HELP_NEWSFAST_ALIGN8_FINALIZE:
            vnf = VNF_JitNew;
            break;

        case CORINFO_HELP_READYTORUN_NEW:
            vnf = VNF_JitReadyToRunNew;
            break;

        case CORINFO_HELP_NEWARR_1_DIRECT:
        case CORINFO_HELP_NEWARR_1_PTR:
        case CORINFO_HELP_NEWARR_1_VC:
        case CORINFO_HELP_NEWARR_1_ALIGN8:
            vnf = VNF_JitNewArr;
            break;

        case CORINFO_HELP_NEW_MDARR:
        case CORINFO_HELP_NEW_MDARR_RARE:
            vnf = VNF_JitNewMdArr;
            break;

        case CORINFO_HELP_READYTORUN_NEWARR_1:
            vnf = VNF_JitReadyToRunNewArr;
            break;

        case CORINFO_HELP_NEWFAST_MAYBEFROZEN:
            vnf = IsAot() ? VNF_JitReadyToRunNew : VNF_JitNew;
            break;

        case CORINFO_HELP_NEWARR_1_MAYBEFROZEN:
            vnf = IsAot() ? VNF_JitReadyToRunNewArr : VNF_JitNewArr;
            break;

        case CORINFO_HELP_GET_GCSTATIC_BASE:
            vnf = VNF_GetGcstaticBase;
            break;
        case CORINFO_HELP_GET_NONGCSTATIC_BASE:
            vnf = VNF_GetNongcstaticBase;
            break;
        case CORINFO_HELP_GETDYNAMIC_GCSTATIC_BASE:
            vnf = VNF_GetdynamicGcstaticBase;
            break;
        case CORINFO_HELP_GETDYNAMIC_NONGCSTATIC_BASE:
            vnf = VNF_GetdynamicNongcstaticBase;
            break;
        case CORINFO_HELP_GETDYNAMIC_GCSTATIC_BASE_NOCTOR:
            vnf = VNF_GetdynamicGcstaticBaseNoctor;
            break;
        case CORINFO_HELP_GETDYNAMIC_NONGCSTATIC_BASE_NOCTOR:
            vnf = VNF_GetdynamicNongcstaticBaseNoctor;
            break;
        case CORINFO_HELP_GETPINNED_GCSTATIC_BASE:
            vnf = VNF_GetpinnedGcstaticBase;
            break;
        case CORINFO_HELP_GETPINNED_NONGCSTATIC_BASE:
            vnf = VNF_GetpinnedNongcstaticBase;
            break;
        case CORINFO_HELP_GETPINNED_GCSTATIC_BASE_NOCTOR:
            vnf = VNF_GetpinnedGcstaticBaseNoctor;
            break;
        case CORINFO_HELP_GETPINNED_NONGCSTATIC_BASE_NOCTOR:
            vnf = VNF_GetpinnedNongcstaticBaseNoctor;
            break;
        case CORINFO_HELP_READYTORUN_GCSTATIC_BASE:
            vnf = VNF_ReadyToRunStaticBaseGC;
            break;
        case CORINFO_HELP_READYTORUN_NONGCSTATIC_BASE:
            vnf = VNF_ReadyToRunStaticBaseNonGC;
            break;
        case CORINFO_HELP_READYTORUN_THREADSTATIC_BASE:
            vnf = VNF_ReadyToRunStaticBaseThread;
            break;
        case CORINFO_HELP_READYTORUN_THREADSTATIC_BASE_NOCTOR:
            vnf = VNF_ReadyToRunStaticBaseThreadNoctor;
            break;
        case CORINFO_HELP_READYTORUN_NONGCTHREADSTATIC_BASE:
            vnf = VNF_ReadyToRunStaticBaseThreadNonGC;
            break;
        case CORINFO_HELP_READYTORUN_GENERIC_STATIC_BASE:
            vnf = VNF_ReadyToRunGenericStaticBase;
            break;
        case CORINFO_HELP_GET_GCTHREADSTATIC_BASE:
            vnf = VNF_GetGcthreadstaticBase;
            break;
        case CORINFO_HELP_GET_NONGCTHREADSTATIC_BASE:
            vnf = VNF_GetNongcthreadstaticBase;
            break;
        case CORINFO_HELP_GET_GCTHREADSTATIC_BASE_NOCTOR:
            vnf = VNF_GetGcthreadstaticBaseNoctor;
            break;
        case CORINFO_HELP_GET_NONGCTHREADSTATIC_BASE_NOCTOR:
            vnf = VNF_GetNongcthreadstaticBaseNoctor;
            break;
        case CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE:
            vnf = VNF_GetdynamicGcthreadstaticBase;
            break;
        case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE:
            vnf = VNF_GetdynamicNongcthreadstaticBase;
            break;
        case CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_OPTIMIZED:
            vnf = VNF_GetdynamicGcthreadstaticBaseOptimized;
            break;
        case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_OPTIMIZED:
            vnf = VNF_GetdynamicNongcthreadstaticBaseOptimized;
            break;
        case CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_NOCTOR:
            vnf = VNF_GetdynamicGcthreadstaticBaseNoctor;
            break;
        case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR:
            vnf = VNF_GetdynamicNongcthreadstaticBaseNoctor;
            break;
        case CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED:
            vnf = VNF_GetdynamicGcthreadstaticBaseNoctorOptimized;
            break;
        case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED:
            vnf = VNF_GetdynamicNongcthreadstaticBaseNoctorOptimized;
            break;
        case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED2:
            vnf = VNF_GetdynamicNongcthreadstaticBaseNoctorOptimized2;
            break;
        case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED2_NOJITOPT:
            vnf = VNF_GetdynamicNongcthreadstaticBaseNoctorOptimized2NoJitOpt;
            break;
        case CORINFO_HELP_GETSTATICFIELDADDR_TLS:
            vnf = VNF_GetStaticAddrTLS;
            break;

        case CORINFO_HELP_RUNTIMEHANDLE_METHOD:
            vnf = VNF_RuntimeHandleMethod;
            break;

        case CORINFO_HELP_READYTORUN_GENERIC_HANDLE:
            vnf = VNF_ReadyToRunGenericHandle;
            break;

        case CORINFO_HELP_RUNTIMEHANDLE_CLASS:
            vnf = VNF_RuntimeHandleClass;
            break;

        case CORINFO_HELP_CHKCASTCLASS:
        case CORINFO_HELP_CHKCASTCLASS_SPECIAL:
        case CORINFO_HELP_CHKCASTARRAY:
        case CORINFO_HELP_CHKCASTINTERFACE:
        case CORINFO_HELP_CHKCASTANY:
            vnf = VNF_CastClass;
            break;

        case CORINFO_HELP_READYTORUN_CHKCAST:
            vnf = VNF_ReadyToRunCastClass;
            break;

        case CORINFO_HELP_ISINSTANCEOFCLASS:
        case CORINFO_HELP_ISINSTANCEOFINTERFACE:
        case CORINFO_HELP_ISINSTANCEOFARRAY:
        case CORINFO_HELP_ISINSTANCEOFANY:
            vnf = VNF_IsInstanceOf;
            break;

        case CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPE:
            vnf = VNF_TypeHandleToRuntimeType;
            break;

        case CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPEHANDLE:
            vnf = VNF_TypeHandleToRuntimeTypeHandle;
            break;

        case CORINFO_HELP_READYTORUN_ISINSTANCEOF:
            vnf = VNF_ReadyToRunIsInstanceOf;
            break;

        case CORINFO_HELP_LDELEMA_REF:
            vnf = VNF_LdElemA;
            break;

        case CORINFO_HELP_UNBOX:
            vnf = VNF_Unbox;
            break;

        case CORINFO_HELP_UNBOX_TYPETEST:
            vnf = VNF_Unbox_TypeTest;
            break;

        case CORINFO_HELP_GETREFANY:
            // TODO-CQ: This should really be interpreted as just a struct field reference, in terms of values.
            vnf = VNF_GetRefanyVal;
            break;

        case CORINFO_HELP_GETCLASSFROMMETHODPARAM:
            vnf = VNF_GetClassFromMethodParam;
            break;

        case CORINFO_HELP_GETSYNCFROMCLASSHANDLE:
            vnf = VNF_GetSyncFromClassHandle;
            break;

        case CORINFO_HELP_LOOP_CLONE_CHOICE_ADDR:
            vnf = VNF_LoopCloneChoiceAddr;
            break;

        case CORINFO_HELP_BOX:
            vnf = VNF_Box;
            break;

        case CORINFO_HELP_BOX_NULLABLE:
            vnf = VNF_BoxNullable;
            break;

        case CORINFO_HELP_VIRTUAL_FUNC_PTR:
            vnf = VNF_VirtualFuncPtr;
            break;

        case CORINFO_HELP_GVMLOOKUP_FOR_SLOT:
            vnf = VNF_GVMLookupForSlot;
            break;

        case CORINFO_HELP_INTERFACELOOKUP_FOR_SLOT:
            vnf = VNF_InterfaceLookupForSlot;
            break;

        case CORINFO_HELP_READYTORUN_VIRTUAL_FUNC_PTR:
            vnf = VNF_ReadyToRunVirtualFuncPtr;
            break;

        default:
            unreached();
    }

    assert(vnf != VNF_Boundary);
    return vnf;
}

bool Compiler::fgValueNumberHelperCall(GenTreeCall* call)
{
    CorInfoHelpFunc helpFunc = call->GetHelperNum();

    switch (helpFunc)
    {
        case CORINFO_HELP_LNG2FLT:
        case CORINFO_HELP_LNG2DBL:
        case CORINFO_HELP_ULNG2FLT:
        case CORINFO_HELP_ULNG2DBL:
        case CORINFO_HELP_DBL2INT_OVF:
        case CORINFO_HELP_DBL2LNG:
        case CORINFO_HELP_DBL2LNG_OVF:
        case CORINFO_HELP_DBL2UINT_OVF:
        case CORINFO_HELP_DBL2ULNG:
        case CORINFO_HELP_DBL2ULNG_OVF:
            fgValueNumberCastHelper(call);
            return false;

        case CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPEHANDLE:
        {
            // If RuntimeTypeHandle is just a wrapper around RuntimeType object, we can
            // just number it as BitCast<TYP_STRUCT>(nonGcRuntimeTypeObj);
            const ValueNum argVN = call->gtArgs.GetUserArgByIndex(0)->GetNode()->gtVNPair.GetConservative();
            if ((GetRuntimeHandleUnderlyingType() == TYP_REF) && vnStore->IsVNTypeHandle(argVN))
            {
                CORINFO_CLASS_HANDLE  cls     = (CORINFO_CLASS_HANDLE)vnStore->ConstantValue<ssize_t>(argVN);
                CORINFO_OBJECT_HANDLE typeObj = info.compCompHnd->getRuntimeTypePointer(cls);
                if (typeObj != nullptr)
                {
                    ValueNum typeObjVN = vnStore->VNForHandle((ssize_t)typeObj, GTF_ICON_OBJ_HDL);
                    call->gtVNPair.SetBoth(
                        vnStore->VNForBitCast(typeObjVN, TYP_STRUCT, ValueSize::FromJitType(TYP_REF)));
                    return false;
                }
            }
        }
        break;

        default:
            break;
    }

    bool pure        = s_helperCallProperties.IsPure(helpFunc);
    bool isAlloc     = s_helperCallProperties.IsAllocator(helpFunc);
    bool mayRunCctor = s_helperCallProperties.MayRunCctor(helpFunc);
    bool modHeap     = s_helperCallProperties.MutatesHeap(helpFunc) || mayRunCctor; // a cctor may modify the heap
    bool noThrow     = s_helperCallProperties.NoThrow(helpFunc);

    ValueNumPair vnpExc = ValueNumStore::VNPForEmptyExcSet();

    // If the JIT helper can throw an exception make sure that we fill in
    // vnpExc with a Value Number that represents the exception(s) that can be thrown.
    if (!noThrow)
    {
        // If the helper is known to only throw only one particular exception
        // we can set vnpExc to that exception, otherwise we conservatively
        // model the JIT helper as possibly throwing multiple different exceptions
        //
        switch (helpFunc)
        {
            // This helper always throws the VNF_OverflowExc exception.
            case CORINFO_HELP_OVERFLOW:
                vnpExc = vnStore->VNPExcSetSingleton(
                    vnStore->VNPairForFunc(TYP_REF, VNF_OverflowExc, vnStore->VNPForVoid()));
                break;

            case CORINFO_HELP_CHKCASTINTERFACE:
            case CORINFO_HELP_CHKCASTARRAY:
            case CORINFO_HELP_CHKCASTCLASS:
            case CORINFO_HELP_CHKCASTANY:
                // InvalidCastExc for these is set in VNForCast
                break;

            case CORINFO_HELP_READYTORUN_CHKCAST:
            {
                // This helper casts to a class determined by the entry point.
                ssize_t  addrValue  = (ssize_t)call->gtEntryPoint.addr;
                ValueNum callAddrVN = vnStore->VNForHandle(addrValue, GTF_ICON_FTN_ADDR);
                vnpExc              = vnStore->VNPExcSetSingleton(
                    vnStore->VNPairForFunc(TYP_REF, VNF_R2RInvalidCastExc,
                                                        vnStore->VNPNormalPair(
                                               call->gtArgs.GetUserArgByIndex(0)->GetNode()->gtVNPair),
                                                        ValueNumPair(callAddrVN, callAddrVN)));
                break;
            }

#ifdef FEATURE_READYTORUN
            case CORINFO_HELP_READYTORUN_GCSTATIC_BASE:
            case CORINFO_HELP_READYTORUN_NONGCSTATIC_BASE:
            case CORINFO_HELP_READYTORUN_THREADSTATIC_BASE:
            case CORINFO_HELP_READYTORUN_NONGCTHREADSTATIC_BASE:
            case CORINFO_HELP_READYTORUN_GENERIC_STATIC_BASE:
            {
                // These are uniquely determined by the entry point.
                ssize_t  addrValue  = (ssize_t)call->gtEntryPoint.addr;
                ValueNum callAddrVN = vnStore->VNForHandle(addrValue, GTF_ICON_FTN_ADDR);
                vnpExc              = vnStore->VNPExcSetSingleton(
                    vnStore->VNPairForFunc(TYP_REF, VNF_R2RClassInitExc, ValueNumPair(callAddrVN, callAddrVN)));
                break;
            }
#endif

            case CORINFO_HELP_GET_GCSTATIC_BASE:
            case CORINFO_HELP_GET_NONGCSTATIC_BASE:
            case CORINFO_HELP_GET_GCSTATIC_BASE_NOCTOR:
            case CORINFO_HELP_GET_NONGCSTATIC_BASE_NOCTOR:
            case CORINFO_HELP_GET_GCTHREADSTATIC_BASE:
            case CORINFO_HELP_GET_NONGCTHREADSTATIC_BASE:
            case CORINFO_HELP_GET_GCTHREADSTATIC_BASE_NOCTOR:
            case CORINFO_HELP_GET_NONGCTHREADSTATIC_BASE_NOCTOR:
                // These take class handles as parameters.
                vnpExc = vnStore->VNPExcSetSingleton(
                    vnStore->VNPairForFunc(TYP_REF, VNF_ClassInitGenericExc,
                                           vnStore->VNPNormalPair(
                                               call->gtArgs.GetUserArgByIndex(0)->GetNode()->gtVNPair)));
                break;

            case CORINFO_HELP_GETDYNAMIC_GCSTATIC_BASE:
            case CORINFO_HELP_GETDYNAMIC_NONGCSTATIC_BASE:
            case CORINFO_HELP_GETPINNED_GCSTATIC_BASE:
            case CORINFO_HELP_GETPINNED_NONGCSTATIC_BASE:
            case CORINFO_HELP_GETDYNAMIC_GCSTATIC_BASE_NOCTOR:
            case CORINFO_HELP_GETDYNAMIC_NONGCSTATIC_BASE_NOCTOR:
            case CORINFO_HELP_GETPINNED_GCSTATIC_BASE_NOCTOR:
            case CORINFO_HELP_GETPINNED_NONGCSTATIC_BASE_NOCTOR:
                // These take DynamicClassInfo handles as parameters.
                vnpExc = vnStore->VNPExcSetSingleton(
                    vnStore->VNPairForFunc(TYP_REF, VNF_DynamicClassInitExc,
                                           vnStore->VNPNormalPair(
                                               call->gtArgs.GetUserArgByIndex(0)->GetNode()->gtVNPair)));
                break;

            case CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE:
            case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE:
            case CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_OPTIMIZED:
            case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_OPTIMIZED:
            case CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_NOCTOR:
            case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR:
                // These take ThreadStaticInfo or a thread static block index as parameters.
                vnpExc = vnStore->VNPExcSetSingleton(
                    vnStore->VNPairForFunc(TYP_REF, VNF_ThreadClassInitExc,
                                           vnStore->VNPNormalPair(
                                               call->gtArgs.GetUserArgByIndex(0)->GetNode()->gtVNPair)));
                break;

            case CORINFO_HELP_DIV:
            case CORINFO_HELP_LDIV:
                vnpExc = fgValueNumberDivisionExceptions(GT_DIV, call->gtArgs.GetUserArgByIndex(0)->GetNode(),
                                                         call->gtArgs.GetUserArgByIndex(1)->GetNode());
                break;
            case CORINFO_HELP_MOD:
            case CORINFO_HELP_LMOD:
                vnpExc = fgValueNumberDivisionExceptions(GT_MOD, call->gtArgs.GetUserArgByIndex(0)->GetNode(),
                                                         call->gtArgs.GetUserArgByIndex(1)->GetNode());
                break;
            case CORINFO_HELP_UDIV:
            case CORINFO_HELP_ULDIV:
                vnpExc = fgValueNumberDivisionExceptions(GT_UDIV, call->gtArgs.GetUserArgByIndex(0)->GetNode(),
                                                         call->gtArgs.GetUserArgByIndex(1)->GetNode());
                break;
            case CORINFO_HELP_UMOD:
            case CORINFO_HELP_ULMOD:
                vnpExc = fgValueNumberDivisionExceptions(GT_UMOD, call->gtArgs.GetUserArgByIndex(0)->GetNode(),
                                                         call->gtArgs.GetUserArgByIndex(1)->GetNode());
                break;

            case CORINFO_HELP_VIRTUAL_FUNC_PTR:
            case CORINFO_HELP_GVMLOOKUP_FOR_SLOT:
            case CORINFO_HELP_INTERFACELOOKUP_FOR_SLOT:
                vnpExc = fgValueNumberIndirNullCheckExceptions(call->gtArgs.GetThisArg()->GetNode());
                break;

            case CORINFO_HELP_READYTORUN_VIRTUAL_FUNC_PTR:
                vnpExc = fgValueNumberIndirNullCheckExceptions(call->gtArgs.GetUserArgByIndex(0)->GetNode());
                break;

            default:
                // Setup vnpExc with the information that multiple different exceptions
                // could be generated by this helper, in an opaque way
                vnpExc =
                    vnStore->VNPExcSetSingleton(vnStore->VNPairForFunc(TYP_REF, VNF_HelperOpaqueExc,
                                                                       vnStore->VNPairForExpr(compCurBB, TYP_I_IMPL)));
                break;
        }
    }

    ValueNumPair vnpNorm;

    if (call->TypeIs(TYP_VOID))
    {
        vnpNorm = ValueNumStore::VNPForVoid();
    }
    else
    {
        if (pure || isAlloc)
        {
            VNFunc vnf = fgValueNumberJitHelperMethodVNFunc(helpFunc);

            if (isAlloc && (call->gtArgs.FindWellKnownArg(WellKnownArg::StackArrayLocal) != nullptr))
            {
                if (vnf == VNF_JitNewArr)
                {
                    vnf = VNF_JitNewLclArr;
                    // modHeap = false;
                }
                else if (vnf == VNF_JitReadyToRunNewArr)
                {
                    vnf = VNF_JitReadyToRunNewLclArr;
                    // modHeap = false;
                }
            }

            fgValueNumberHelperCallFunc(call, vnf, vnpExc);

            return modHeap;
        }
        else
        {
            vnpNorm.SetBoth(vnStore->VNForExpr(compCurBB, call->TypeGet()));
        }
    }

    call->gtVNPair = vnStore->VNPWithExc(vnpNorm, vnpExc);
    return modHeap;
}

//--------------------------------------------------------------------------------
// fgValueNumberAddExceptionSetForIndirection
//         - Adds the exception sets for the current tree node
//           which is performing a memory indirection operation
//
// Arguments:
//    tree       - The current GenTree node,
//                 It must be some kind of an indirection node
//                 or have an implicit indirection
//    baseAddr   - The address that we are indirecting
//
// Return Value:
//               - The tree's gtVNPair is updated to include the VNF_nullPtrExc
//                 exception set.  We calculate a base address to use as the
//                 argument to the VNF_nullPtrExc function.
//
void Compiler::fgValueNumberAddExceptionSetForIndirection(GenTree* tree, GenTree* baseAddr)
{
    // We should have tree that a unary indirection or a tree node with an implicit indirection
    assert(tree->OperIsIndir() || tree->OperIsImplicitIndir());

    // if this indirection can be folded into a constant it means it can't trigger NullRef
    if (tree->gtVNPair.BothEqual() && vnStore->IsVNConstant(tree->gtVNPair.GetLiberal()))
    {
        return;
    }

    // Add the NullPtrExc to "tree"'s value numbers.
    tree->gtVNPair = vnStore->VNPWithExc(tree->gtVNPair, fgValueNumberIndirNullCheckExceptions(baseAddr));
}

//--------------------------------------------------------------------------------
// fgValueNumberIndirNullCheckExceptions:
//   Create VNP for an indirection's implicit null check.
//
// Arguments:
//    baseAddr - The address that we are indirecting
//
// Return Value:
//   VNP representing exception set.
//
//
// Notes:
//   The calculation of the base address removes any constant offsets, so that
//   obj.x and obj.y will both have obj as their base address. For arrays the
//   base address currently includes the index calculations.
//
ValueNumPair Compiler::fgValueNumberIndirNullCheckExceptions(GenTree* baseAddr)
{
    // We evaluate the baseAddr ValueNumber further in order
    // to obtain a better value to use for the null check exception.
    //
    ValueNumPair baseVNP = vnStore->VNPNormalPair(baseAddr->gtVNPair);
    ValueNum     baseLVN = baseVNP.GetLiberal();
    ValueNum     baseCVN = baseVNP.GetConservative();

    assert(baseVNP.BothDefined());

    target_ssize_t offsetL = 0;
    target_ssize_t offsetC = 0;

    // baseAddr could be a SIMD for certain implicit indirs, e.g. GatherVector API.
    if (!varTypeIsSIMD(baseAddr))
    {
        vnStore->PeelOffsets(&baseLVN, &offsetL);
        if (fgIsBigOffset(offsetL))
        {
            // Reset baseLVN back to the full address expression
            baseLVN = baseVNP.GetLiberal();
        }

        vnStore->PeelOffsets(&baseCVN, &offsetC);
        if (fgIsBigOffset(offsetC))
        {
            // Reset baseCVN back to the full address expression
            baseCVN = baseVNP.GetConservative();
        }
    }

    // The normal VNs for base address are used to create the NullPtrExcs
    ValueNumPair excChkSet = vnStore->VNPForEmptyExcSet();

    if (!vnStore->IsKnownNonNull(baseLVN))
    {
        excChkSet.SetLiberal(vnStore->VNExcSetSingleton(vnStore->VNForFunc(TYP_REF, VNF_NullPtrExc, baseLVN)));
    }

    if (!vnStore->IsKnownNonNull(baseCVN))
    {
        excChkSet.SetConservative(vnStore->VNExcSetSingleton(vnStore->VNForFunc(TYP_REF, VNF_NullPtrExc, baseCVN)));
    }

    return excChkSet;
}

//--------------------------------------------------------------------------------
// fgValueNumberAddExceptionSetForDivision
//         - Adds the exception sets for the current tree node
//           which is performing an integer division operation
//
// Arguments:
//    tree       - The current GenTree node,
//                 It must be a node that performs an integer division
//
// Return Value:
//               - The tree's gtVNPair is updated to include
//                 VNF_DivideByZeroExc and VNF_ArithmeticExc,
//                 We will omit one or both of them when the operation
//                 has constants arguments that preclude the exception.
//
void Compiler::fgValueNumberAddExceptionSetForDivision(GenTree* tree)
{
    ValueNumPair exceptions = fgValueNumberDivisionExceptions(tree->OperGet(), tree->gtGetOp1(), tree->gtGetOp2());
    // Unpack, Norm,Exc for the tree's VN
    ValueNumPair vnpTreeNorm;
    ValueNumPair vnpTreeExc;
    vnStore->VNPUnpackExc(tree->gtVNPair, &vnpTreeNorm, &vnpTreeExc);

    ValueNumPair newExcSet = vnStore->VNPExcSetUnion(vnpTreeExc, exceptions);
    tree->gtVNPair         = vnStore->VNPWithExc(vnpTreeNorm, newExcSet);
}

//--------------------------------------------------------------------------------
// fgValueNumberDivisionExceptions
//   Compute exception set for a division operation
//
// Arguments:
//    oper         - Division operation (signed/unsigned division/modulo)
//    dividend     - Tree representing dividend
//    divisor      - Tree representing divisor
//    simdBaseType - SIMD base type, or TYP_UNDEF for scalar division
//
// Return Value:
//    VNP representing exception set
//
ValueNumPair Compiler::fgValueNumberDivisionExceptions(genTreeOps oper,
                                                       GenTree*   dividend,
                                                       GenTree*   divisor,
                                                       var_types  simdBaseType)
{
    // A Divide By Zero exception may be possible.
    //
    bool isUnsignedOper         = (oper == GT_UDIV) || (oper == GT_UMOD);
    bool needDivideByZeroExcLib = true;
    bool needDivideByZeroExcCon = true;
    bool needArithmeticExcLib   = !isUnsignedOper; // Overflow isn't possible for unsigned divide
    bool needArithmeticExcCon   = !isUnsignedOper;

    bool isSimdOper = simdBaseType != TYP_UNDEF;
    assert(isSimdOper == varTypeIsSIMD(dividend));

    // Determine if we have a 32-bit or 64-bit divide operation
    var_types typ = isSimdOper ? genActualType(simdBaseType) : genActualType(dividend);
    assert((typ == TYP_INT) || (typ == TYP_LONG));

    // Retrieve the Norm VN for divisor to use it for the DivideByZeroExc
    ValueNumPair vnpDisivorNorm   = vnStore->VNPNormalPair(divisor->gtVNPair);
    ValueNum     vnDivisorNormLib = vnpDisivorNorm.GetLiberal();
    ValueNum     vnDivisorNormCon = vnpDisivorNorm.GetConservative();

#if defined(FEATURE_SIMD)
    if (isSimdOper && !varTypeHasUnknownSize(dividend))
    {
        unsigned simdSize = genTypeSize(dividend);

        // DivideByZero exception unneeded for simd if constant divisor has all nonzero lanes
        // Arithmetic exception unneeded if constant divisor has all lanes not equal to -1
        if (vnStore->IsVNConstant(vnDivisorNormLib))
        {
            simd_t simdValue       = vnStore->GetConstantSimd(vnDivisorNormLib);
            needDivideByZeroExcLib = SimdConstantContains(simdBaseType, simdValue, simdSize, 0);
            needArithmeticExcLib = needArithmeticExcLib && SimdConstantContains(simdBaseType, simdValue, simdSize, -1);
        }
        if (vnStore->IsVNConstant(vnDivisorNormCon))
        {
            simd_t simdValue       = vnStore->GetConstantSimd(vnDivisorNormCon);
            needDivideByZeroExcCon = SimdConstantContains(simdBaseType, simdValue, simdSize, 0);
            needArithmeticExcCon = needArithmeticExcCon && SimdConstantContains(simdBaseType, simdValue, simdSize, -1);
        }
    }
#endif // FEATURE_SIMD

    if (!isSimdOper && (typ == TYP_INT))
    {
        if (vnStore->IsVNConstant(vnDivisorNormLib))
        {
            INT32 kVal = vnStore->ConstantValue<INT32>(vnDivisorNormLib);
            if (kVal != 0)
            {
                needDivideByZeroExcLib = false;
            }
            if (!isUnsignedOper && (kVal != -1))
            {
                needArithmeticExcLib = false;
            }
        }
        if (vnStore->IsVNConstant(vnDivisorNormCon))
        {
            INT32 kVal = vnStore->ConstantValue<INT32>(vnDivisorNormCon);
            if (kVal != 0)
            {
                needDivideByZeroExcCon = false;
            }
            if (!isUnsignedOper && (kVal != -1))
            {
                needArithmeticExcCon = false;
            }
        }
    }
    else if (!isSimdOper) // (typ == TYP_LONG)
    {
        if (vnStore->IsVNConstant(vnDivisorNormLib))
        {
            INT64 kVal = vnStore->ConstantValue<INT64>(vnDivisorNormLib);
            if (kVal != 0)
            {
                needDivideByZeroExcLib = false;
            }
            if (!isUnsignedOper && (kVal != -1))
            {
                needArithmeticExcLib = false;
            }
        }
        if (vnStore->IsVNConstant(vnDivisorNormCon))
        {
            INT64 kVal = vnStore->ConstantValue<INT64>(vnDivisorNormCon);
            if (kVal != 0)
            {
                needDivideByZeroExcCon = false;
            }
            if (!isUnsignedOper && (kVal != -1))
            {
                needArithmeticExcCon = false;
            }
        }
    }

    // Retrieve the Norm VN for op1 to use it for the ArithmeticExc
    ValueNumPair vnpDividendNorm   = vnStore->VNPNormalPair(dividend->gtVNPair);
    ValueNum     vnDividendNormLib = vnpDividendNorm.GetLiberal();
    ValueNum     vnDividendNormCon = vnpDividendNorm.GetConservative();

#if defined(FEATURE_SIMD)
    if (isSimdOper && !varTypeHasUnknownSize(dividend))
    {
        unsigned simdSize = genTypeSize(dividend);
        INT64    minValue = (typ == TYP_INT) ? INT32_MIN : INT64_MIN;

        if (needArithmeticExcLib && vnStore->IsVNConstant(vnDividendNormLib))
        {
            simd_t simdValue     = vnStore->GetConstantSimd(vnDividendNormLib);
            needArithmeticExcLib = SimdConstantContains(simdBaseType, simdValue, simdSize, minValue);
        }
        if (needArithmeticExcCon && vnStore->IsVNConstant(vnDividendNormCon))
        {
            simd_t simdValue     = vnStore->GetConstantSimd(vnDividendNormCon);
            needArithmeticExcCon = SimdConstantContains(simdBaseType, simdValue, simdSize, minValue);
        }
    }
#endif // FEATURE_SIMD

    if (!isSimdOper && (needArithmeticExcLib || needArithmeticExcCon))
    {
        if (typ == TYP_INT)
        {
            if (vnStore->IsVNConstant(vnDividendNormLib))
            {
                INT32 kVal = vnStore->ConstantValue<INT32>(vnDividendNormLib);

                if (!isUnsignedOper && (kVal != INT32_MIN))
                {
                    needArithmeticExcLib = false;
                }
            }
            if (vnStore->IsVNConstant(vnDividendNormCon))
            {
                INT32 kVal = vnStore->ConstantValue<INT32>(vnDividendNormCon);

                if (!isUnsignedOper && (kVal != INT32_MIN))
                {
                    needArithmeticExcCon = false;
                }
            }
        }
        else // (typ == TYP_LONG)
        {
            if (vnStore->IsVNConstant(vnDividendNormLib))
            {
                INT64 kVal = vnStore->ConstantValue<INT64>(vnDividendNormLib);

                if (!isUnsignedOper && (kVal != INT64_MIN))
                {
                    needArithmeticExcLib = false;
                }
            }
            if (vnStore->IsVNConstant(vnDividendNormCon))
            {
                INT64 kVal = vnStore->ConstantValue<INT64>(vnDividendNormCon);

                if (!isUnsignedOper && (kVal != INT64_MIN))
                {
                    needArithmeticExcCon = false;
                }
            }
        }
    }

    // Unpack, Norm,Exc for the tree's VN
    ValueNumPair vnpDivZeroExc = ValueNumStore::VNPForEmptyExcSet();
    ValueNumPair vnpArithmExc  = ValueNumStore::VNPForEmptyExcSet();

    if (needDivideByZeroExcLib)
    {
        vnpDivZeroExc.SetLiberal(
            vnStore->VNExcSetSingleton(vnStore->VNForFunc(TYP_REF, VNF_DivideByZeroExc, vnDivisorNormLib)));
    }
    if (needDivideByZeroExcCon)
    {
        vnpDivZeroExc.SetConservative(
            vnStore->VNExcSetSingleton(vnStore->VNForFunc(TYP_REF, VNF_DivideByZeroExc, vnDivisorNormCon)));
    }
    if (needArithmeticExcLib)
    {
        vnpArithmExc.SetLiberal(vnStore->VNExcSetSingleton(
            vnStore->VNForFuncNoFolding(TYP_REF, VNF_ArithmeticExc, vnDividendNormLib, vnDivisorNormLib)));
    }
    if (needArithmeticExcCon)
    {
        vnpArithmExc.SetConservative(vnStore->VNExcSetSingleton(
            vnStore->VNForFuncNoFolding(TYP_REF, VNF_ArithmeticExc, vnDividendNormLib, vnDivisorNormCon)));
    }

    return vnStore->VNPExcSetUnion(vnpDivZeroExc, vnpArithmExc);
}

//--------------------------------------------------------------------------------
// fgValueNumberAddExceptionSetForOverflow
//         - Adds the exception set for the current tree node
//           which is performing an overflow checking math operation
//
// Arguments:
//    tree       - The current GenTree node,
//                 It must be a node that performs an overflow
//                 checking math operation
//
// Return Value:
//               - The tree's gtVNPair is updated to include the VNF_OverflowExc
//                 exception set, except for constant VNs and those produced from identities.
//
void Compiler::fgValueNumberAddExceptionSetForOverflow(GenTree* tree)
{
    assert(tree->gtOverflowEx());

    // We should only be dealing with an Overflow checking ALU operation.
    VNFunc vnf = GetVNFuncForNode(tree);
    assert(ValueNumStore::VNFuncIsOverflowArithmetic(vnf));

    ValueNumKind vnKinds[2] = {VNK_Liberal, VNK_Conservative};
    for (ValueNumKind vnKind : vnKinds)
    {
        ValueNum vn = tree->GetVN(vnKind);

        // Unpack Norm, Exc for the current VN.
        ValueNum vnNorm;
        ValueNum vnExcSet;
        vnStore->VNUnpackExc(vn, &vnNorm, &vnExcSet);

        // Don't add exceptions if the normal VN represents a constant.
        // We only fold to constant VNs for operations that provably cannot overflow.
        if (vnStore->IsVNConstant(vnNorm))
        {
            continue;
        }

        // Don't add exceptions if the tree's normal VN has been derived from an identity.
        // This takes care of x + 0 == x, 0 + x == x, x - 0 == x, x * 1 == x, 1 * x == x.
        // The x - x == 0 and x * 0 == 0, 0 * x == 0 cases are handled by the "IsVNConstant" check above.
        if ((vnNorm == vnStore->VNNormalValue(tree->gtGetOp1()->GetVN(vnKind))) ||
            (vnNorm == vnStore->VNNormalValue(tree->gtGetOp2()->GetVN(vnKind))))
        {
            // TODO-Review: would it be acceptable to make ValueNumStore::EvalUsingMathIdentity
            // public just to assert here?
            continue;
        }

#ifdef DEBUG
        // The normal value number function should now be the same overflow checking ALU operation as 'vnf'.
        VNFuncApp normFuncApp;
        assert(vnStore->GetVNFunc(vnNorm, &normFuncApp) && (normFuncApp.FuncIs(vnf)));
#endif // DEBUG

        // Overflow-checking operations add an overflow exception.
        // The normal result is used as the input argument for the OverflowExc.
        ValueNum vnOverflowExc = vnStore->VNExcSetSingleton(vnStore->VNForFunc(TYP_REF, VNF_OverflowExc, vnNorm));

        // Combine the new Overflow exception with the original exception set.
        vnExcSet = vnStore->VNExcSetUnion(vnExcSet, vnOverflowExc);

        // Update the VN to include the Overflow exception.
        ValueNum newVN = vnStore->VNWithExc(vnNorm, vnExcSet);
        tree->SetVN(vnKind, newVN);
    }
}

//--------------------------------------------------------------------------------
// fgValueNumberAddExceptionSetForBoundsCheck
//          - Adds the exception set for the current tree node
//            which is performing an bounds check operation
//
// Arguments:
//    tree  - The current GenTree node,
//            It must be a node that performs a bounds check operation
//
// Return Value:
//          - The tree's gtVNPair is updated to include the
//            VNF_IndexOutOfRangeExc exception set.
//
void Compiler::fgValueNumberAddExceptionSetForBoundsCheck(GenTree* tree)
{
    GenTreeBoundsChk* node = tree->AsBoundsChk();
    assert(node != nullptr);

    ValueNumPair vnpIndex  = node->GetIndex()->gtVNPair;
    ValueNumPair vnpArrLen = node->GetArrayLength()->gtVNPair;

    // Unpack, Norm,Exc for the tree's VN
    //
    ValueNumPair vnpTreeNorm;
    ValueNumPair vnpTreeExc;

    vnStore->VNPUnpackExc(tree->gtVNPair, &vnpTreeNorm, &vnpTreeExc);

    // Construct the exception set for bounds check
    ValueNumPair boundsChkExcSet = vnStore->VNPExcSetSingleton(
        vnStore->VNPairForFuncNoFolding(TYP_REF, VNF_IndexOutOfRangeExc, vnStore->VNPNormalPair(vnpIndex),
                                        vnStore->VNPNormalPair(vnpArrLen)));

    // Combine the new Overflow exception with the original exception set of tree
    ValueNumPair newExcSet = vnStore->VNPExcSetUnion(vnpTreeExc, boundsChkExcSet);

    // Update the VN for the tree it, the updated VN for tree
    // now includes the IndexOutOfRange exception.
    tree->gtVNPair = vnStore->VNPWithExc(vnpTreeNorm, newExcSet);
}

//--------------------------------------------------------------------------------
// fgValueNumberAddExceptionSetForCkFinite
//         - Adds the exception set for the current tree node
//           which is a CkFinite operation
//
// Arguments:
//    tree       - The current GenTree node,
//                 It must be a CkFinite node
//
// Return Value:
//               - The tree's gtVNPair is updated to include the VNF_ArithmeticExc
//                 exception set.
//
void Compiler::fgValueNumberAddExceptionSetForCkFinite(GenTree* tree)
{
    // We should only be dealing with an check finite operation.
    assert(tree->OperIs(GT_CKFINITE));

    // Unpack, Norm,Exc for the tree's VN
    //
    ValueNumPair vnpTreeNorm;
    ValueNumPair vnpTreeExc;
    ValueNumPair newExcSet;

    vnStore->VNPUnpackExc(tree->gtVNPair, &vnpTreeNorm, &vnpTreeExc);

    // ckfinite adds an Arithmetic exception
    // The normal result is used as the input argument for the ArithmeticExc
    ValueNumPair arithmeticExcSet =
        vnStore->VNPExcSetSingleton(vnStore->VNPairForFunc(TYP_REF, VNF_ArithmeticExc, vnpTreeNorm));

    // Combine the new Arithmetic exception with the original exception set of tree
    newExcSet = vnStore->VNPExcSetUnion(vnpTreeExc, arithmeticExcSet);

    // Updated VN for tree, it now includes Arithmetic exception
    tree->gtVNPair = vnStore->VNPWithExc(vnpTreeNorm, newExcSet);
}

//--------------------------------------------------------------------------------
// fgValueNumberAddExceptionSet
//         - Adds any exception sets needed for the current tree node
//
// Arguments:
//    tree       - The current GenTree node,
//
// Return Value:
//               - The tree's gtVNPair is updated to include the exception sets.
//
// Notes:        - This method relies upon OperMayTHrow to determine if we need
//                 to add an exception set.  If OPerMayThrow returns false no
//                 exception set will be added.
//
void Compiler::fgValueNumberAddExceptionSet(GenTree* tree)
{
    if (tree->OperMayThrow(this))
    {
        switch (tree->OperGet())
        {
            case GT_CAST: // A cast with an overflow check
                break;    // Already handled by VNPairForCast()

            case GT_ADD: // An Overflow checking ALU operation
            case GT_SUB:
            case GT_MUL:
                assert(tree->gtOverflowEx());
                fgValueNumberAddExceptionSetForOverflow(tree);
                break;

            case GT_DIV:
            case GT_UDIV:
            case GT_MOD:
            case GT_UMOD:
                fgValueNumberAddExceptionSetForDivision(tree);
                break;

            case GT_BOUNDS_CHECK:
                fgValueNumberAddExceptionSetForBoundsCheck(tree);
                break;

            case GT_LCLHEAP:
                // It is not necessary to model the StackOverflow exception for GT_LCLHEAP
                break;

            case GT_INTRINSIC:
                if (tree->AsIntrinsic()->gtIntrinsicName == NI_PRIMITIVE_Log2)
                {
                    // The signed Log2 fallback throws ArgumentOutOfRangeException for negative inputs.
                    ValueNumPair excSet = vnStore->VNPExcSetSingleton(
                        vnStore->VNPairForFunc(TYP_REF, VNF_HelperOpaqueExc,
                                               vnStore->VNPairForExpr(compCurBB, TYP_I_IMPL)));
                    tree->gtVNPair = vnStore->VNPWithExc(tree->gtVNPair, excSet);
                    break;
                }

                assert(tree->AsIntrinsic()->gtIntrinsicName == NI_System_Object_GetType);
                fgValueNumberAddExceptionSetForIndirection(tree, tree->AsIntrinsic()->gtGetOp1());
                break;

            case GT_XAND:
            case GT_XORR:
            case GT_XADD:
            case GT_XCHG:
            case GT_CMPXCHG:
            case GT_IND:
            case GT_BLK:
            case GT_STOREIND:
            case GT_STORE_BLK:
            case GT_NULLCHECK:
                fgValueNumberAddExceptionSetForIndirection(tree, tree->AsIndir()->Addr());
                break;

            case GT_ARR_LENGTH:
            case GT_MDARR_LENGTH:
            case GT_MDARR_LOWER_BOUND:
                fgValueNumberAddExceptionSetForIndirection(tree, tree->AsArrCommon()->ArrRef());
                break;

            case GT_CKFINITE:
                fgValueNumberAddExceptionSetForCkFinite(tree);
                break;

#ifdef FEATURE_HW_INTRINSICS
            case GT_HWINTRINSIC:
                // ToDo: model the exceptions for Intrinsics
                break;
#endif // FEATURE_HW_INTRINSICS

            default:
                assert(!"Handle this oper in fgValueNumberAddExceptionSet");
                break;
        }
    }
}

#ifdef DEBUG
//------------------------------------------------------------------------
// fgDebugCheckExceptionSets: Verify the exception sets on trees.
//
// This function checks that the node's exception set is a superset of
// the exception sets of its operands.
//
void Compiler::fgDebugCheckExceptionSets()
{
    struct ExceptionSetsChecker
    {
        static void CheckTree(GenTree* tree, ValueNumStore* vnStore)
        {
            // We will fail to VN some PHI_ARGs - their values may not
            // be known at the point we number them because of loops.
            assert(tree->gtVNPair.BothDefined() || tree->OperIs(GT_PHI_ARG));

            ValueNumPair operandsExcSet = vnStore->VNPForEmptyExcSet();
            tree->VisitOperands([&](GenTree* operand) -> GenTree::VisitResult {
                CheckTree(operand, vnStore);

                ValueNumPair operandVNP = operand->gtVNPair.BothDefined() ? operand->gtVNPair : vnStore->VNPForVoid();
                operandsExcSet          = vnStore->VNPUnionExcSet(operandVNP, operandsExcSet);

                return GenTree::VisitResult::Continue;
            });

            // Currently, we fail to properly maintain the exception sets for trees with user calls.
            if ((tree->gtFlags & GTF_CALL) != 0)
            {
                return;
            }

            ValueNumPair nodeExcSet = vnStore->VNPExceptionSet(tree->gtVNPair);
            assert(vnStore->VNExcIsSubset(nodeExcSet.GetLiberal(), operandsExcSet.GetLiberal()));
            assert(vnStore->VNExcIsSubset(nodeExcSet.GetConservative(), operandsExcSet.GetConservative()));
        }
    };

    for (BasicBlock* const block : Blocks())
    {
        for (Statement* const stmt : block->Statements())
        {
            // Exclude statements VN hasn't visited for whichever reason...
            if (stmt->GetRootNode()->GetVN(VNK_Liberal) == ValueNumStore::NoVN)
            {
                continue;
            }

            ExceptionSetsChecker::CheckTree(stmt->GetRootNode(), vnStore);
        }
    }
}

// This method asserts that SSA name constraints specified are satisfied.
// Until we figure out otherwise, all VN's are assumed to be liberal.
// TODO-Cleanup: new JitTestLabels for lib vs cons vs both VN classes?
void Compiler::JitTestCheckVN()
{
    typedef JitHashTable<ssize_t, JitSmallPrimitiveKeyFuncs<ssize_t>, ValueNum>  LabelToVNMap;
    typedef JitHashTable<ValueNum, JitSmallPrimitiveKeyFuncs<ValueNum>, ssize_t> VNToLabelMap;

    // If we have no test data, early out.
    if (m_nodeTestData == nullptr)
    {
        return;
    }

    NodeToTestDataMap* testData = GetNodeTestData();

    // First we have to know which nodes in the tree are reachable.
    typedef JitHashTable<GenTree*, JitPtrKeyFuncs<GenTree>, int> NodeToIntMap;
    NodeToIntMap*                                                reachable = FindReachableNodesInNodeTestData();

    LabelToVNMap* labelToVN = new (getAllocatorDebugOnly()) LabelToVNMap(getAllocatorDebugOnly());
    VNToLabelMap* vnToLabel = new (getAllocatorDebugOnly()) VNToLabelMap(getAllocatorDebugOnly());

    if (verbose)
    {
        printf("\nJit Testing: Value numbering.\n");
    }
    for (GenTree* const node : NodeToTestDataMap::KeyIteration(testData))
    {
        TestLabelAndNum tlAndN;
        ValueNum        nodeVN = node->GetVN(VNK_Liberal);

        bool b = testData->Lookup(node, &tlAndN);
        assert(b);
        if (tlAndN.m_tl == TL_VN || tlAndN.m_tl == TL_VNNorm)
        {
            int dummy;
            if (!reachable->Lookup(node, &dummy))
            {
                printf("Node ");
                Compiler::printTreeID(node);
                printf(" had a test constraint declared, but has become unreachable at the time the constraint is "
                       "tested.\n"
                       "(This is probably as a result of some optimization -- \n"
                       "you may need to modify the test case to defeat this opt.)\n");
                assert(false);
            }

            if (verbose)
            {
                printf("  Node ");
                Compiler::printTreeID(node);
                printf(" -- VN class %d.\n", (int)tlAndN.m_num);
            }

            if (tlAndN.m_tl == TL_VNNorm)
            {
                nodeVN = vnStore->VNNormalValue(nodeVN);
            }

            ValueNum vn;
            if (labelToVN->Lookup(tlAndN.m_num, &vn))
            {
                if (verbose)
                {
                    printf("      Already in hash tables.\n");
                }
                // The mapping(s) must be one-to-one: if the label has a mapping, then the ssaNm must, as well.
                ssize_t num2;
                bool    found = vnToLabel->Lookup(vn, &num2);
                assert(found);
                // And the mappings must be the same.
                if (tlAndN.m_num != num2)
                {
                    printf("Node: ");
                    Compiler::printTreeID(node);
                    printf(", with value number " FMT_VN ", was declared in VN class %d,\n", nodeVN, (int)tlAndN.m_num);
                    printf("but this value number " FMT_VN
                           " has already been associated with a different SSA name class: %d.\n",
                           vn, (int)num2);
                    assert(false);
                }
                // And the current node must be of the specified SSA family.
                if (nodeVN != vn)
                {
                    printf("Node: ");
                    Compiler::printTreeID(node);
                    printf(", " FMT_VN " was declared in SSA name class %d,\n", nodeVN, (int)tlAndN.m_num);
                    printf("but that name class was previously bound to a different value number: " FMT_VN ".\n", vn);
                    assert(false);
                }
            }
            else
            {
                ssize_t num;
                // The mapping(s) must be one-to-one: if the label has no mapping, then the ssaNm may not, either.
                if (vnToLabel->Lookup(nodeVN, &num))
                {
                    printf("Node: ");
                    Compiler::printTreeID(node);
                    printf(", " FMT_VN " was declared in value number class %d,\n", nodeVN, (int)tlAndN.m_num);
                    printf(
                        "but this value number has already been associated with a different value number class: %d.\n",
                        (int)num);
                    assert(false);
                }
                // Add to both mappings.
                labelToVN->Set(tlAndN.m_num, nodeVN);
                vnToLabel->Set(nodeVN, tlAndN.m_num);
                if (verbose)
                {
                    printf("      added to hash tables.\n");
                }
            }
        }
    }
}

void Compiler::vnpPrint(ValueNumPair vnp, unsigned level)
{
    if (vnp.BothEqual())
    {
        vnPrint(vnp.GetLiberal(), level);
    }
    else
    {
        printf("<l:");
        vnPrint(vnp.GetLiberal(), level);
        printf(", c:");
        vnPrint(vnp.GetConservative(), level);
        printf(">");
    }
}

void Compiler::vnPrint(ValueNum vn, unsigned level)
{
    if (ValueNumStore::isReservedVN(vn))
    {
        printf("%s", ValueNumStore::reservedName(vn));
    }
    else
    {
        printf(FMT_VN, vn);
        if (level > 0)
        {
            vnStore->vnDump(this, vn);
        }
    }
}

#endif // DEBUG

// Methods of ValueNumPair.
ValueNumPair::ValueNumPair()
    : m_conservative(ValueNumStore::NoVN)
    , m_liberal(ValueNumStore::NoVN)
{
}

bool ValueNumPair::BothDefined() const
{
    return (m_liberal != ValueNumStore::NoVN) && (m_conservative != ValueNumStore::NoVN);
}

//--------------------------------------------------------------------------------
// GetObjectType: Try to get a class handle (hopefully, exact) for given object via VN
//
// Arguments:
//    vn         - Value number of the object
//    pIsExact   - [out] set to true if the class handle is exact
//    pIsNonNull - [out] set to true if the object is known to be non-null
//
// Return Value:
//    Class handle for the object, or NO_CLASS_HANDLE if not available
//
CORINFO_CLASS_HANDLE ValueNumStore::GetObjectType(ValueNum vn, bool* pIsExact, bool* pIsNonNull)
{
    *pIsNonNull = false;
    *pIsExact   = false;

    if (TypeOfVN(vn) != TYP_REF)
    {
        // Not an object
        return NO_CLASS_HANDLE;
    }

    if (IsVNObjHandle(vn))
    {
        // We know exact type for nongc objects, and they can never be null
        *pIsNonNull   = true;
        *pIsExact     = true;
        size_t handle = CoercedConstantValue<size_t>(vn);
        return m_compiler->info.compCompHnd->getObjectType((CORINFO_OBJECT_HANDLE)handle);
    }

    VNFuncApp funcApp;
    if (!GetVNFunc(vn, &funcApp))
    {
        // We can't make any assumptions about the object
        return NO_CLASS_HANDLE;
    }

    // CastClass/IsInstanceOf/JitNew all have the class handle as the first argument
    const VNFunc func = funcApp.GetFunc();
    if ((func == VNF_CastClass) || (func == VNF_IsInstanceOf) || (func == VNF_JitNew))
    {
        ValueNum clsVN = funcApp.GetArg(0);

        CORINFO_CLASS_HANDLE clsHandle;
        if (IsVNTypeHandle(clsVN, &clsHandle))
        {
            // JitNew returns an exact and non-null obj, castclass and isinst do not have this guarantee.
            *pIsNonNull = func == VNF_JitNew;
            *pIsExact   = func == VNF_JitNew;
            return clsHandle;
        }
    }

    // obj.GetType() is guaranteed to return a non-null RuntimeType object
    if (func == VNF_ObjGetType)
    {
        *pIsNonNull = true;
        // Let's not assume whether RuntimeType is exact or not here (it was not in the past for NAOT)
        // Callers usually call isExact anyway.
        return m_compiler->info.compCompHnd->getBuiltinClass(CLASSID_RUNTIME_TYPE);
    }

    return NO_CLASS_HANDLE;
}

//--------------------------------------------------------------------------------
// PeelOffsets: Peel all additions with a constant offset away from the
// specified VN.
//
// Arguments:
//    vn     - [in, out] The VN. Will be modified to the base VN that the offsets are added to.
//    offset - [out] The offsets peeled out of the VNF_ADD funcs.
//
void ValueNumStore::PeelOffsets(ValueNum* vn, target_ssize_t* offset)
{
#ifdef DEBUG
    var_types vnType = TypeOfVN(*vn);
    assert((vnType == TYP_I_IMPL) || (vnType == TYP_REF) || (vnType == TYP_BYREF));
#endif

    *offset = 0;
    VNFuncApp app;
    while (GetVNFunc(*vn, &app) && (app.FuncIs(VNF_ADD, VNF_Cast)))
    {
        if (app.FuncIs(VNF_Cast))
        {
            // Ignore GC -> I_IMPL casts during peeling
            if (TypeOfVN(*vn) == TYP_I_IMPL)
            {
                var_types castToType;
                bool      srcIsUnsigned;
                GetCastOperFromVN(app.GetArg(1), &castToType, &srcIsUnsigned);
                if (varTypeIsI(castToType) && varTypeIsI(TypeOfVN(app.GetArg(0))))
                {
                    *vn = app.GetArg(0);
                    continue;
                }
            }
            break;
        }

        // We don't treat handles and null as constant offset.

        if (IsVNConstantNonHandle(app.GetArg(0)) && (app.GetArg(0) != VNForNull()))
        {
            // Ref/byref constants are stored as host size_t; GetConstantInt64 reads them as such.
            //
            *offset += (target_ssize_t)GetConstantInt64(app.GetArg(0));
            *vn = app.GetArg(1);
        }
        else if (IsVNConstantNonHandle(app.GetArg(1)) && (app.GetArg(1) != VNForNull()))
        {
            *offset += (target_ssize_t)GetConstantInt64(app.GetArg(1));
            *vn = app.GetArg(0);
        }
        else
        {
            break;
        }
    }
}

//--------------------------------------------------------------------------------
// PeelOffsetsI32: Peel all additions with a TYP_INT constant offset away from the
// specified VN.
//
// Arguments:
//    vn     - [in, out] The VN. Will be modified to the base VN that the offsets are added to.
//    offset - [out] The offsets peeled out of the VNF_ADD funcs.
//
void ValueNumStore::PeelOffsetsI32(ValueNum* vn, int* offset)
{
    *offset = 0;
    ValueNum op1, op2;
    while (IsVNBinFunc(*vn, VNF_ADD, &op1, &op2))
    {
        if ((TypeOfVN(op1) != TYP_INT) || (TypeOfVN(op2) != TYP_INT))
        {
            break;
        }

        if (IsVNInt32Constant(op1) && !IsVNHandle(op1))
        {
            *offset += ConstantValue<int>(op1);
            *vn = op2;
        }
        else if (IsVNInt32Constant(op2) && !IsVNHandle(op2))
        {
            *offset += ConstantValue<int>(op2);
            *vn = op1;
        }
        else
        {
            break;
        }
    }
}
