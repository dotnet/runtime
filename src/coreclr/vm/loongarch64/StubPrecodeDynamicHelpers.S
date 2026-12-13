// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "asmconstants.h"
#include "unixasmmacros.inc"

#ifdef FEATURE_STUBPRECODE_DYNAMIC_HELPERS

// $t2 contains the secret parameter of the StubPrecode, which points to the helper data
#define DATA_SLOT(field) $t2, OFFSETOF__DynamicHelperStubArgs__ ## field
#define GENERIC_DICT_DATA_SLOT(field) $t2, OFFSETOF__GenericDictionaryDynamicHelperStubData__ ## field

        LEAF_ENTRY DynamicHelper_CallHelper_1Arg, _TEXT
                ld.d    $a0, DATA_SLOT(Constant1)
                ld.d    $t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG $t2
        LEAF_END DynamicHelper_CallHelper_1Arg, _TEXT

        LEAF_ENTRY DynamicHelper_CallHelper_AddSecondArg, _TEXT
                ld.d    $a1, DATA_SLOT(Constant1)
                ld.d    $t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG $t2
        LEAF_END DynamicHelper_CallHelper_AddSecondArg, _TEXT

        LEAF_ENTRY DynamicHelper_CallHelper_2Arg, _TEXT
                ld.d    $a0, DATA_SLOT(Constant1)
                ld.d    $a1, DATA_SLOT(Constant2)
                ld.d    $t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG $t2
        LEAF_END DynamicHelper_CallHelper_2Arg, _TEXT

        LEAF_ENTRY DynamicHelper_CallHelper_ArgMove, _TEXT
                ori     $a1, $a0, 0
                ld.d    $a0, DATA_SLOT(Constant1)
                ld.d    $t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG $t2
        LEAF_END DynamicHelper_CallHelper_ArgMove, _TEXT

        LEAF_ENTRY DynamicHelper_Return, _TEXT
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_Return, _TEXT

        LEAF_ENTRY DynamicHelper_ReturnConst, _TEXT
                ori     $a0, $t2, 0
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_ReturnConst, _TEXT

        LEAF_ENTRY DynamicHelper_ReturnIndirConst, _TEXT
                ld.d    $a0, $t2, 0
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_ReturnIndirConst, _TEXT

        LEAF_ENTRY DynamicHelper_ReturnIndirConstWithOffset, _TEXT
                ld.d    $a0, DATA_SLOT(Constant1)
                ld.d    $a0, $a0, 0
                ld.d    $a1, DATA_SLOT(Constant2)
                add.d   $a0, $a0, $a1
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_ReturnIndirConstWithOffset, _TEXT

        LEAF_ENTRY DynamicHelper_CallHelper_AddThirdArg, _TEXT
                ld.d    $a2, DATA_SLOT(Constant1)
                ld.d    $t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG $t2
        LEAF_END DynamicHelper_CallHelper_AddThirdArg, _TEXT

        LEAF_ENTRY DynamicHelper_CallHelper_AddThirdAndFourthArg, _TEXT
                ld.d    $a2, DATA_SLOT(Constant1)
                ld.d    $a3, DATA_SLOT(Constant2)
                ld.d    $t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG $t2
        LEAF_END DynamicHelper_CallHelper_AddThirdAndFourthArg, _TEXT

        // Generic dictionaries can have 2 or 3 indirections  (5 indirs of 32bit size, and 2 8 byte quantities)  = 40 bytes
        // If it has 2 its for a Method, and the first indirection is always offsetof(InstantiatiedMethodDesc, m_pPerInstInfo)
        // If it has 3 its for a Class, and the first indirection is always MethodTable::GetOffsetOfPerInstInfo
        // It can also have 0, 0, to just return the class type
        // Test For Null Or Not (If not present, cannot have a size check)
        // SizeCheck or not (Only needed if size > Some number)
        //
        // Also special case where we just return the TypeHandle or MethodDesc itself
        // Should probably have special case for 1, 2, 3 generic arg of MethodDesc/MethodTable

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class_SizeCheck_TestForNull, _TEXT
                // Save Generic Context
                ori     $a4, $a0, 0
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__MethodTable__m_pPerInstInfo
                // Standard Indirection
                ld.wu   $a1, GENERIC_DICT_DATA_SLOT(SecondIndir)
                ldx.d   $a0, $a0, $a1
                // SizeCheck
                ld.wu   $a1, GENERIC_DICT_DATA_SLOT(SizeOffset)
                ld.wu   $a2, GENERIC_DICT_DATA_SLOT(SlotOffset)
                ldx.d   $a3, $a0, $a1
                bgeu    $a2, $a3, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Class_SizeCheck_TestForNull_HelperCall)
                // Standard Indirection
                ld.wu   $a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                ldx.d   $a0, $a0, $a1
                // Null test
                beqz    $a0, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Class_SizeCheck_TestForNull_HelperCall)
                jirl    $r0, $ra, 0
LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Class_SizeCheck_TestForNull_HelperCall):
                ori     $a0, $a4, 0
                ld.d    $a1, GENERIC_DICT_DATA_SLOT(HandleArgs)
                PREPARE_EXTERNAL_VAR g_pClassWithSlotAndModule, $a3
                ld.d    $a3, $a3, 0
                EPILOG_BRANCH_REG $a3
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_SizeCheck_TestForNull, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class_TestForNull, _TEXT
                // Save Generic Context
                ori     $a4, $a0, 0
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__MethodTable__m_pPerInstInfo
                // Standard Indirection
                ld.wu   $a1, GENERIC_DICT_DATA_SLOT(SecondIndir)
                ldx.d   $a0, $a0, $a1
                // Standard Indirection
                ld.wu   $a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                ldx.d   $a0, $a0, $a1
                // Null test
                beqz    $a0, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Class_TestForNull_HelperCall)
                jirl    $r0, $ra, 0
LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Class_TestForNull_HelperCall):
                ori     $a0, $a4, 0
                ld.d    $a1, GENERIC_DICT_DATA_SLOT(HandleArgs)
                PREPARE_EXTERNAL_VAR g_pClassWithSlotAndModule, $a3
                ld.d    $a3, $a3, 0
                EPILOG_BRANCH_REG $a3
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_TestForNull, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class, _TEXT
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__MethodTable__m_pPerInstInfo
                // Standard Indirection
                ld.wu   $a1, GENERIC_DICT_DATA_SLOT(SecondIndir)
                ldx.d   $a0, $a0, $a1
                // Standard Indirection
                ld.wu   $a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                ldx.d   $a0, $a0, $a1
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull, _TEXT
                // Save Generic Context
                ori     $a4, $a0, 0
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo
                // SizeCheck
                ld.wu   $a1, GENERIC_DICT_DATA_SLOT(SizeOffset)
                ld.wu   $a2, GENERIC_DICT_DATA_SLOT(SlotOffset)
                ldx.d   $a3, $a0, $a1
                bgeu    $a2, $a3, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull_HelperCall)
                // Standard Indirection
                ld.wu   $a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                ldx.d   $a0, $a0, $a1
                // Null test
                beqz    $a0, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull_HelperCall)
                jirl    $r0, $ra, 0
LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull_HelperCall):
                ori     $a0, $a4, 0
                ld.d    $a1, GENERIC_DICT_DATA_SLOT(HandleArgs)
                PREPARE_EXTERNAL_VAR g_pMethodWithSlotAndModule, $a3
                ld.d    $a3, $a3, 0
                EPILOG_BRANCH_REG $a3
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_TestForNull, _TEXT
                // Save Generic Context
                ori     $a4, $a0, 0
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo
                // Standard Indirection
                ld.wu   $a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                ldx.d   $a0, $a0, $a1
                // Null test
                beqz    $a0, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Method_TestForNull_HelperCall)
                jirl    $r0, $ra, 0
LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Method_TestForNull_HelperCall):
                ori     $a0, $a4, 0
                ld.d    $a1, GENERIC_DICT_DATA_SLOT(HandleArgs)
                PREPARE_EXTERNAL_VAR g_pMethodWithSlotAndModule, $a3
                ld.d    $a3, $a3, 0
                EPILOG_BRANCH_REG $a3
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_TestForNull, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method, _TEXT
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo
                // Standard Indirection
                ld.wu   $a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                ldx.d   $a0, $a0, $a1
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class_0_0, _TEXT
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__MethodTable__m_pPerInstInfo
                // Standard Indirection
                ld.d    $a0, $a0, 0
                // Standard Indirection
                ld.d    $a0, $a0, 0
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_0_0, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class_0_1, _TEXT
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__MethodTable__m_pPerInstInfo
                // Standard Indirection
                ld.d    $a0, $a0, 0
                // Standard Indirection
                ld.d    $a0, $a0, 0x8
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_0_1, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class_0_2, _TEXT
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__MethodTable__m_pPerInstInfo
                // Standard Indirection
                ld.d    $a0, $a0, 0
                // Standard Indirection
                ld.d    $a0, $a0, 0x10
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_0_2, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class_0_3, _TEXT
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__MethodTable__m_pPerInstInfo
                // Standard Indirection
                ld.d    $a0, $a0, 0
                // Standard Indirection
                ld.d    $a0, $a0, 0x18
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_0_3, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_0, _TEXT
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo
                // Standard Indirection
                ld.d    $a0, $a0, 0
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_0, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_1, _TEXT
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo
                // Standard Indirection
                ld.d    $a0, $a0, 0x8
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_1, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_2, _TEXT
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo
                // Standard Indirection
                ld.d    $a0, $a0, 0x10
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_2, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_3, _TEXT
                // First indirection
                ld.d    $a0, $a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo
                // Standard Indirection
                ld.d    $a0, $a0, 0x18
                jirl    $r0, $ra, 0
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_3, _TEXT

#endif // FEATURE_STUBPRECODE_DYNAMIC_HELPERS
