// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef ASYNC_STACK_WALKER_INTERNAL_H
#define ASYNC_STACK_WALKER_INTERNAL_H

struct RuntimeAsyncLayout;
struct AsyncStackWalkerCaptureContext;

extern "C" void QCALLTYPE AsyncStackWalker_Initialize(
    const RuntimeAsyncLayout *layout,
    void *tlsSlot,
    QCallExceptionStatus* qcallError);

extern "C" INT32 QCALLTYPE AsyncStackWalker_CaptureAsyncCallstacks(
    AsyncStackWalkerCaptureContext *context,
    QCallExceptionStatus* qcallError);

#endif // ASYNC_STACK_WALKER_INTERNAL_H
