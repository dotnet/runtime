// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef HAVE_MINIPAL_INTRINSICS_H
#define HAVE_MINIPAL_INTRINSICS_H

#include <stdint.h>

#ifdef _MSC_VER
#include <intrin.h>
#endif

#ifdef __cplusplus
extern "C" {
#endif

/**
 * Search a 32-bit mask from the least significant bit to the most significant bit for a set bit.
 *
 * @param index Receives the zero-based position of the lowest set bit. Undefined when mask is zero.
 * @param mask Value to search.
 * @return 1 if a set bit was found, 0 if mask is zero.
 */
inline uint8_t minipal_bit_scan_forward(uint32_t* index, uint32_t mask)
{
#ifdef _MSC_VER
    return _BitScanForward((unsigned long*)index, mask);
#else
    // Both GCC and Clang generate better code when the result is based on the mask
    // rather than on the __builtin_ffs result.
    *index = (uint32_t)(__builtin_ffs((int)mask) - 1);
    return mask != 0;
#endif
}

/**
 * Search a 64-bit mask from the least significant bit to the most significant bit for a set bit.
 *
 * @param index Receives the zero-based position of the lowest set bit. Undefined when mask is zero.
 * @param mask Value to search.
 * @return 1 if a set bit was found, 0 if mask is zero.
 */
inline uint8_t minipal_bit_scan_forward64(uint32_t* index, uint64_t mask)
{
#ifdef _MSC_VER
#ifdef HOST_64BIT
    return _BitScanForward64((unsigned long*)index, mask);
#else
    // 32-bit MSVC targets don't have _BitScanForward64.
    if (_BitScanForward((unsigned long*)index, (uint32_t)mask))
    {
        return 1;
    }

    if (_BitScanForward((unsigned long*)index, (uint32_t)(mask >> 32)))
    {
        *index += 32;
        return 1;
    }

    return 0;
#endif
#else
    *index = (uint32_t)(__builtin_ffsll((long long)mask) - 1);
    return mask != 0;
#endif
}

/**
 * Search a 32-bit mask from the most significant bit to the least significant bit for a set bit.
 *
 * @param index Receives the zero-based position of the highest set bit. Undefined when mask is zero.
 * @param mask Value to search.
 * @return 1 if a set bit was found, 0 if mask is zero.
 */
inline uint8_t minipal_bit_scan_reverse(uint32_t* index, uint32_t mask)
{
#ifdef _MSC_VER
    return _BitScanReverse((unsigned long*)index, mask);
#else
    // __builtin_clz is undefined for zero, but calling it unconditionally lets the compiler
    // emit branchless code. The stored index is unspecified in that case.
    *index = (uint32_t)(31 - __builtin_clz(mask));
    return mask != 0;
#endif
}

/**
 * Search a 64-bit mask from the most significant bit to the least significant bit for a set bit.
 *
 * @param index Receives the zero-based position of the highest set bit. Undefined when mask is zero.
 * @param mask Value to search.
 * @return 1 if a set bit was found, 0 if mask is zero.
 */
inline uint8_t minipal_bit_scan_reverse64(uint32_t* index, uint64_t mask)
{
#ifdef _MSC_VER
#ifdef HOST_64BIT
    return _BitScanReverse64((unsigned long*)index, mask);
#else
    // 32-bit MSVC targets don't have _BitScanReverse64.
    if (_BitScanReverse((unsigned long*)index, (uint32_t)(mask >> 32)))
    {
        *index += 32;
        return 1;
    }

    return _BitScanReverse((unsigned long*)index, (uint32_t)mask);
#endif
#else
    *index = (uint32_t)(63 - __builtin_clzll(mask));
    return mask != 0;
#endif
}

/**
 * Rotate a 32-bit value left.
 *
 * @param value Value to rotate.
 * @param shift Number of bits to rotate by. Only the low 5 bits are used.
 * @return The rotated value.
 */
inline uint32_t minipal_rotate_left32(uint32_t value, int shift)
{
#ifdef _MSC_VER
    return _rotl(value, shift);
#else
    shift &= 31;
    return (value << shift) | (value >> ((32 - shift) & 31));
#endif
}

/**
 * Rotate a 32-bit value right.
 *
 * @param value Value to rotate.
 * @param shift Number of bits to rotate by. Only the low 5 bits are used.
 * @return The rotated value.
 */
inline uint32_t minipal_rotate_right32(uint32_t value, int shift)
{
#ifdef _MSC_VER
    return _rotr(value, shift);
#else
    shift &= 31;
    return (value >> shift) | (value << ((32 - shift) & 31));
#endif
}

/**
 * Issue a full memory barrier. Memory accesses before the barrier can't be reordered with accesses after it.
 */
inline void minipal_memory_barrier(void)
{
#ifdef _MSC_VER
#if defined(HOST_AMD64)
    __faststorefence();
#elif defined(HOST_X86)
    long barrier = 0;
    _InterlockedOr(&barrier, 0);
#elif defined(HOST_ARM64)
    __dmb(_ARM64_BARRIER_ISH);
#else
#error Unsupported architecture
#endif
#else
    __sync_synchronize();
#endif
}

/**
 * Hint to the processor that the caller is in a spin-wait loop.
 */
inline void minipal_yield_processor(void)
{
#ifdef _MSC_VER
#if defined(HOST_AMD64) || defined(HOST_X86)
    _mm_pause();
#elif defined(HOST_ARM64)
    // This is intentionally different from winnt.h's YieldProcessor, which issues `dmb ishst` before `yield`.
    // That barrier appears to be a workaround for bugs in old 32-bit Arm chips (erratum 754327), which
    // Arm64 inherited.
    __yield();
#else
#error Unsupported architecture
#endif
#else
#if defined(HOST_AMD64) || defined(HOST_X86)
    __asm__ __volatile__("rep\n"
                         "nop");
#elif defined(HOST_ARM64) || defined(HOST_ARM)
    __asm__ __volatile__("yield");
#elif defined(HOST_LOONGARCH64)
    __asm__ __volatile__("dbar 0");
#elif defined(HOST_RISCV64)
    // Encoding of `pause` (Zihintpause). It is a FENCE hint, so it executes as a no-op on cores without the extension.
    __asm__ __volatile__(".word 0x0100000f");
#elif defined(HOST_S390X) || defined(HOST_POWERPC64) || defined(HOST_MIPS64) || defined(HOST_WASMARCH)
    // No spin-wait hint is used on these architectures.
#else
#error Unsupported architecture
#endif
#endif
}

#ifdef __cplusplus
}
#endif

#endif // HAVE_MINIPAL_INTRINSICS_H
