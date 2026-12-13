// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// File: VarArgsNative.cpp
//

//
// This module contains the implementation of the native methods for the
//  varargs class(es)..
//


#include "common.h"
#include "object.h"
#include "excep.h"
#include "frames.h"
#include "vars.hpp"
#include "varargsnative.h"

extern "C" void QCALLTYPE ArgIterator_GetNextArg2(VARARGS* data, QCall::TypeHandle pType, TypedByRef* pResult, QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    BEGIN_QCALL;

    GCX_COOP();

    TypeHandle typehandle = pType.AsTypeHandle();

    unsigned size = 0;
    bool isValueType = false;

    CorElementType typ = typehandle.GetInternalCorElementType();
    if (CorTypeInfo::IsPrimitiveType(typ))
    {
        size = CorTypeInfo::Size(typ);
    }
    else if (typ == ELEMENT_TYPE_PTR)
    {
        size = sizeof(LPVOID);
    }
    else if (typ == ELEMENT_TYPE_VALUETYPE)
    {
        isValueType = true;
        size = typehandle.AsMethodTable()->GetNativeSize();
    }
    else
    {
        COMPlusThrow(kNotSupportedException, W("NotSupported_Type"));
    }
    const bool isFloatHfa = false;
    size = StackElemSize(size, isValueType, isFloatHfa);

#ifdef ENREGISTERED_PARAMTYPE_MAXSIZE
#ifdef TARGET_AMD64
    if (ArgIterator::IsArgPassedByRef(size))
#else
    if (size > ENREGISTERED_PARAMTYPE_MAXSIZE)
#endif
    {
        pResult->data = *(void**)data->VaListPtr;
        size = sizeof(void*);
    }
    else
#endif
    {
        pResult->data = (void*)data->VaListPtr;
    }

    pResult->type = typehandle;
    data->VaListPtr += size;

    END_QCALL;
}
