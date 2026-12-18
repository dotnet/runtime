// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "common.h"
#include "assemblynative.hpp"

extern "C" decltype(AssemblyNative_IsApplyUpdateSupported) __wrap_AssemblyNative_IsApplyUpdateSupported;
extern "C" decltype(AssemblyNative_ApplyUpdate) __wrap_AssemblyNative_ApplyUpdate;

extern "C" BOOL QCALLTYPE __wrap_AssemblyNative_IsApplyUpdateSupported(QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    *qcallError = 0;
    return FALSE;
}

extern "C" void QCALLTYPE __wrap_AssemblyNative_ApplyUpdate(
    QCall::AssemblyHandle assembly,
    UINT8* metadataDelta,
    INT32 metadataDeltaLength,
    UINT8* ilDelta,
    INT32 ilDeltaLength,
    UINT8* pdbDelta,
    INT32 pdbDeltaLength,
    QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    BEGIN_QCALL;
    COMPlusThrow(kInvalidOperationException, W("InvalidOperation_AssemblyNotEditable"));
    END_QCALL;
}
