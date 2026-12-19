// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef _NAMEDINTRINSICLIST_H_
#define _NAMEDINTRINSICLIST_H_

// Named jit intrinsics.

// When adding a new intrinsic that will use the GT_INTRINSIC node and can throw, make sure
// to update the "OperMayThrow" and "fgValueNumberAddExceptionSet" methods to account for that.

enum NamedIntrinsic : unsigned short
{
    NI_Illegal = 0,

    NI_System_ArgumentNullException_ThrowIfNull,

    NI_System_Enum_Equals,
    NI_System_Enum_HasFlag,

    NI_System_BitConverter_DoubleToInt64Bits,
    NI_System_BitConverter_Int32BitsToSingle,
    NI_System_BitConverter_Int64BitsToDouble,
    NI_System_BitConverter_SingleToInt32Bits,

    NI_System_Buffer_Memmove,
    NI_System_SpanHelpers_Memmove,

    NI_System_Half_FusedMultiplyAdd,
    NI_System_Half_ReciprocalEstimate,
    NI_System_Half_ReciprocalSqrtEstimate,
    NI_System_Half_Round,
    NI_System_Half_Sqrt,

    NI_System_Half_op_Addition,
    NI_System_Half_op_Decrement,
    NI_System_Half_op_Division,
    NI_System_Half_op_Equality,
    NI_System_Half_op_Explicit,
    NI_System_Half_op_GreaterThan,
    NI_System_Half_op_GreaterThanOrEqual,
    NI_System_Half_op_Increment,
    NI_System_Half_op_Inequality,
    NI_System_Half_op_LessThan,
    NI_System_Half_op_LessThanOrEqual,
    NI_System_Half_op_Multiply,
    NI_System_Half_op_Subtraction,

    NI_System_Half_get_MinValue,
    NI_System_Half_get_MaxValue,
    NI_System_Half_get_Epsilon,
    NI_System_Half_get_NaN,
    NI_System_Half_get_PositiveInfinity,
    NI_System_Half_get_NegativeInfinity,
    NI_System_Half_get_One,
    NI_System_Half_get_Zero,

    NI_System_Half_Ceiling,
    NI_System_Half_Floor,
    NI_System_Half_Truncate,

    NI_SYSTEM_MATH_START,
    NI_System_Math_Abs,
    NI_System_Math_Acos,
    NI_System_Math_Acosh,
    NI_System_Math_Asin,
    NI_System_Math_Asinh,
    NI_System_Math_Atan,
    NI_System_Math_Atanh,
    NI_System_Math_Atan2,
    NI_System_Math_Cbrt,
    NI_System_Math_Ceiling,
    NI_System_Math_Cos,
    NI_System_Math_Cosh,
    NI_System_Math_Exp,
    NI_System_Math_Floor,
    NI_System_Math_FusedMultiplyAdd,
    NI_System_Math_ILogB,
    NI_System_Math_Log,
    NI_System_Math_Log2,
    NI_System_Math_Log10,
    NI_System_Math_Max,
    NI_System_Math_MaxMagnitude,
    NI_System_Math_MaxMagnitudeNumber,
    NI_System_Math_MaxNative,
    NI_System_Math_MaxNumber,
    NI_System_Math_MaxUnsigned,
    NI_System_Math_Min,
    NI_System_Math_MinMagnitude,
    NI_System_Math_MinMagnitudeNumber,
    NI_System_Math_MinNative,
    NI_System_Math_MinNumber,
    NI_System_Math_MinUnsigned,
    NI_System_Math_MultiplyAddEstimate,
    NI_System_Math_Pow,
    NI_System_Math_ReciprocalEstimate,
    NI_System_Math_ReciprocalSqrtEstimate,
    NI_System_Math_Round,
    NI_System_Math_Sin,
    NI_System_Math_Sinh,
    NI_System_Math_Sqrt,
    NI_System_Math_Tan,
    NI_System_Math_Tanh,
    NI_System_Math_Truncate,
    NI_SYSTEM_MATH_END,

    NI_System_Collections_Generic_Comparer_get_Default,
    NI_System_Collections_Generic_EqualityComparer_get_Default,
    NI_System_Buffers_Binary_BinaryPrimitives_ReverseEndianness,

    NI_System_GC_KeepAlive,

    NI_System_Text_UTF8Encoding_UTF8EncodingSealed_ReadUtf8,

    NI_System_Threading_Thread_get_CurrentThread,
    NI_System_Threading_Thread_get_ManagedThreadId,
    NI_System_Threading_Thread_FastPollGC,
    NI_System_Threading_Volatile_Read,
    NI_System_Threading_Volatile_Write,
    NI_System_Threading_Volatile_ReadBarrier,
    NI_System_Threading_Volatile_WriteBarrier,
    NI_System_Type_get_IsEnum,
    NI_System_Type_GetEnumUnderlyingType,
    NI_System_Type_get_IsValueType,
    NI_System_Type_get_IsPrimitive,
    NI_System_Type_get_IsByRefLike,
    NI_System_Type_get_TypeHandle,
    NI_System_Type_get_IsGenericType,
    NI_System_Type_IsAssignableFrom,
    NI_System_Type_IsAssignableTo,
    NI_System_Type_op_Equality,
    NI_System_Type_op_Inequality,
    NI_System_Type_GetTypeFromHandle,
    NI_System_Type_GetGenericTypeDefinition,
    NI_System_Activator_CreateInstance_T,
    NI_System_Array_Clone,
    NI_System_Array_GetLength,
    NI_System_Array_GetLowerBound,
    NI_System_Array_GetUpperBound,
    NI_System_Object_MemberwiseClone,
    NI_System_Object_GetType,
    NI_System_RuntimeTypeHandle_ToIntPtr,
    NI_System_RuntimeType_get_TypeHandle,
    NI_System_StubHelpers_NextCallReturnAddress,

    NI_Array_Address,
    NI_Array_Get,
    NI_Array_Set,

    NI_System_Activator_AllocatorOf,
    NI_System_Activator_DefaultConstructorOf,

    NI_Internal_Runtime_MethodTable_Of,

    NI_System_Runtime_CompilerServices_RuntimeHelpers_CreateSpan,
    NI_System_Runtime_CompilerServices_RuntimeHelpers_InitializeArray,
    NI_System_Runtime_CompilerServices_RuntimeHelpers_IsKnownConstant,
    NI_System_Runtime_CompilerServices_RuntimeHelpers_IsRuntimeAsync,
    NI_System_Runtime_CompilerServices_RuntimeHelpers_IsReferenceOrContainsReferences,
    NI_System_Runtime_CompilerServices_RuntimeHelpers_GetMethodTable,
    NI_System_Runtime_CompilerServices_RuntimeHelpers_WriteBarrier,
    NI_System_Runtime_CompilerServices_RuntimeHelpers_SetNextCallGenericContext,
    NI_System_Runtime_CompilerServices_RuntimeHelpers_SetNextCallAsyncContinuation,

    NI_System_Runtime_CompilerServices_AsyncHelpers_AsyncSuspend,
    NI_System_Runtime_CompilerServices_AsyncHelpers_Await,
    NI_System_Runtime_CompilerServices_AsyncHelpers_AsyncCallContinuation,
    NI_System_Runtime_CompilerServices_AsyncHelpers_TailAwait,
    NI_System_Runtime_CompilerServices_AsyncHelpers_AwaitAwaiter,
    NI_System_Runtime_CompilerServices_AsyncHelpers_UnsafeAwaitAwaiter,
    NI_System_Runtime_CompilerServices_AsyncHelpers_Suspend,
    NI_System_Runtime_CompilerServices_AsyncHelpers_TransparentSuspend,

    NI_System_Runtime_CompilerServices_StaticsHelpers_VolatileReadAsByref,

    NI_System_Runtime_InteropService_MemoryMarshal_GetArrayDataReference,

    NI_System_String_Equals,
    NI_System_String_FastAllocateString,
    NI_System_String_get_Chars,
    NI_System_String_get_Length,
    NI_System_String_op_Implicit,
    NI_System_String_StartsWith,
    NI_System_String_EndsWith,
    NI_System_Span_get_Item,
    NI_System_Span_get_Length,
    NI_System_SpanHelpers_ClearWithoutReferences,
    NI_System_SpanHelpers_Fill,
    NI_System_SpanHelpers_SequenceEqual,
    NI_System_ReadOnlySpan_get_Item,
    NI_System_ReadOnlySpan_get_Length,

    NI_System_MemoryExtensions_AsSpan,
    NI_System_MemoryExtensions_Equals,
    NI_System_MemoryExtensions_SequenceEqual,
    NI_System_MemoryExtensions_StartsWith,
    NI_System_MemoryExtensions_EndsWith,

    NI_System_Threading_Interlocked_And,
    NI_System_Threading_Interlocked_Or,
    NI_System_Threading_Interlocked_CompareExchange,
    NI_System_Threading_Interlocked_Exchange,
    NI_System_Threading_Interlocked_ExchangeAdd,
    NI_System_Threading_Interlocked_MemoryBarrier,

    NI_System_Threading_Tasks_Task_ConfigureAwait,
    NI_System_Threading_Tasks_Task_FromResult,
    NI_System_Threading_Tasks_Task_get_CompletedTask,

    NI_System_Threading_Tasks_ValueTask_FromResult,
    NI_System_Threading_Tasks_ValueTask_get_CompletedTask,
    NI_System_Threading_Tasks_ValueTask__ctor,
    NI_System_Threading_Tasks_ValueTask_AsTask,

    NI_System_Threading_Tasks_ValueTask_1__ctor,
    NI_System_Threading_Tasks_ValueTask_1_AsTask,

    // These are special marker IDs so that we still get the inlining profitability boost.
    NI_System_Numerics_Intrinsic,
    NI_System_Runtime_Intrinsics_Intrinsic,
    NI_System_Runtime_Intrinsics_PlatformIntrinsic,

    // Support-query identities; resolution determines their value for the target.
    NI_IsSupported,
    NI_IsHardwareAccelerated,

#if defined(FEATURE_HW_INTRINSICS)
    NI_HW_INTRINSIC_START,

    // clang-format off
#define HARDWARE_INTRINSIC(isa, name, simdSize, numArgs, t1, t2, t3, t4, t5, t6, t7, t8, t9, t10, intCost, fltCost, category, flag) \
    NI_##isa##_##name,
#include "hwintrinsiclist.h"
    // clang-format on

    NI_HW_INTRINSIC_END,
#endif // FEATURE_HW_INTRINSICS

#if defined(FEATURE_SIMD)
    NI_SIMD_UpperRestore,
    NI_SIMD_UpperSave,
#endif // FEATURE_SIMD

    //
    // Special Import Intrinsics
    //

    NI_SPECIAL_IMPORT_START,

    // These are used by HWIntrinsics but are defined more generally
    // to allow dead code optimization and handle the recursion case

    NI_IsSupported_True,
    NI_IsSupported_False,
    NI_IsSupported_Dynamic,
    NI_IsSupported_Type,
    NI_Throw_PlatformNotSupportedException,
    NI_Vector_GetCount,

    NI_SPECIAL_IMPORT_END,

    //
    // System.Runtime.CompilerServices.Unsafe Intrinsics
    //

    NI_SRCS_UNSAFE_START,

    NI_SRCS_UNSAFE_Add,
    NI_SRCS_UNSAFE_AddByteOffset,
    NI_SRCS_UNSAFE_AreSame,
    NI_SRCS_UNSAFE_As,
    NI_SRCS_UNSAFE_AsPointer,
    NI_SRCS_UNSAFE_AsRef,
    NI_SRCS_UNSAFE_BitCast,
    NI_SRCS_UNSAFE_ByteOffset,
    NI_SRCS_UNSAFE_Copy,
    NI_SRCS_UNSAFE_CopyBlock,
    NI_SRCS_UNSAFE_CopyBlockUnaligned,
    NI_SRCS_UNSAFE_InitBlock,
    NI_SRCS_UNSAFE_InitBlockUnaligned,
    NI_SRCS_UNSAFE_IsAddressGreaterThan,
    NI_SRCS_UNSAFE_IsAddressGreaterThanOrEqualTo,
    NI_SRCS_UNSAFE_IsAddressLessThan,
    NI_SRCS_UNSAFE_IsAddressLessThanOrEqualTo,
    NI_SRCS_UNSAFE_IsNullRef,
    NI_SRCS_UNSAFE_NullRef,
    NI_SRCS_UNSAFE_Read,
    NI_SRCS_UNSAFE_ReadUnaligned,
    NI_SRCS_UNSAFE_SizeOf,
    NI_SRCS_UNSAFE_SkipInit,
    NI_SRCS_UNSAFE_Subtract,
    NI_SRCS_UNSAFE_SubtractByteOffset,
    NI_SRCS_UNSAFE_Unbox,
    NI_SRCS_UNSAFE_Write,
    NI_SRCS_UNSAFE_WriteUnaligned,

    NI_SRCS_UNSAFE_END,

    //
    // Primitive Intrinsics
    //

    NI_PRIMITIVE_START,

    NI_PRIMITIVE_ConvertToInteger,
    NI_PRIMITIVE_ConvertToIntegerNative,
    NI_PRIMITIVE_Crc32C,
    NI_PRIMITIVE_LeadingZeroCount,
    NI_PRIMITIVE_Log2,
    NI_PRIMITIVE_PopCount,
    NI_PRIMITIVE_RotateLeft,
    NI_PRIMITIVE_RotateRight,
    NI_PRIMITIVE_SaturateToInt8,
    NI_PRIMITIVE_SaturateToInt16,
    NI_PRIMITIVE_SaturateToUInt8,
    NI_PRIMITIVE_SaturateToUInt16,
    NI_PRIMITIVE_TrailingZeroCount,

    NI_PRIMITIVE_END,

    //
    // Enumeration Intrinsics
    //
    NI_System_SZArrayHelper_GetEnumerator,
    NI_System_Array_T_GetEnumerator,
    NI_System_Collections_Generic_IEnumerable_GetEnumerator,

    NI_System_Array_MayHaveSoaLayout,
    NI_System_Array_ReadSoaStrided,
    NI_System_Array_ReadSoaPrepared,
    NI_System_Array_WriteSoaStrided,
    NI_System_Array_CanSortStrided,
    NI_System_Array_HasSoaLayout,
};

#endif // _NAMEDINTRINSICLIST_H_
