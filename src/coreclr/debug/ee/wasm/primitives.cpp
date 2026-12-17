// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "stdafx.h"

void CopyREGDISPLAY(REGDISPLAY* destination, REGDISPLAY* source)
{
    LIMITED_METHOD_CONTRACT;

    *destination = *source;
    if (source->pCurrentContext == &source->ctxOne)
    {
        destination->pCurrentContext = &destination->ctxOne;
        destination->pCallerContext = &destination->ctxTwo;
    }
    else if (source->pCurrentContext == &source->ctxTwo)
    {
        destination->pCurrentContext = &destination->ctxTwo;
        destination->pCallerContext = &destination->ctxOne;
    }

    if (source->pCurrentContextPointers == &source->ctxPtrsOne)
    {
        destination->pCurrentContextPointers = &destination->ctxPtrsOne;
        destination->pCallerContextPointers = &destination->ctxPtrsTwo;
    }
    else if (source->pCurrentContextPointers == &source->ctxPtrsTwo)
    {
        destination->pCurrentContextPointers = &destination->ctxPtrsTwo;
        destination->pCallerContextPointers = &destination->ctxPtrsOne;
    }
}

void CORDbgCopyThreadContext(BYTE* destination, ULONG32 destinationSize, const BYTE* source, ULONG32 sourceSize)
{
    LIMITED_METHOD_CONTRACT;

    if (destinationSize < sizeof(DT_CONTEXT) || sourceSize < sizeof(DT_CONTEXT))
    {
        _ASSERTE(!"Incomplete Wasm interpreter context");
        return;
    }
    memcpy(destination, source, sizeof(DT_CONTEXT));
}
