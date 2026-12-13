// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// File: CLRVarArgs.cpp
//

//
// Variant-specific marshalling.


#include "common.h"
#include "clrvarargs.h"

DWORD VARARGS::CalcVaListSize(VARARGS *data)
{
    LIMITED_METHOD_CONTRACT;

    if (!data->IsManaged || data->RemainingArgs <= 0)
    {
        return 0;
    }

    DWORD dwVaListSize = 0;
    for (int i = 0; i < data->RemainingArgs; i++)
    {
        CorElementType elemType = data->Args[i].type.GetInternalCorElementType();
        if (CorTypeInfo::IsPrimitiveType(elemType) || elemType == ELEMENT_TYPE_PTR)
        {
            const bool isValueType = false;
            const bool isFloatHfa = false;
            DWORD cbSize = StackElemSize(CorTypeInfo::Size(elemType), isValueType, isFloatHfa);
#ifdef ENREGISTERED_PARAMTYPE_MAXSIZE
            if (cbSize > ENREGISTERED_PARAMTYPE_MAXSIZE)
                cbSize = sizeof(void*);
#endif
            dwVaListSize += cbSize;
        }
    }

    return dwVaListSize;
}

void VARARGS::MarshalToManagedVaList(va_list va, VARARGS *dataout)
{
    WRAPPER_NO_CONTRACT

#ifndef TARGET_UNIX
    _ASSERTE(dataout != NULL);
    dataout->Args = nullptr;
    dataout->VaListPtr = (BYTE*)va;
    dataout->RemainingArgs = 0;
    dataout->IsManaged = false;
#else
    PORTABILITY_ASSERT("Implement for Unix");
#endif
}

////////////////////////////////////////////////////////////////////////////////
// Marshal a ArgIterator to a pre-allocated va_list
////////////////////////////////////////////////////////////////////////////////
void
VARARGS::MarshalToUnmanagedVaList(
    va_list va, DWORD cbVaListSize, const VARARGS * data)
{
#ifndef TARGET_UNIX
    if (!data->IsManaged)
    {
        COMPlusThrow(kNotSupportedException);
    }

    BYTE * pdstbuffer = (BYTE *)va;
    BYTE * pdst = pdstbuffer;

    for (int i = 0; i < data->RemainingArgs; i++)
    {
        const TypedByRef& arg = data->Args[i];
        CorElementType elemType = arg.type.GetInternalCorElementType();
        switch (elemType)
        {
            case ELEMENT_TYPE_BOOLEAN:
            case ELEMENT_TYPE_I1:
            case ELEMENT_TYPE_U1:
            case ELEMENT_TYPE_I2:
            case ELEMENT_TYPE_U2:
            case ELEMENT_TYPE_CHAR:
            case ELEMENT_TYPE_I4:
            case ELEMENT_TYPE_U4:
            case ELEMENT_TYPE_I8:
            case ELEMENT_TYPE_U8:
            case ELEMENT_TYPE_R4:
            case ELEMENT_TYPE_R8:
            case ELEMENT_TYPE_I:
            case ELEMENT_TYPE_U:
            case ELEMENT_TYPE_PTR:
                {
                    const bool isValueType = false;
                    const bool isFloatHfa = false;
                    DWORD cbRaw = CorTypeInfo::Size(elemType);
                    DWORD cbSize = StackElemSize(cbRaw, isValueType, isFloatHfa);

#ifdef ENREGISTERED_PARAMTYPE_MAXSIZE
                    if (cbSize > ENREGISTERED_PARAMTYPE_MAXSIZE)
                        cbSize = sizeof(void*);
#endif

                    if (pdst + cbSize > pdstbuffer + cbVaListSize)
                        COMPlusThrow(kArgumentException);

                    ZeroMemory(pdst, cbSize);
                    CopyMemory(pdst, arg.data, cbRaw);

                    pdst += cbSize;
                }
                break;

            default:
                // non-IJW data type - we don't support marshaling these inside a va_list.
                COMPlusThrow(kNotSupportedException);
        }
    }
#else
    PORTABILITY_ASSERT("Implement for Unix");
#endif
} // VARARGS::MarshalToUnmanagedVaList
