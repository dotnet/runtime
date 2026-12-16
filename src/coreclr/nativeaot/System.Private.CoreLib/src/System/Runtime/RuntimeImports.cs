// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Internal.Runtime;
using Internal.Runtime.CompilerServices;

using CorElementType = System.Reflection.CorElementType;

namespace System.Runtime
{
    // CONTRACT with Runtime
    // This class lists all the static methods that the NativeAOT runtime exports to a class library
    // These are not expected to change much but are needed by the class library to implement its functionality
    //
    //      The contents of this file can be modified if needed by the class library
    //      E.g., the class and methods are marked internal assuming that only the base class library needs them
    //            but if a class library wants to factor differently (such as putting the GCHandle methods in an
    //            optional library, those methods can be moved to a different file/namespace/dll
    internal static partial class RuntimeImports
    {
        internal const string RuntimeLibrary = "*";

#if TARGET_X86 || TARGET_WASMARCH
        private const bool UseMathHelpers = true;
#else
        private const bool UseMathHelpers = false;
#endif

        //
        // calls to GC
        // These methods are needed to implement System.GC like functionality (optional)
        //

        // Used by __Finalizer that is shared with Test.CoreLib
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhIsPromoted")]
        internal static extern bool RhIsPromoted(object obj);

        [LibraryImport(RuntimeLibrary)]
        internal static unsafe partial void RhAllocateNewArray(MethodTable* pArrayEEType, uint numElements, uint flags, void* pResult);

        [LibraryImport(RuntimeLibrary)]
        internal static unsafe partial void RhAllocateNewObject(IntPtr pEEType, uint flags, void* pResult);

        //
        // calls to runtime for thunk pool
        //

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [RuntimeImport(EntryPoint = "RhpGetNumThunkBlocksPerMapping")]
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern safe int RhpGetNumThunkBlocksPerMapping();

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [RuntimeImport(EntryPoint = "RhpGetNumThunksPerBlock")]
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern safe int RhpGetNumThunksPerBlock();

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [RuntimeImport(EntryPoint = "RhpGetThunkSize")]
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern safe int RhpGetThunkSize();

        [RuntimeImport(EntryPoint = "RhpGetThunkDataBlockAddress")]
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern IntPtr RhpGetThunkDataBlockAddress(IntPtr thunkStubAddress);

        [RuntimeImport(EntryPoint = "RhpGetThunkStubsBlockAddress")]
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern IntPtr RhpGetThunkStubsBlockAddress(IntPtr thunkDataAddress);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [RuntimeImport(EntryPoint = "RhpGetThunkBlockSize")]
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern safe int RhpGetThunkBlockSize();

        //
        // calls to runtime for type equality checks
        //

        [MethodImpl(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhTypeCast_AreTypesAssignable")]
        internal static extern unsafe bool AreTypesAssignable(MethodTable* pSourceType, MethodTable* pTargetType);

        [MethodImpl(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhTypeCast_CheckArrayStore")]
        internal static extern void RhCheckArrayStore(object array, object? obj);

        //
        // calls to runtime for allocation
        // These calls are needed in types which cannot use "new" to allocate and need to do it manually
        //
        // calls to runtime for allocation
        //
        [MethodImpl(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhBoxAny")]
        internal static extern unsafe object RhBoxAny(ref byte pData, MethodTable* pEEType);

        [MethodImpl(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhNewObject")]
        internal static extern unsafe object RhNewObject(MethodTable* pEEType);

        [MethodImpl(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhNewArray")]
        internal static extern unsafe Array RhNewArray(MethodTable* pEEType, nint length);

        [MethodImpl(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhNewVariableSizeObject")]
        internal static extern unsafe Array RhNewVariableSizeObject(MethodTable* pEEType, int length);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhGetNewObjectHelper")]
        internal static extern unsafe IntPtr RhGetNewObjectHelper(MethodTable* pEEType);

        [MethodImpl(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhUnbox")]
        internal static extern unsafe void RhUnbox(object? obj, ref byte data, MethodTable* pUnboxToEEType);

        //
        // MethodTable interrogation methods.
        //

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhGetGCDescSize")]
        internal static extern unsafe int RhGetGCDescSize(MethodTable* eeType);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhResolveDispatch")]
        internal static extern unsafe IntPtr RhResolveDispatch(object pObject, MethodTable* pInterfaceType, ushort slot);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhpResolveInterfaceMethod")]
        internal static extern IntPtr RhpResolveInterfaceMethod(object pObject, IntPtr pCell);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhResolveDispatchOnType")]
        internal static extern unsafe IntPtr RhResolveDispatchOnType(MethodTable* instanceType, MethodTable* interfaceType, ushort slot);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhResolveStaticDispatchOnType")]
        internal static extern unsafe IntPtr RhResolveStaticDispatchOnType(MethodTable* instanceType, MethodTable* interfaceType, ushort slot, MethodTable** pGenericContext);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhResolveDynamicInterfaceCastableDispatchOnType")]
        internal static extern unsafe IntPtr RhResolveDynamicInterfaceCastableDispatchOnType(MethodTable* instanceType, MethodTable* interfaceType, ushort slot, MethodTable** pGenericContext);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhpRegisterDispatchCache")]
        internal static extern void RhpRegisterDispatchCache(ref byte cache);

        //
        // Support for GC and HandleTable callouts.
        //

        internal enum GcRestrictedCalloutKind
        {
            StartCollection = 0, // Collection is about to begin
            EndCollection = 1, // Collection has completed
            AfterMarkPhase = 2, // All live objects are marked (not including ready for finalization objects),
                                // no handles have been cleared
        }

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhRegisterGcCallout")]
        internal static extern bool RhRegisterGcCallout(GcRestrictedCalloutKind eKind, IntPtr pCalloutMethod);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhUnregisterGcCallout")]
        internal static extern void RhUnregisterGcCallout(GcRestrictedCalloutKind eKind, IntPtr pCalloutMethod);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhRegisterRefCountedHandleCallback")]
        internal static extern unsafe bool RhRegisterRefCountedHandleCallback(IntPtr pCalloutMethod, MethodTable* pTypeFilter);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhUnregisterRefCountedHandleCallback")]
        internal static extern unsafe void RhUnregisterRefCountedHandleCallback(IntPtr pCalloutMethod, MethodTable* pTypeFilter);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint =
#if TARGET_WINDOWS && TARGET_X86
            "_RhIUnknown_AddRef@4"
#else
            "RhIUnknown_AddRef"
#endif
        )]
        internal static extern uint RhIUnknown_AddRef(nint pThis);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint =
#if TARGET_WINDOWS && TARGET_X86
            "_RhUntracked_AddRefRelease@4"
#else
            "RhUntracked_AddRefRelease"
#endif
        )]
        internal static extern uint RhUntracked_AddRefRelease(nint pThis);

#if FEATURE_OBJCMARSHAL
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhRegisterObjectiveCMarshalBeginEndCallback")]
        internal static extern bool RhRegisterObjectiveCMarshalBeginEndCallback(IntPtr pCalloutMethod);
#endif

        //
        // Blob support
        //
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhFindBlob")]
        private static extern unsafe bool RhFindBlob(ref TypeManagerHandle typeManagerHandle, uint blobId, byte** ppbBlob, uint* pcbBlob);

        internal static unsafe bool RhFindBlob(TypeManagerHandle typeManagerHandle, uint blobId, byte** ppbBlob, uint* pcbBlob)
        {
            return RhFindBlob(ref typeManagerHandle, blobId, ppbBlob, pcbBlob);
        }

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhpCreateTypeManager")]
        internal static extern unsafe TypeManagerHandle RhpCreateTypeManager(IntPtr osModule, IntPtr moduleHeader, IntPtr* pClasslibFunctions, int nClasslibFunctions);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhpRegisterOsModule")]
        internal static extern unsafe IntPtr RhpRegisterOsModule(IntPtr osModule);

        [RuntimeImport(EntryPoint = "RhpGetModuleSection")]
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        private static extern IntPtr RhGetModuleSection(ref TypeManagerHandle module, ReadyToRunSectionType section, out int length);

        internal static IntPtr RhGetModuleSection(TypeManagerHandle module, ReadyToRunSectionType section, out int length)
        {
            return RhGetModuleSection(ref module, section, out length);
        }

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhGetLoadedOSModules")]
        internal static extern uint RhGetLoadedOSModules(IntPtr[] resultArray);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhGetOSModuleFromPointer")]
        internal static extern IntPtr RhGetOSModuleFromPointer(IntPtr pointerVal);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhGetCodeTarget")]
        public static extern IntPtr RhGetCodeTarget(IntPtr pCode);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhGetTargetOfUnboxingAndInstantiatingStub")]
        public static extern IntPtr RhGetTargetOfUnboxingAndInstantiatingStub(IntPtr pCode);

        //
        // EH helpers
        //
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhGetModuleFileName")]
#if TARGET_WINDOWS
        internal static extern unsafe int RhGetModuleFileName(IntPtr moduleHandle, out char* moduleName);
#else
        internal static extern unsafe int RhGetModuleFileName(IntPtr moduleHandle, out byte* moduleName);
#endif

        //
        // StackTrace helper
        //

        // Fetch a (managed) stack trace.  Fills in the given array with "return address IPs" for the current
        // thread's (managed) stack (array index 0 will be the caller of this method).  The return value is
        // the number of frames in the stack or a negative number (representing the required array size) if
        // the passed-in buffer is too small.
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhGetCurrentThreadStackTrace")]
        internal static extern int RhGetCurrentThreadStackTrace(IntPtr[] outputBuffer);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhpGetCurrentExInfo")]
        internal static extern unsafe EH.ExInfo* RhpGetCurrentExInfo();

        // Moves memory from smem to dmem. Size must be a positive value.
        // This copy uses an intrinsic to be safe for copying arbitrary bits of
        // heap memory
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhBulkMoveWithWriteBarrier")]
        internal static extern unsafe void RhBulkMoveWithWriteBarrier(ref byte dmem, ref byte smem, nuint size);

        //
        // Interlocked helpers
        //
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhpLockCmpXchg32")]
        internal static extern int InterlockedCompareExchange(ref int location1, int value, int comparand);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhpLockCmpXchg32")]
        internal static extern unsafe int InterlockedCompareExchange(int* location1, int value, int comparand);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhpLockCmpXchg64")]
        internal static extern long InterlockedCompareExchange(ref long location1, long value, long comparand);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhpCheckedLockCmpXchg")]
        internal static extern object InterlockedCompareExchange(ref object? location1, object? value, object? comparand);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "RhpCheckedXchg")]
        internal static extern object InterlockedExchange([NotNullIfNotNull(nameof(value))] ref object? location1, object? value);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Acos" : "acos")]
        internal static extern safe double acos(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Acos" : "acosf")]
        internal static extern safe float acosf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Acosh" : "acosh")]
        internal static extern safe double acosh(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Acosh" : "acoshf")]
        internal static extern safe float acoshf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Asin" : "asin")]
        internal static extern safe double asin(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Asin" : "asinf")]
        internal static extern safe float asinf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Asinh" : "asinh")]
        internal static extern safe double asinh(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Asinh" : "asinhf")]
        internal static extern safe float asinhf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Atan" : "atan")]
        internal static extern safe double atan(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Atan" : "atanf")]
        internal static extern safe float atanf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Atan2" : "atan2")]
        internal static extern safe double atan2(double y, double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Atan2" : "atan2f")]
        internal static extern safe float atan2f(float y, float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Atanh" : "atanh")]
        internal static extern safe double atanh(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Atanh" : "atanhf")]
        internal static extern safe float atanhf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Cbrt" : "cbrt")]
        internal static extern safe double cbrt(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Cbrt" : "cbrtf")]
        internal static extern safe float cbrtf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Ceiling" : "ceil")]
        internal static extern safe double ceil(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Ceiling" : "ceilf")]
        internal static extern safe float ceilf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Cos" : "cos")]
        internal static extern safe double cos(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Cos" : "cosf")]
        internal static extern safe float cosf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Cosh" : "cosh")]
        internal static extern safe double cosh(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Cosh" : "coshf")]
        internal static extern safe float coshf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Exp" : "exp")]
        internal static extern safe double exp(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Exp" : "expf")]
        internal static extern safe float expf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Floor" : "floor")]
        internal static extern safe double floor(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Floor" : "floorf")]
        internal static extern safe float floorf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Log" : "log")]
        internal static extern safe double log(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Log" : "logf")]
        internal static extern safe float logf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Log2" : "log2")]
        internal static extern safe double log2(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Log2" : "log2f")]
        internal static extern safe float log2f(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Log10" : "log10")]
        internal static extern safe double log10(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Log10" : "log10f")]
        internal static extern safe float log10f(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Pow" : "pow")]
        internal static extern safe double pow(double x, double y);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Pow" : "powf")]
        internal static extern safe float powf(float x, float y);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Sin" : "sin")]
        internal static extern safe double sin(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Sin" : "sinf")]
        internal static extern safe float sinf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Sinh" : "sinh")]
        internal static extern safe double sinh(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Sinh" : "sinhf")]
        internal static extern safe float sinhf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Sqrt" : "sqrt")]
        internal static extern safe double sqrt(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Sqrt" : "sqrtf")]
        internal static extern safe float sqrtf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Tan" : "tan")]
        internal static extern safe double tan(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Tan" : "tanf")]
        internal static extern safe float tanf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_Tanh" : "tanh")]
        internal static extern safe double tanh(double x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_Tanh" : "tanhf")]
        internal static extern safe float tanhf(float x);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_FMod" : "fmod")]
        internal static extern safe double fmod(double x, double y);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_FMod" : "fmodf")]
        internal static extern safe float fmodf(float x, float y);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_FusedMultiplyAdd" : "fma")]
        internal static extern safe double fma(double x, double y, double z);

        /// <safety>Runtime import that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_FusedMultiplyAdd" : "fmaf")]
        internal static extern safe float fmaf(float x, float y, float z);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "Math_ModF" : "modf")]
        internal static extern unsafe double modf(double x, double* intptr);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = UseMathHelpers ? "MathF_ModF" : "modff")]
        internal static extern unsafe float modff(float x, float* intptr);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "Math_SinCos")]
        internal static extern unsafe void sincos(double x, double* sin, double* cos);

        [MethodImplAttribute(MethodImplOptions.InternalCall)]
        [RuntimeImport(EntryPoint = "MathF_SinCos")]
        internal static extern unsafe void sincosf(float x, float* sin, float* cos);

    }
}
