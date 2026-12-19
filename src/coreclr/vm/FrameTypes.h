// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef FRAME_TYPE_NAME
#define FRAME_TYPE_NAME(frameType)
#endif

FRAME_TYPE_NAME(InlinedCallFrame)
#ifdef TARGET_X86
FRAME_TYPE_NAME(TailCallFrame)
#endif
#ifdef FEATURE_HIJACK
FRAME_TYPE_NAME(ResumableFrame)
FRAME_TYPE_NAME(RedirectedThreadFrame)
#endif // FEATURE_HIJACK
FRAME_TYPE_NAME(FaultingExceptionFrame)
FRAME_TYPE_NAME(SoftwareExceptionFrame)
#if defined(DEBUGGING_SUPPORTED) && (!defined(TARGET_WASMARCH) || defined(FEATURE_COOPERATIVE_DEBUGGER))
FRAME_TYPE_NAME(FuncEvalFrame)
#endif // DEBUGGING_SUPPORTED && (!TARGET_WASMARCH || FEATURE_COOPERATIVE_DEBUGGER)
#ifdef FEATURE_COMINTEROP
#endif // FEATURE_COMINTEROP
#ifdef FEATURE_HIJACK
FRAME_TYPE_NAME(HijackFrame)
#endif // FEATURE_HIJACK
FRAME_TYPE_NAME(PrestubMethodFrame)
FRAME_TYPE_NAME(CallCountingHelperFrame)
FRAME_TYPE_NAME(StubDispatchFrame)
#ifdef FEATURE_RESOLVE_HELPER_DISPATCH
FRAME_TYPE_NAME(ResolveHelperFrame)
#endif // FEATURE_RESOLVE_HELPER_DISPATCH
FRAME_TYPE_NAME(ExternalMethodFrame)
FRAME_TYPE_NAME(DynamicHelperFrame)
FRAME_TYPE_NAME(DebuggerClassInitMarkFrame)
FRAME_TYPE_NAME(DebuggerExitFrame)
FRAME_TYPE_NAME(DebuggerU2MCatchHandlerFrame)
FRAME_TYPE_NAME(ExceptionFilterFrame)
#ifdef FEATURE_INTERPRETER
FRAME_TYPE_NAME(InterpreterFrame)
#endif // FEATURE_INTERPRETER

#undef FRAME_TYPE_NAME
