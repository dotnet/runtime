// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//

#ifdef FEATURE_NATIVEAOT
#include "common.h"
#include "gcenv.h"
#include "CommonMacros.inl"
#include "GCMemoryHelpers.inl"
#else
#include <fcall.h>
#include "gchelpers.inl"
#include "gcheaputilities.h"
#endif // FEATURE_NATIVEAOT

#ifdef FEATURE_MANUALLY_MANAGED_CARD_BUNDLES
#error The current assembly implementation of write barriers does not implement card bundles
#endif

// To simplify integration with the rest of the codebase and avoid complicating the build
// system, Wasm write barriers are implemented using inline assembly inside C functions, below.
// These write barriers use the Wasm-specific FCDECL2_RAW for a native calling convention instead
// of a managed calling convention (to omit the sp and pep parameters). This reduces code size
// considerably and simplifies the JIT. In order to make it safe to call these write barriers from
// inside of a managed function without manually updating the __stack_pointer global, the barriers
// *must* be implemented without use of the linear memory stack, and the best way to guarantee that
// is to implement the barriers by hand in assembly.

// Pointer-sized values use the pointer-width opcodes; comparison results, branch conditions
// and card bytes remain i32 on both Wasm32 and Wasm64.
#ifdef TARGET_WASM64
#define PTR_OP "i64"
#else
#define PTR_OP "i32"
#endif

#define ASM_HELPER_2(rettype, funcname, a1, a2) \
    EXTERN_C rettype __attribute__((naked)) F_CALL_CONV funcname(a1, a2)

#ifdef FEATURE_MULTITHREADING
#define REF_STORE PTR_OP ".atomic.store 0\n"
#define CHECKED_REF_STORE "atomic.fence\n" PTR_OP ".store 0\n"
#define CARD_LOAD "i32.atomic.load8_u 0\n"
#define CARD_STORE "i32.atomic.store8 0\n"
#else
#define REF_STORE PTR_OP ".store 0\n"
#define CHECKED_REF_STORE REF_STORE
#define CARD_LOAD "i32.load8_u 0\n"
#define CARD_STORE "i32.store8 0\n"
#endif

// Helper to make relevant GC globals and constants visible inside of inline assembly
#define GC_ASM(text) \
    asm(text \
        :: [g_lowest_address] "i" (&g_lowest_address), \
        [g_highest_address] "i" (&g_highest_address), \
        [g_ephemeral_low] "i" (&g_ephemeral_low), \
        [g_ephemeral_high] "i" (&g_ephemeral_high), \
        [g_card_table] "i" (&g_card_table), \
        [card_byte_shift] "i" (card_byte_shift) \
    )

EXTERN_C FCDECL2_RAW(void, RhpAssignRef, Object **dst, Object *ref);
ASM_HELPER_2(void, RhpAssignRef, Object **dst, Object *ref)
{
    GC_ASM(
        /* *dst = ref */
        "local.get 0\n"
        "local.get 1\n"
        REF_STORE
        /* if ((ref < ephemeral_low) || (ref >= ephemeral_high)) return */
        "local.get 1\n"
        PTR_OP ".const 0\n" PTR_OP ".load %[g_ephemeral_low]\n"
        PTR_OP ".lt_u\n"
        "local.get 1\n"
        PTR_OP ".const 0\n" PTR_OP ".load %[g_ephemeral_high]\n"
        PTR_OP ".ge_u\n"
        "i32.or\n"
        "if\n return\n end_if\n"
        /* dst = &g_card_table[(dst >> card_byte_shift)] */
        "local.get 0\n"
        PTR_OP ".const %[card_byte_shift]\n"
        PTR_OP ".shr_u\n"
        PTR_OP ".const 0\n"
        PTR_OP ".load %[g_card_table]\n"
        PTR_OP ".add\n"
        "local.tee 0\n"
        /* if (*dst == 255) return */
        CARD_LOAD
        "i32.const 255\n"
        "i32.eq\n"
        "if\n return\n end_if\n"
        /* *dst = 255 */
        "local.get 0\n"
        "i32.const 255\n"
        CARD_STORE
        "return\n"
    );
}

EXTERN_C FCDECL2_RAW(void, RhpCheckedAssignRef, Object **dst, Object *ref);
ASM_HELPER_2(void, RhpCheckedAssignRef, Object **dst, Object *ref)
{
    GC_ASM(
        /* *dst = ref */
        "local.get 0\n"
        "local.get 1\n"
        // The destination may be unaligned, so order the store without using an atomic store.
        CHECKED_REF_STORE
        /* if ((dst < lowest) || (dst >= highest)) return */
        "local.get 0\n"
        PTR_OP ".const 0\n" PTR_OP ".load %[g_lowest_address]\n"
        PTR_OP ".lt_u\n"
        "local.get 0\n"
        PTR_OP ".const 0\n" PTR_OP ".load %[g_highest_address]\n"
        PTR_OP ".ge_u\n"
        "i32.or\n"
        "if\n return\n end_if\n"
        /* if ((ref < ephemeral_low) || (ref >= ephemeral_high)) return */
        "local.get 1\n"
        PTR_OP ".const 0\n" PTR_OP ".load %[g_ephemeral_low]\n"
        PTR_OP ".lt_u\n"
        "local.get 1\n"
        PTR_OP ".const 0\n" PTR_OP ".load %[g_ephemeral_high]\n"
        PTR_OP ".ge_u\n"
        "i32.or\n"
        "if\n return\n end_if\n"
        /* dst = &g_card_table[(dst >> card_byte_shift)] */
        "local.get 0\n"
        PTR_OP ".const %[card_byte_shift]\n"
        PTR_OP ".shr_u\n"
        PTR_OP ".const 0\n"
        PTR_OP ".load %[g_card_table]\n"
        PTR_OP ".add\n"
        "local.tee 0\n"
        /* if (*dst == 255) return */
        CARD_LOAD
        "i32.const 255\n"
        "i32.eq\n"
        "if\n return\n end_if\n"
        /* *dst = 255 */
        "local.get 0\n"
        "i32.const 255\n"
        CARD_STORE
        "return\n"
    );
}
