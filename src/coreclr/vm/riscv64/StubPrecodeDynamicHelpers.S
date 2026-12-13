// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "asmconstants.h"
#include "unixasmmacros.inc"

#ifdef FEATURE_STUBPRECODE_DYNAMIC_HELPERS

// t2 contains the secret parameter of the StubPrecode, which points to the helper data
#define DATA_SLOT(field) OFFSETOF__DynamicHelperStubArgs__ ## field(t2)
#define GENERIC_DICT_DATA_SLOT(field) OFFSETOF__GenericDictionaryDynamicHelperStubData__ ## field(t2)

        LEAF_ENTRY DynamicHelper_CallHelper_1Arg, _TEXT
                ld      a0, DATA_SLOT(Constant1)
                ld      t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG t2
        LEAF_END DynamicHelper_CallHelper_1Arg, _TEXT

        LEAF_ENTRY DynamicHelper_CallHelper_AddSecondArg, _TEXT
                ld      a1, DATA_SLOT(Constant1)
                ld      t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG t2
        LEAF_END DynamicHelper_CallHelper_AddSecondArg, _TEXT

        LEAF_ENTRY DynamicHelper_CallHelper_2Arg, _TEXT
                ld      a0, DATA_SLOT(Constant1)
                ld      a1, DATA_SLOT(Constant2)
                ld      t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG t2
        LEAF_END DynamicHelper_CallHelper_2Arg, _TEXT

        LEAF_ENTRY DynamicHelper_CallHelper_ArgMove, _TEXT
                mv      a1, a0
                ld      a0, DATA_SLOT(Constant1)
                ld      t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG t2
        LEAF_END DynamicHelper_CallHelper_ArgMove, _TEXT

        LEAF_ENTRY DynamicHelper_Return, _TEXT
                ret
        LEAF_END DynamicHelper_Return, _TEXT

        LEAF_ENTRY DynamicHelper_ReturnConst, _TEXT
                mv      a0, t2
                ret
        LEAF_END DynamicHelper_ReturnConst, _TEXT

        LEAF_ENTRY DynamicHelper_ReturnIndirConst, _TEXT
                ld      a0, 0(t2)
                ret
        LEAF_END DynamicHelper_ReturnIndirConst, _TEXT

        LEAF_ENTRY DynamicHelper_ReturnIndirConstWithOffset, _TEXT
                ld      a0, DATA_SLOT(Constant1)
                ld      a0, 0(a0)
                ld      a1, DATA_SLOT(Constant2)
                add     a0, a0, a1
                ret
        LEAF_END DynamicHelper_ReturnIndirConstWithOffset, _TEXT

        LEAF_ENTRY DynamicHelper_CallHelper_AddThirdArg, _TEXT
                ld      a2, DATA_SLOT(Constant1)
                ld      t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG t2
        LEAF_END DynamicHelper_CallHelper_AddThirdArg, _TEXT

        LEAF_ENTRY DynamicHelper_CallHelper_AddThirdAndFourthArg, _TEXT
                ld      a2, DATA_SLOT(Constant1)
                ld      a3, DATA_SLOT(Constant2)
                ld      t2, DATA_SLOT(Helper)
                EPILOG_BRANCH_REG t2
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
                mv      a4, a0
                // First indirection
                ld      a0, OFFSETOF__MethodTable__m_pPerInstInfo(a0)
                // Standard Indirection
                lwu     a1, GENERIC_DICT_DATA_SLOT(SecondIndir)
                add     a0, a0, a1
                ld      a0, 0(a0)
                // SizeCheck
                lwu     a1, GENERIC_DICT_DATA_SLOT(SizeOffset)
                lwu     a2, GENERIC_DICT_DATA_SLOT(SlotOffset)
                add     a3, a0, a1
                ld      a3, 0(a3)
                bgeu    a2, a3, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Class_SizeCheck_TestForNull_HelperCall)
                // Standard Indirection
                lwu     a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                add     a0, a0, a1
                ld      a0, 0(a0)
                // Null test
                beqz    a0, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Class_SizeCheck_TestForNull_HelperCall)
                ret
LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Class_SizeCheck_TestForNull_HelperCall):
                mv      a0, a4
                ld      a1, GENERIC_DICT_DATA_SLOT(HandleArgs)
                PREPARE_EXTERNAL_VAR g_pClassWithSlotAndModule, a3
                ld      a3, 0(a3)
                EPILOG_BRANCH_REG a3
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_SizeCheck_TestForNull, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class_TestForNull, _TEXT
                // Save Generic Context
                mv      a4, a0
                // First indirection
                ld      a0, OFFSETOF__MethodTable__m_pPerInstInfo(a0)
                // Standard Indirection
                lwu     a1, GENERIC_DICT_DATA_SLOT(SecondIndir)
                add     a0, a0, a1
                ld      a0, 0(a0)
                // Standard Indirection
                lwu     a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                add     a0, a0, a1
                ld      a0, 0(a0)
                // Null test
                beqz    a0, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Class_TestForNull_HelperCall)
                ret
LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Class_TestForNull_HelperCall):
                mv      a0, a4
                ld      a1, GENERIC_DICT_DATA_SLOT(HandleArgs)
                PREPARE_EXTERNAL_VAR g_pClassWithSlotAndModule, a3
                ld      a3, 0(a3)
                EPILOG_BRANCH_REG a3
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_TestForNull, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class, _TEXT
                // First indirection
                ld      a0, OFFSETOF__MethodTable__m_pPerInstInfo(a0)
                // Standard Indirection
                lwu     a1, GENERIC_DICT_DATA_SLOT(SecondIndir)
                add     a0, a0, a1
                ld      a0, 0(a0)
                // Standard Indirection
                lwu     a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                add     a0, a0, a1
                ld      a0, 0(a0)
                ret
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull, _TEXT
                // Save Generic Context
                mv      a4, a0
                // First indirection
                ld      a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo(a0)
                // SizeCheck
                lwu     a1, GENERIC_DICT_DATA_SLOT(SizeOffset)
                lwu     a2, GENERIC_DICT_DATA_SLOT(SlotOffset)
                add     a3, a0, a1
                ld      a3, 0(a3)
                bgeu    a2, a3, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull_HelperCall)
                // Standard Indirection
                lwu     a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                add     a0, a0, a1
                ld      a0, 0(a0)
                // Null test
                beqz    a0, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull_HelperCall)
                ret
LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull_HelperCall):
                mv      a0, a4
                ld      a1, GENERIC_DICT_DATA_SLOT(HandleArgs)
                PREPARE_EXTERNAL_VAR g_pMethodWithSlotAndModule, a3
                ld      a3, 0(a3)
                EPILOG_BRANCH_REG a3
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_TestForNull, _TEXT
                // Save Generic Context
                mv      a4, a0
                // First indirection
                ld      a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo(a0)
                // Standard Indirection
                lwu     a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                add     a0, a0, a1
                ld      a0, 0(a0)
                // Null test
                beqz    a0, LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Method_TestForNull_HelperCall)
                ret
LOCAL_LABEL(DynamicHelper_GenericDictionaryLookup_Method_TestForNull_HelperCall):
                mv      a0, a4
                ld      a1, GENERIC_DICT_DATA_SLOT(HandleArgs)
                PREPARE_EXTERNAL_VAR g_pMethodWithSlotAndModule, a3
                ld      a3, 0(a3)
                EPILOG_BRANCH_REG a3
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_TestForNull, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method, _TEXT
                // First indirection
                ld      a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo(a0)
                // Standard Indirection
                lwu     a1, GENERIC_DICT_DATA_SLOT(LastIndir)
                add     a0, a0, a1
                ld      a0, 0(a0)
                ret
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class_0_0, _TEXT
                // First indirection
                ld      a0, OFFSETOF__MethodTable__m_pPerInstInfo(a0)
                // Standard Indirection
                ld      a0, 0(a0)
                // Standard Indirection
                ld      a0, 0(a0)
                ret
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_0_0, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class_0_1, _TEXT
                // First indirection
                ld      a0, OFFSETOF__MethodTable__m_pPerInstInfo(a0)
                // Standard Indirection
                ld      a0, 0(a0)
                // Standard Indirection
                ld      a0, 0x8(a0)
                ret
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_0_1, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class_0_2, _TEXT
                // First indirection
                ld      a0, OFFSETOF__MethodTable__m_pPerInstInfo(a0)
                // Standard Indirection
                ld      a0, 0(a0)
                // Standard Indirection
                ld      a0, 0x10(a0)
                ret
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_0_2, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Class_0_3, _TEXT
                // First indirection
                ld      a0, OFFSETOF__MethodTable__m_pPerInstInfo(a0)
                // Standard Indirection
                ld      a0, 0(a0)
                // Standard Indirection
                ld      a0, 0x18(a0)
                ret
        LEAF_END DynamicHelper_GenericDictionaryLookup_Class_0_3, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_0, _TEXT
                // First indirection
                ld      a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo(a0)
                // Standard Indirection
                ld      a0, 0(a0)
                ret
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_0, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_1, _TEXT
                // First indirection
                ld      a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo(a0)
                // Standard Indirection
                ld      a0, 0x8(a0)
                ret
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_1, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_2, _TEXT
                // First indirection
                ld      a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo(a0)
                // Standard Indirection
                ld      a0, 0x10(a0)
                ret
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_2, _TEXT

        LEAF_ENTRY DynamicHelper_GenericDictionaryLookup_Method_3, _TEXT
                // First indirection
                ld      a0, OFFSETOF__InstantiatedMethodDesc__m_pPerInstInfo(a0)
                // Standard Indirection
                ld      a0, 0x18(a0)
                ret
        LEAF_END DynamicHelper_GenericDictionaryLookup_Method_3, _TEXT

#endif // FEATURE_STUBPRECODE_DYNAMIC_HELPERS
