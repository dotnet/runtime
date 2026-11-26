// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

//

/*****************************************************************************\
*                                                                             *
* CorInfo.h -    EE / Code generator interface                                *
*                                                                             *
*******************************************************************************
*
* This file exposes CLR runtime functionality. It can be used by compilers,
* both Just-in-time and ahead-of-time, to generate native code which
* executes in the runtime environment.
*******************************************************************************

//////////////////////////////////////////////////////////////////////////////////////////////////////////
//
// NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE
//
// The JIT/EE interface is versioned. By "interface", we mean mean any and all communication between the
// JIT and the EE. Any time a change is made to the interface, the JIT/EE interface version identifier
// must be updated. See code:JITEEVersionIdentifier for more information.
//
// NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE NOTE
//
//////////////////////////////////////////////////////////////////////////////////////////////////////////

#EEJitContractDetails

The semantic contract between the EE and the JIT should be documented here It is incomplete, but as time goes
on, that hopefully will change

See file:../../doc/BookOfTheRuntime/JIT/JIT%20Design.doc for details on the JIT compiler. See
code:EEStartup#TableOfContents for information on the runtime as a whole.

-------------------------------------------------------------------------------
#Tokens

The tokens in IL stream needs to be resolved to EE handles (CORINFO_CLASS/METHOD/FIELD_HANDLE) that
the runtime operates with. ICorStaticInfo::resolveToken is the method that resolves the found in IL stream
to set of EE handles (CORINFO_RESOLVED_TOKEN). All other APIs take resolved token as input. This design
avoids redundant token resolutions.

The token validation is done as part of token resolution. The JIT is not required to do explicit upfront
token validation.

-------------------------------------------------------------------------------
#ClassConstruction

First of all class construction comes in two flavors precise and 'beforeFieldInit'. In C# you get the former
if you declare an explicit class constructor method and the later if you declaratively initialize static
fields. Precise class construction guarantees that the .cctor is run precisely before the first access to any
method or field of the class. 'beforeFieldInit' semantics guarantees only that the .cctor will be run some
time before the first static field access (note that calling methods (static or instance) or accessing
instance fields does not cause .cctors to be run).

Generics also introduce a similar issue. Code for generic classes might be specialized for a particular set
of type arguments, or it could use helpers to access data that depends on type parameters and thus be shared
across several instantiations of the generic type.

Thus there four cases

    * BeforeFieldInitCCtor - Unshared code. Cctors are only called when static fields are fetched. At the
        time the method that touches the static field is JITed (or fixed up in the case of NGENed code), the
        .cctor is called.
    * BeforeFieldInitCCtor - Shared code. Since the same code is used for multiple classes, the act of JITing
        the code can not be used as a hook. However, it is also the case that since the code is shared, it
        can not wire in a particular address for the static and thus needs to use a helper that looks up the
        correct address based on the thread ID. This helper does the .cctor check, and thus no additional
        cctor logic is needed.
    * PreciseCCtor - Unshared code. Any time a method is JITTed (or fixed up in the case of NGEN), a cctor
        check for the class of the method being JITTed is done. In addition the JIT inserts explicit checks
        before any static field accesses. Instance methods and fields do NOT have hooks because a .ctor
        method must be called before the instance can be created.
    * PreciseCctor - Shared code .cctor checks are placed in the prolog of every .ctor and static method. All
        methods that access static fields have an explicit .cctor check before use. Again instance methods
        don't have hooks because a .ctor would have to be called first.

Technically speaking, however the optimization of avoiding checks on instance methods is flawed. It requires
that a .ctor always precede a call to an instance methods. This break down when

    * A NULL is passed to an instance method.
    * A .ctor does not call its superclasses .ctor. This allows an instance to be created without necessarily
        calling all the .cctors of all the superclasses. A virtual call can then be made to a instance of a
        superclass without necessarily calling the superclass's .cctor.
    * The class is a value class (which exists without a .ctor being called)

Nevertheless, the cost of plugging these holes is considered to high and the benefit is low.

----------------------------------------------------------------------

#ClassConstructionFlags

Thus the JIT's cctor responsibilities require it to check with the EE on every static field access using
initClass and before jitting any method to see if a .cctor check must be placed in the prolog.

    * CORINFO_FLG_BEFOREFIELDINIT indicate the class has beforeFieldInit semantics. The jit does not strictly
        need this information however, it is valuable in optimizing static field fetch helper calls. Helper
        call for classes with BeforeFieldInit semantics can be hoisted before other side effects where
        classes with precise .cctor semantics do not allow this optimization.

Inlining also complicates things. Because the class could have precise semantics it is also required that the
inlining of any constructor or static method must also do the initClass check. The inliner has the option of
inserting any required runtime check or simply not inlining the function.

-------------------------------------------------------------------------------

#StaticFields

The first 4 options are mutually exclusive

    * CORINFO_FLG_HELPER If the field has this set, then the JIT must call getFieldHelper and call the
        returned helper with the object ref (for an instance field) and a fieldDesc. Note that this should be
        able to handle ANY field so to get a JIT up quickly, it has the option of using helper calls for all
        field access (and skip the complexity below). Note that for statics it is assumed that you will
        always ask for the ADDRESS helper and to the fetch in the JIT.

    * CORINFO_FLG_SHARED_HELPER This is currently only used for static fields. If this bit is set it means
        that the field is feched by a helper call that takes a module identifier (see getModuleDomainID) and
        a class identifier (see getClassDomainID) as arguments. The exact helper to call is determined by
        getSharedStaticBaseHelper. The return value is of this function is the base of all statics in the
        module. The offset from getFieldOffset must be added to this value to get the address of the field
        itself. (see also CORINFO_FLG_STATIC_IN_HEAP).


    * CORINFO_FLG_GENERICS_STATIC This is currently only used for static fields (of generic type). This
        function is intended to be called with a Generic handle as a argument (from embedGenericHandle). The
        exact helper to call is determined by getSharedStaticBaseHelper. The returned value is the base of
        all statics in the class. The offset from getFieldOffset must be added to this value to get the
        address of the (see also CORINFO_FLG_STATIC_IN_HEAP).

    * CORINFO_FLG_TLS This indicate that the static field is a Windows style Thread Local Static. (We also
        have managed thread local statics, which work through the HELPER. Support for this is considered
        legacy, and going forward, the EE should

    * <NONE> This is a normal static field. Its address in memory is determined by getFieldInfo. (see
        also CORINFO_FLG_STATIC_IN_HEAP).


This last field can modify any of the cases above

CORINFO_FLG_STATIC_IN_HEAP This is currently only used for static fields of value classes. If the field has
this set then after computing what would normally be the field, what you actually get is a object pointer
(that must be reported to the GC) to a boxed version of the value. Thus the actual field address is computed
by addr = (*addr+sizeof(OBJECTREF))

The other GET helpers take an object fieldDesc and return the value The other SET helpers take an object
fieldDesc and value

    Note that unlike static fields there is no helper to take the address of a field because in general there
    is no address for proxies (LDFLDA is illegal on proxies).

    CORINFO_FLG_EnC This is to support adding new field for edit and continue. This field also indicates that
    a helper is needed to access this field. However this helper is always CORINFO_HELP_GETFIELDADDR, and
    this helper always takes the object and field handle and returns the address of the field. It is the
                            JIT's responsibility to do the fetch or set.

-------------------------------------------------------------------------------

TODO: Talk about initializing strutures before use


*******************************************************************************
*/

#ifndef _COR_INFO_H_
#define _COR_INFO_H_

#include "corhdr.h"

#ifdef FEATURE_INTERPRETER_DIRECT_CALLS
#define CORINFO_VIRTUAL
#define CORINFO_PURE
#define CORINFO_OVERRIDE
#define CORINFO_OVERRIDE_FINAL
#else
#define CORINFO_VIRTUAL virtual
#define CORINFO_PURE = 0
#define CORINFO_OVERRIDE override
#define CORINFO_OVERRIDE_FINAL override final
#endif

#if !defined(_In_)
// Minimum set of SAL annotations so that non Windows builds work
#define _In_
#define _In_reads_(size)
#define _Inout_updates_(size)
#define _Out_
#define _Out_writes_(size)
#define _Outptr_
#define _Outptr_opt_
#define _Outptr_opt_result_maybenull_
#define _Outptr_result_z_
#define _Outptr_result_buffer_(size)
#define _Outptr_opt_result_buffer_(size)
#endif

#include "jiteeversionguid.h"

#ifdef _MSC_VER
typedef long JITINTERFACE_HRESULT;
#else
typedef int JITINTERFACE_HRESULT;
#endif // _MSC_VER

// For System V on the CLR type system number of registers to pass in and return a struct is the same.
// The CLR type system allows only up to 2 eightbytes to be passed in registers. There is no SSEUP classification types.
#define CLR_SYSTEMV_MAX_EIGHTBYTES_COUNT_TO_PASS_IN_REGISTERS   2
#define CLR_SYSTEMV_MAX_EIGHTBYTES_COUNT_TO_RETURN_IN_REGISTERS 2
#define CLR_SYSTEMV_MAX_STRUCT_BYTES_TO_PASS_IN_REGISTERS       16

// System V struct passing
// The Classification types are described in the ABI spec at https://software.intel.com/sites/default/files/article/402129/mpx-linux64-abi.pdf
enum SystemVClassificationType : uint8_t
{
    SystemVClassificationTypeUnknown            = 0,
    SystemVClassificationTypeStruct             = 1,
    SystemVClassificationTypeNoClass            = 2,
    SystemVClassificationTypeMemory             = 3,
    SystemVClassificationTypeInteger            = 4,
    SystemVClassificationTypeIntegerReference   = 5,
    SystemVClassificationTypeIntegerByRef       = 6,
    SystemVClassificationTypeSSE                = 7,
    // SystemVClassificationTypeSSEUp           = Unused, // Not supported by the CLR.
    // SystemVClassificationTypeX87             = Unused, // Not supported by the CLR.
    // SystemVClassificationTypeX87Up           = Unused, // Not supported by the CLR.
    // SystemVClassificationTypeComplexX87      = Unused, // Not supported by the CLR.
};

// Represents classification information for a struct.
struct SYSTEMV_AMD64_CORINFO_STRUCT_REG_PASSING_DESCRIPTOR
{
    SYSTEMV_AMD64_CORINFO_STRUCT_REG_PASSING_DESCRIPTOR()
    {
        Initialize();
    }

    bool                        passedInRegisters; // Whether the struct is passable/passed (this includes struct returning) in registers.
    uint8_t                     eightByteCount;    // Number of eightbytes for this struct.
    SystemVClassificationType   eightByteClassifications[CLR_SYSTEMV_MAX_EIGHTBYTES_COUNT_TO_PASS_IN_REGISTERS]; // The eightbytes type classification.
    uint8_t                     eightByteSizes[CLR_SYSTEMV_MAX_EIGHTBYTES_COUNT_TO_PASS_IN_REGISTERS];           // The size of the eightbytes (an eightbyte could include padding. This represents the no padding size of the eightbyte).
    uint8_t                     eightByteOffsets[CLR_SYSTEMV_MAX_EIGHTBYTES_COUNT_TO_PASS_IN_REGISTERS];         // The start offset of the eightbytes (in bytes).

    // Members

    //------------------------------------------------------------------------
    // CopyFrom: Copies a struct classification into this one.
    //
    // Arguments:
    //    'copyFrom' the struct classification to copy from.
    //
    void CopyFrom(const SYSTEMV_AMD64_CORINFO_STRUCT_REG_PASSING_DESCRIPTOR& copyFrom)
    {
        passedInRegisters = copyFrom.passedInRegisters;
        eightByteCount = copyFrom.eightByteCount;

        for (int i = 0; i < CLR_SYSTEMV_MAX_EIGHTBYTES_COUNT_TO_PASS_IN_REGISTERS; i++)
        {
            eightByteClassifications[i] = copyFrom.eightByteClassifications[i];
            eightByteSizes[i] = copyFrom.eightByteSizes[i];
            eightByteOffsets[i] = copyFrom.eightByteOffsets[i];
        }
    }

    //------------------------------------------------------------------------
    // IsIntegralSlot: Returns whether the eightbyte at slotIndex is of integral type.
    //
    // Arguments:
    //    'slotIndex' the slot number we are determining if it is of integral type.
    //
    // Return value:
    //     returns true if we the eightbyte at index slotIndex is of integral type.
    //

    bool IsIntegralSlot(unsigned slotIndex) const
    {
        return ((eightByteClassifications[slotIndex] == SystemVClassificationTypeInteger) ||
                (eightByteClassifications[slotIndex] == SystemVClassificationTypeIntegerReference) ||
                (eightByteClassifications[slotIndex] == SystemVClassificationTypeIntegerByRef));
    }

    //------------------------------------------------------------------------
    // IsSseSlot: Returns whether the eightbyte at slotIndex is SSE type.
    //
    // Arguments:
    //    'slotIndex' the slot number we are determining if it is of SSE type.
    //
    // Return value:
    //     returns true if we the eightbyte at index slotIndex is of SSE type.
    //
    // Follows the rules of the AMD64 System V ABI specification at https://software.intel.com/sites/default/files/article/402129/mpx-linux64-abi.pdf.
    // Please refer to it for definitions/examples.
    //
    bool IsSseSlot(unsigned slotIndex) const
    {
        return (eightByteClassifications[slotIndex] == SystemVClassificationTypeSSE);
    }

private:
    void Initialize()
    {
        passedInRegisters = false;
        eightByteCount = 0;

        for (int i = 0; i < CLR_SYSTEMV_MAX_EIGHTBYTES_COUNT_TO_PASS_IN_REGISTERS; i++)
        {
            eightByteClassifications[i] = SystemVClassificationTypeUnknown;
            eightByteSizes[i] = 0;
            eightByteOffsets[i] = 0;
        }
    }
};

#include "corinfoinstructionset.h"

// CorInfoHelpFunc defines the set of helpers (accessed via the ICorDynamicInfo::getHelperFtn())
// These helpers can be called by native code which executes in the runtime.
// Compilers can emit calls to these helpers.
//
// The signatures of the helpers are below (see RuntimeHelperArgumentCheck)

enum CorInfoHelpFunc
{
    CORINFO_HELP_UNDEF,         // invalid value. This should never be used

    /* Arithmetic helpers */

    CORINFO_HELP_DIV,           // For the ARM 32-bit integer divide uses a helper call :-(
    CORINFO_HELP_MOD,
    CORINFO_HELP_UDIV,
    CORINFO_HELP_UMOD,

    CORINFO_HELP_LLSH,
    CORINFO_HELP_LRSH,
    CORINFO_HELP_LRSZ,
    CORINFO_HELP_LMUL,
    CORINFO_HELP_LMUL_OVF,
    CORINFO_HELP_ULMUL_OVF,
    CORINFO_HELP_LDIV,
    CORINFO_HELP_LMOD,
    CORINFO_HELP_ULDIV,
    CORINFO_HELP_ULMOD,
    CORINFO_HELP_LNG2FLT,               // Convert a signed int64 to a float
    CORINFO_HELP_LNG2DBL,               // Convert a signed int64 to a double
    CORINFO_HELP_ULNG2FLT,              // Convert a unsigned int64 to a float
    CORINFO_HELP_ULNG2DBL,              // Convert a unsigned int64 to a double
    CORINFO_HELP_DBL2INT_OVF,
    CORINFO_HELP_DBL2LNG,
    CORINFO_HELP_DBL2LNG_OVF,
    CORINFO_HELP_DBL2UINT_OVF,
    CORINFO_HELP_DBL2ULNG,
    CORINFO_HELP_DBL2ULNG_OVF,
    CORINFO_HELP_FLTREM,
    CORINFO_HELP_DBLREM,

    /* Allocating a new object. Always use ICorClassInfo::getNewHelper() to decide
       which is the right helper to use to allocate an object of a given type. */

    CORINFO_HELP_NEWFAST,
    CORINFO_HELP_NEWFAST_MAYBEFROZEN, // allocator for objects that *might* allocate them on a frozen segment
    CORINFO_HELP_NEWSFAST,          // allocator for small, non-finalizer, non-array object
    CORINFO_HELP_NEWSFAST_FINALIZE, // allocator for small, finalizable, non-array object
    CORINFO_HELP_NEWSFAST_ALIGN8,   // allocator for small, non-finalizer, non-array object, 8 byte aligned
    CORINFO_HELP_NEWSFAST_ALIGN8_VC,// allocator for small, value class, 8 byte aligned
    CORINFO_HELP_NEWSFAST_ALIGN8_FINALIZE, // allocator for small, finalizable, non-array object, 8 byte aligned
    CORINFO_HELP_NEW_MDARR,// multi-dim array helper for arrays Rank != 1 (with or without lower bounds - dimensions passed in as unmanaged array)
    CORINFO_HELP_NEW_MDARR_RARE,// rare multi-dim array helper (Rank == 1)
    CORINFO_HELP_NEWARR_1_DIRECT,   // helper for any one dimensional array creation
    CORINFO_HELP_NEWARR_1_MAYBEFROZEN, // allocator for arrays that *might* allocate them on a frozen segment
    CORINFO_HELP_NEWARR_1_PTR,      // optimized 1-D arrays with pointer sized elements
    CORINFO_HELP_NEWARR_1_VC,       // optimized 1-D value class arrays
    CORINFO_HELP_NEWARR_1_ALIGN8,   // like VC, but aligns the array start

    /* Object model */

    CORINFO_HELP_INITCLASS,         // Initialize class if not already initialized
    CORINFO_HELP_INITINSTCLASS,     // Initialize class for instantiated type

    // Use ICorClassInfo::getCastingHelper to determine
    // the right helper to use

    CORINFO_HELP_ISINSTANCEOFINTERFACE, // Optimized helper for interfaces
    CORINFO_HELP_ISINSTANCEOFARRAY,  // Optimized helper for arrays
    CORINFO_HELP_ISINSTANCEOFCLASS, // Optimized helper for classes
    CORINFO_HELP_ISINSTANCEOFANY,   // Slow helper for any type

    CORINFO_HELP_CHKCASTINTERFACE,
    CORINFO_HELP_CHKCASTARRAY,
    CORINFO_HELP_CHKCASTCLASS,
    CORINFO_HELP_CHKCASTANY,
    CORINFO_HELP_CHKCASTCLASS_SPECIAL, // Optimized helper for classes. Assumes that the trivial cases
                                    // has been taken care of by the inlined check

    CORINFO_HELP_ISINSTANCEOF_EXCEPTION,

    CORINFO_HELP_BOX,               // Fast box helper. Only possible exception is OutOfMemory
    CORINFO_HELP_BOX_NULLABLE,      // special form of boxing for Nullable<T>
    CORINFO_HELP_UNBOX,
    CORINFO_HELP_UNBOX_TYPETEST,    // Verify unbox type, throws if incompatible
    CORINFO_HELP_UNBOX_NULLABLE,    // special form of unboxing for Nullable<T>
    CORINFO_HELP_GETREFANY,         // Extract the byref from a TypedReference, checking that it is the expected type

    CORINFO_HELP_ARRADDR_ST,        // assign to element of object array with type-checking
    CORINFO_HELP_LDELEMA_REF,       // does a precise type comparison and returns address

    /* Exceptions */

    CORINFO_HELP_THROW,             // Throw an exception object
    CORINFO_HELP_RETHROW,           // Rethrow the currently active exception
    CORINFO_HELP_THROWEXACT,        // Throw an exception object, preserving stack trace
    CORINFO_HELP_USER_BREAKPOINT,   // For a user program to break to the debugger
    CORINFO_HELP_RNGCHKFAIL,        // array bounds check failed
    CORINFO_HELP_OVERFLOW,          // throw an overflow exception
    CORINFO_HELP_THROWDIVZERO,      // throw a divide by zero exception
    CORINFO_HELP_THROWNULLREF,      // throw a null reference exception

    CORINFO_HELP_VERIFICATION,      // Throw a VerificationException
    CORINFO_HELP_FAIL_FAST,         // Kill the process avoiding any exceptions or stack and data dependencies (use for GuardStack unsafe buffer checks)

    CORINFO_HELP_METHOD_ACCESS_EXCEPTION,//Throw an access exception due to a failed member/class access check.
    CORINFO_HELP_FIELD_ACCESS_EXCEPTION,
    CORINFO_HELP_CLASS_ACCESS_EXCEPTION,

    /* Synchronization */

    CORINFO_HELP_MON_ENTER,
    CORINFO_HELP_MON_EXIT,

    CORINFO_HELP_GETCLASSFROMMETHODPARAM, // Given a generics method handle, returns a class handle
    CORINFO_HELP_GETSYNCFROMCLASSHANDLE,  // Given a generics class handle return the ManagedClassObject that is used to lock a static method

    /* GC support */

    CORINFO_HELP_STOP_FOR_GC,       // Call GC (force a GC)
    CORINFO_HELP_POLL_GC,           // Ask GC if it wants to collect

    CORINFO_HELP_CHECK_OBJ,         // confirm that ECX is a valid object pointer (debugging only)

    /* GC Write barrier support */

    CORINFO_HELP_ASSIGN_REF,        // universal helpers with F_CALL_CONV calling convention
    CORINFO_HELP_CHECKED_ASSIGN_REF,

    CORINFO_HELP_BULK_WRITEBARRIER,

    // Same as CORINFO_HELP_BULK_WRITEBARRIER, but it is the raw worker: it does not split the copy
    // into chunks and does not poll for GC afterwards. The JIT is only allowed to use it when the
    // size is a small compile-time constant, so that the copy cannot starve the GC.
    CORINFO_HELP_BULK_WRITEBARRIER_SMALL,

    /* Accessing fields */

    CORINFO_HELP_GETFIELDADDR,
    CORINFO_HELP_GETSTATICFIELDADDR,
    CORINFO_HELP_GETSTATICFIELDADDR_TLS,        // Helper for PE TLS fields

    // There are a variety of specialized helpers for accessing static fields. The JIT should use
    // ICorClassInfo::getSharedStaticsOrCCtorHelper to determine which helper to use

    // Helpers for regular statics
    CORINFO_HELP_GET_GCSTATIC_BASE,
    CORINFO_HELP_GET_NONGCSTATIC_BASE,
    CORINFO_HELP_GETDYNAMIC_GCSTATIC_BASE,
    CORINFO_HELP_GETDYNAMIC_NONGCSTATIC_BASE,
    CORINFO_HELP_GETPINNED_GCSTATIC_BASE,
    CORINFO_HELP_GETPINNED_NONGCSTATIC_BASE,
    CORINFO_HELP_GET_GCSTATIC_BASE_NOCTOR,
    CORINFO_HELP_GET_NONGCSTATIC_BASE_NOCTOR,
    CORINFO_HELP_GETDYNAMIC_GCSTATIC_BASE_NOCTOR,
    CORINFO_HELP_GETDYNAMIC_NONGCSTATIC_BASE_NOCTOR,
    CORINFO_HELP_GETPINNED_GCSTATIC_BASE_NOCTOR,
    CORINFO_HELP_GETPINNED_NONGCSTATIC_BASE_NOCTOR,

    // Helpers for thread statics
    CORINFO_HELP_GET_GCTHREADSTATIC_BASE,
    CORINFO_HELP_GET_NONGCTHREADSTATIC_BASE,
    CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE,
    CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE,
    CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_OPTIMIZED,
    CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_OPTIMIZED,
    CORINFO_HELP_GET_GCTHREADSTATIC_BASE_NOCTOR,
    CORINFO_HELP_GET_NONGCTHREADSTATIC_BASE_NOCTOR,
    CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_NOCTOR,
    CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR,
    CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED,
    CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED,
    CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED2,
    CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED2_NOJITOPT,
    CORINFO_HELP_GETDIRECTONTHREADLOCALDATA_NONGCTHREADSTATIC_BASE,

    /* Debugger */

    CORINFO_HELP_DBG_IS_JUST_MY_CODE,    // Check if this is "JustMyCode" and needs to be stepped through.

    /* Profiling enter/leave probe addresses */
    CORINFO_HELP_PROF_FCN_ENTER,        // record the entry to a method (caller)
    CORINFO_HELP_PROF_FCN_LEAVE,        // record the completion of current method (caller)
    CORINFO_HELP_PROF_FCN_TAILCALL,     // record the completion of current method through tailcall (caller)

    /* Miscellaneous */

    CORINFO_HELP_TAILCALL,              // Perform a tail call

    CORINFO_HELP_GETCURRENTMANAGEDTHREADID,

    CORINFO_HELP_INIT_PINVOKE_FRAME,   // initialize an inlined PInvoke Frame for the JIT-compiler

    CORINFO_HELP_MEMSET,                // Init block of memory
    CORINFO_HELP_MEMZERO,               // Init block of memory with zeroes
    CORINFO_HELP_MEMCPY,                // Copy block of memory
    CORINFO_HELP_NATIVE_MEMSET,         // Init block of memory using native memset (not safe for pDst being null,
                                        // not safe for unbounded size, does not trigger GC)

    CORINFO_HELP_RUNTIMEHANDLE_METHOD,          // determine a type/field/method handle at run-time
    CORINFO_HELP_RUNTIMEHANDLE_CLASS,           // determine a type/field/method handle at run-time

    CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPE, // Convert from a TypeHandle (native structure pointer) to RuntimeType at run-time
    CORINFO_HELP_METHODDESC_TO_STUBRUNTIMEMETHOD, // Convert from a MethodDesc (native structure pointer) to RuntimeMethodHandle at run-time
    CORINFO_HELP_FIELDDESC_TO_STUBRUNTIMEFIELD, // Convert from a FieldDesc (native structure pointer) to RuntimeFieldHandle at run-time
    CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPEHANDLE, // Convert from a TypeHandle (native structure pointer) to RuntimeTypeHandle at run-time

    CORINFO_HELP_VIRTUAL_FUNC_PTR,      // look up a virtual method at run-time

    // Not a real helpers. Instead of taking handle arguments, these helpers point to a small stub that loads the handle argument and calls the static helper.
    CORINFO_HELP_READYTORUN_NEW,
    CORINFO_HELP_READYTORUN_NEWARR_1,
    CORINFO_HELP_READYTORUN_ISINSTANCEOF,
    CORINFO_HELP_READYTORUN_CHKCAST,
    CORINFO_HELP_READYTORUN_GCSTATIC_BASE,           // static gc field access
    CORINFO_HELP_READYTORUN_NONGCSTATIC_BASE,        // static non gc field access
    CORINFO_HELP_READYTORUN_THREADSTATIC_BASE,
    CORINFO_HELP_READYTORUN_THREADSTATIC_BASE_NOCTOR,
    CORINFO_HELP_READYTORUN_NONGCTHREADSTATIC_BASE,
    CORINFO_HELP_READYTORUN_VIRTUAL_FUNC_PTR,
    CORINFO_HELP_READYTORUN_GENERIC_HANDLE,
    CORINFO_HELP_READYTORUN_DELEGATE_CTOR,
    CORINFO_HELP_READYTORUN_GENERIC_STATIC_BASE,

    CORINFO_HELP_EE_PERSONALITY_ROUTINE,// Not real JIT helper. Used in native images.
    CORINFO_HELP_EE_PERSONALITY_ROUTINE_FILTER_FUNCLET,// Not real JIT helper. Used in native images to detect filter funclets.

    // ASSIGN_REF_EAX - CHECKED_ASSIGN_REF_EBP: NOGC_WRITE_BARRIERS JIT helper calls
    //
    // For unchecked versions EDX is required to point into GC heap.
    //
    // NOTE: these helpers are only used for x86.
    CORINFO_HELP_ASSIGN_REF_EAX,    // EAX holds GC ptr, do a 'mov [EDX], EAX' and inform GC
    CORINFO_HELP_ASSIGN_REF_EBX,    // EBX holds GC ptr, do a 'mov [EDX], EBX' and inform GC
    CORINFO_HELP_ASSIGN_REF_ECX,    // ECX holds GC ptr, do a 'mov [EDX], ECX' and inform GC
    CORINFO_HELP_ASSIGN_REF_ESI,    // ESI holds GC ptr, do a 'mov [EDX], ESI' and inform GC
    CORINFO_HELP_ASSIGN_REF_EDI,    // EDI holds GC ptr, do a 'mov [EDX], EDI' and inform GC
    CORINFO_HELP_ASSIGN_REF_EBP,    // EBP holds GC ptr, do a 'mov [EDX], EBP' and inform GC

    CORINFO_HELP_CHECKED_ASSIGN_REF_EAX,  // These are the same as ASSIGN_REF above ...
    CORINFO_HELP_CHECKED_ASSIGN_REF_EBX,  // ... but also check if EDX points into heap.
    CORINFO_HELP_CHECKED_ASSIGN_REF_ECX,
    CORINFO_HELP_CHECKED_ASSIGN_REF_ESI,
    CORINFO_HELP_CHECKED_ASSIGN_REF_EDI,
    CORINFO_HELP_CHECKED_ASSIGN_REF_EBP,

    CORINFO_HELP_LOOP_CLONE_CHOICE_ADDR, // Return the reference to a counter to decide to take cloned path in debug stress.
    CORINFO_HELP_DEBUG_LOG_LOOP_CLONING, // Print a message that a loop cloning optimization has occurred in debug mode.

    CORINFO_HELP_THROW_ARGUMENTEXCEPTION,           // throw ArgumentException
    CORINFO_HELP_THROW_ARGUMENTOUTOFRANGEEXCEPTION, // throw ArgumentOutOfRangeException
    CORINFO_HELP_THROW_NOT_IMPLEMENTED,             // throw NotImplementedException
    CORINFO_HELP_THROW_PLATFORM_NOT_SUPPORTED,      // throw PlatformNotSupportedException
    CORINFO_HELP_THROW_TYPE_NOT_SUPPORTED,          // throw TypeNotSupportedException
    CORINFO_HELP_THROW_AMBIGUOUS_RESOLUTION_EXCEPTION, // throw AmbiguousResolutionException for failed static virtual method resolution
    CORINFO_HELP_THROW_ENTRYPOINT_NOT_FOUND_EXCEPTION, // throw EntryPointNotFoundException for failed static virtual method resolution

    CORINFO_HELP_JIT_PINVOKE_BEGIN, // Transition to preemptive mode before a P/Invoke, frame is the first argument
    CORINFO_HELP_JIT_PINVOKE_END,   // Transition to cooperative mode after a P/Invoke, frame is the first argument
    CORINFO_HELP_JIT_RESUME_AFTER_CATCH, // Re-permit GC mode transitions before resuming managed code after a catch

    CORINFO_HELP_JIT_REVERSE_PINVOKE_ENTER, // Transition to cooperative mode in reverse P/Invoke prolog, frame is the first argument
    CORINFO_HELP_JIT_REVERSE_PINVOKE_ENTER_TRACK_TRANSITIONS, // Transition to cooperative mode and track transitions in reverse P/Invoke prolog.
    CORINFO_HELP_JIT_REVERSE_PINVOKE_EXIT,  // Transition to preemptive mode in reverse P/Invoke epilog, frame is the first argument
    CORINFO_HELP_JIT_REVERSE_PINVOKE_EXIT_TRACK_TRANSITIONS, // Transition to preemptive mode and track transitions in reverse P/Invoke prolog.

    CORINFO_HELP_GVMLOOKUP_FOR_SLOT,        // Resolve a generic virtual method target from this pointer and dispatch cell
    CORINFO_HELP_INTERFACEDISPATCH_FOR_SLOT,  // Dispatch a non-generic interface method from this pointer and dispatch cell
    CORINFO_HELP_INTERFACELOOKUP_FOR_SLOT_FAST, // Resolve the target while preserving argument registers for the subsequent call
    CORINFO_HELP_INTERFACELOOKUP_FOR_SLOT,  // Resolve a non-generic interface method using the ordinary helper ABI

    CORINFO_HELP_STACK_PROBE,               // Probes each page of the allocated stack frame

    CORINFO_HELP_PATCHPOINT,                // Notify runtime that code has reached a patchpoint
    CORINFO_HELP_PATCHPOINT_FORCED,         // Notify runtime that code has reached a part of the method that needs to transition

    CORINFO_HELP_CLASSPROFILE32,            // Update 32-bit class profile for a call site
    CORINFO_HELP_CLASSPROFILE64,            // Update 64-bit class profile for a call site
    CORINFO_HELP_DELEGATEPROFILE32,         // Update 32-bit method profile for a delegate call site
    CORINFO_HELP_DELEGATEPROFILE64,         // Update 64-bit method profile for a delegate call site
    CORINFO_HELP_VTABLEPROFILE32,           // Update 32-bit method profile for a vtable call site
    CORINFO_HELP_VTABLEPROFILE64,           // Update 64-bit method profile for a vtable call site
    CORINFO_HELP_COUNTPROFILE32,            // Update 32-bit block or edge count profile
    CORINFO_HELP_COUNTPROFILE64,            // Update 64-bit block or edge count profile
    CORINFO_HELP_VALUEPROFILE32,            // Update 32-bit value profile
    CORINFO_HELP_VALUEPROFILE64,            // Update 64-bit value profile

    CORINFO_HELP_VALIDATE_INDIRECT_CALL,    // CFG: Validate function pointer
    CORINFO_HELP_DISPATCH_INDIRECT_CALL,    // CFG: Validate and dispatch to pointer

    // Helpers for runtime async (see System.Runtime.CompilerServices.AsyncHelpers)
    CORINFO_HELP_ALLOC_CONTINUATION,
    CORINFO_HELP_ALLOC_CONTINUATION_METHOD,
    CORINFO_HELP_ALLOC_CONTINUATION_CLASS,

    CORINFO_HELP_WASM_PROF_SAMPLEPOINT,     // WASM only: cooperative EventPipe CPU-sampling samplepoint

    CORINFO_HELP_COUNT,
};

// The enumeration is returned in 'getSig','getType', getArgType methods
enum CorInfoType
{
    CORINFO_TYPE_UNDEF           = 0x0,
    CORINFO_TYPE_VOID            = 0x1,
    CORINFO_TYPE_BOOL            = 0x2,
    CORINFO_TYPE_CHAR            = 0x3,
    CORINFO_TYPE_BYTE            = 0x4,
    CORINFO_TYPE_UBYTE           = 0x5,
    CORINFO_TYPE_SHORT           = 0x6,
    CORINFO_TYPE_USHORT          = 0x7,
    CORINFO_TYPE_INT             = 0x8,
    CORINFO_TYPE_UINT            = 0x9,
    CORINFO_TYPE_LONG            = 0xa,
    CORINFO_TYPE_ULONG           = 0xb,
    CORINFO_TYPE_NATIVEINT       = 0xc,
    CORINFO_TYPE_NATIVEUINT      = 0xd,
    CORINFO_TYPE_FLOAT           = 0xe,
    CORINFO_TYPE_DOUBLE          = 0xf,
    CORINFO_TYPE_PTR             = 0x10,
    CORINFO_TYPE_BYREF           = 0x11,
    CORINFO_TYPE_VALUECLASS      = 0x12,
    CORINFO_TYPE_CLASS           = 0x13,

    CORINFO_TYPE_COUNT,                         // number of jit types
};

// Used by Wasm RyuJIT to represent native WebAssembly types and exchanged via some JIT-EE APIs
enum CorInfoWasmType
{
    CORINFO_WASM_TYPE_VOID = 0x40,
    CORINFO_WASM_TYPE_V128 = 0x7B,
    CORINFO_WASM_TYPE_F64  = 0x7C,
    CORINFO_WASM_TYPE_F32  = 0x7D,
    CORINFO_WASM_TYPE_I64  = 0x7E,
    CORINFO_WASM_TYPE_I32  = 0x7F,
};

enum CorInfoTypeWithMod
{
    CORINFO_TYPE_MASK                     = 0x3F,  // lower 6 bits are type mask
    CORINFO_TYPE_MOD_PINNED               = 0x40,  // can be applied to CLASS, or BYREF to indicate pinned
    CORINFO_TYPE_MOD_COPY_WITH_HELPER     = 0x80,  // can be applied to VALUECLASS to indicate 'needs helper to copy'
    CORINFO_TYPE_MOD_SECRET_STUB_ARGUMENT = 0x100, // can be applied to NATIVEINT to indicate the secret stub argument
};

inline CorInfoType strip(CorInfoTypeWithMod val) {
    return CorInfoType(val & CORINFO_TYPE_MASK);
}

// The enumeration is returned in 'getSig'

enum CorInfoCallConv
{
    // These correspond to CorCallingConvention

    CORINFO_CALLCONV_DEFAULT    = 0x0,
    // Instead of using the below values, use the CorInfoCallConvExtension enum for unmanaged calling conventions.
    // CORINFO_CALLCONV_C          = 0x1,
    // CORINFO_CALLCONV_STDCALL    = 0x2,
    // CORINFO_CALLCONV_THISCALL   = 0x3,
    // CORINFO_CALLCONV_FASTCALL   = 0x4,
    CORINFO_CALLCONV_VARARG     = 0x5,
    CORINFO_CALLCONV_FIELD      = 0x6,
    CORINFO_CALLCONV_LOCAL_SIG  = 0x7,
    CORINFO_CALLCONV_PROPERTY   = 0x8,
    CORINFO_CALLCONV_UNMANAGED  = 0x9,
    CORINFO_CALLCONV_NATIVEVARARG = 0xb,    // used ONLY for IL stub PInvoke vararg calls

    CORINFO_CALLCONV_MASK       = 0x0f,     // Calling convention is bottom 4 bits
    CORINFO_CALLCONV_GENERIC    = 0x10,
    CORINFO_CALLCONV_HASTHIS    = 0x20,
    CORINFO_CALLCONV_EXPLICITTHIS=0x40,
    CORINFO_CALLCONV_PARAMTYPE  = 0x80,     // Passed last. Same as CORINFO_GENERICS_CTXT_FROM_PARAMTYPEARG
    CORINFO_CALLCONV_ASYNCCALL  = 0x100,    // Is this a call with async calling convention?

};

// Represents the calling conventions supported with the extensible calling convention syntax
// as well as the original metadata-encoded calling conventions.
enum class CorInfoCallConvExtension
{
    Managed,
    C,
    Stdcall,
    Thiscall,
    Fastcall,
    // New calling conventions supported with the extensible calling convention encoding go here.
    CMemberFunction,
    StdcallMemberFunction,
    FastcallMemberFunction,
    Swift
};

#ifdef TARGET_X86
inline bool IsCallerPop(CorInfoCallConvExtension callConv)
{
    return callConv == CorInfoCallConvExtension::C || callConv == CorInfoCallConvExtension::CMemberFunction;
}
#endif

// Determines whether or not this calling convention is an instance method calling convention.
inline bool callConvIsInstanceMethodCallConv(CorInfoCallConvExtension callConv)
{
    return callConv == CorInfoCallConvExtension::Thiscall || callConv == CorInfoCallConvExtension::CMemberFunction || callConv == CorInfoCallConvExtension::StdcallMemberFunction || callConv == CorInfoCallConvExtension::FastcallMemberFunction;
}

// These are returned from getMethodOptions
enum CorInfoOptions
{
    CORINFO_OPT_INIT_LOCALS                 = 0x00000010, // zero initialize all variables

    CORINFO_GENERICS_CTXT_FROM_THIS         = 0x00000020, // is this shared generic code that access the generic context from the this pointer?  If so, then if the method has SEH then the 'this' pointer must always be reported and kept alive.
    CORINFO_GENERICS_CTXT_FROM_METHODDESC   = 0x00000040, // is this shared generic code that access the generic context from the ParamTypeArg(that is a MethodDesc)?  If so, then if the method has SEH then the 'ParamTypeArg' must always be reported and kept alive. Same as CORINFO_CALLCONV_PARAMTYPE
    CORINFO_GENERICS_CTXT_FROM_METHODTABLE  = 0x00000080, // is this shared generic code that access the generic context from the ParamTypeArg(that is a MethodTable)?  If so, then if the method has SEH then the 'ParamTypeArg' must always be reported and kept alive. Same as CORINFO_CALLCONV_PARAMTYPE
    CORINFO_GENERICS_CTXT_MASK              = (CORINFO_GENERICS_CTXT_FROM_THIS |
                                               CORINFO_GENERICS_CTXT_FROM_METHODDESC |
                                               CORINFO_GENERICS_CTXT_FROM_METHODTABLE),
    CORINFO_GENERICS_CTXT_KEEP_ALIVE        = 0x00000100, // Keep the generics context alive throughout the method even if there is no explicit use, and report its location to the CLR
    CORINFO_ASYNC_SAVE_CONTEXTS             = 0x00000200, // Runtime async method must save and restore contexts
    CORINFO_ASYNC_VERSION                   = 0x00000400, // This is an async version whose IL belongs to a non-async method
};

//
// what type of code region we are in
//
enum CorInfoRegionKind
{
    CORINFO_REGION_NONE,
    CORINFO_REGION_HOT,
    CORINFO_REGION_COLD,
    CORINFO_REGION_JIT,
};


// these are the attribute flags for fields and methods (getMethodAttribs)
enum CorInfoFlag
{
//  CORINFO_FLG_UNUSED                = 0x00000001,
//  CORINFO_FLG_UNUSED                = 0x00000002,
//  CORINFO_FLG_UNUSED                = 0x00000004,
    CORINFO_FLG_STATIC                = 0x00000008,
    CORINFO_FLG_FINAL                 = 0x00000010,
    CORINFO_FLG_SYNCH                 = 0x00000020,
    CORINFO_FLG_VIRTUAL               = 0x00000040,
//  CORINFO_FLG_UNUSED                = 0x00000080,
//  CORINFO_FLG_UNUSED                = 0x00000100,
    CORINFO_FLG_INTRINSIC_TYPE        = 0x00000200, // This type is marked by [Intrinsic]
    CORINFO_FLG_ABSTRACT              = 0x00000400,

    CORINFO_FLG_EnC                   = 0x00000800, // member was added by Edit'n'Continue

    // These are internal flags that can only be on methods
    CORINFO_FLG_FORCEINLINE           = 0x00010000, // The method should be inlined if possible.
    CORINFO_FLG_SHAREDINST            = 0x00020000, // the code for this method is shared between different generic instantiations (also set on classes/types)
    CORINFO_FLG_DELEGATE_INVOKE       = 0x00040000, // "Delegate
    CORINFO_FLG_PINVOKE               = 0x00080000, // Is a P/Invoke call
//  CORINFO_FLG_UNUSED                = 0x00100000,
    CORINFO_FLG_NOGCCHECK             = 0x00200000, // This method is FCALL that has no GC check.  Don't put alone in loops
    CORINFO_FLG_INTRINSIC             = 0x00400000, // This method MAY have an intrinsic ID
    CORINFO_FLG_CONSTRUCTOR           = 0x00800000, // This method is an instance or type initializer
    CORINFO_FLG_AGGRESSIVE_OPT        = 0x01000000, // The method may contain hot code and should be aggressively optimized if possible
    CORINFO_FLG_DISABLE_TIER0_FOR_LOOPS = 0x02000000, // Indicates that tier 0 JIT should not be used for a method that contains a loop
//  CORINFO_FLG_UNUSED                = 0x04000000,
//  CORINFO_FLG_UNUSED                = 0x08000000,
    CORINFO_FLG_DONT_INLINE           = 0x10000000, // The method should not be inlined
    CORINFO_FLG_DONT_INLINE_CALLER    = 0x20000000, // The method should not be inlined, nor should its callers. It cannot be tail called.
//  CORINFO_FLG_UNUSED                = 0x40000000,

    // These are internal flags that can only be on Classes
    CORINFO_FLG_VALUECLASS            = 0x00010000, // is the class a value class
//  This flag is define din the Methods section, but is also valid on classes.
//  CORINFO_FLG_SHAREDINST            = 0x00020000, // This class is satisfies TypeHandle::IsCanonicalSubtype
    CORINFO_FLG_VAROBJSIZE            = 0x00040000, // the object size varies depending of constructor args
    CORINFO_FLG_ARRAY                 = 0x00080000, // class is an array class (initialized differently)
    CORINFO_FLG_OVERLAPPING_FIELDS    = 0x00100000, // struct or class has fields that overlap (aka union)
    CORINFO_FLG_INTERFACE             = 0x00200000, // it is an interface
    CORINFO_FLG_CONTAINS_GC_PTR       = 0x01000000, // does the class contain a gc ptr ?
    CORINFO_FLG_DELEGATE              = 0x02000000, // is this a subclass of delegate or multicast delegate ?
    CORINFO_FLG_INDEXABLE_FIELDS      = 0x04000000, // struct fields may be accessed via indexing (used for inline arrays)
    CORINFO_FLG_BYREF_LIKE            = 0x08000000, // it is byref-like value type
//  CORINFO_FLG_UNUSED                = 0x10000000,
    CORINFO_FLG_BEFOREFIELDINIT       = 0x20000000, // Additional flexibility for when to run .cctor (see code:#ClassConstructionFlags)
    CORINFO_FLG_GENERIC_TYPE_VARIABLE = 0x40000000, // This is really a handle for a variable type
    CORINFO_FLG_UNSAFE_VALUECLASS     = 0x80000000, // Unsafe (C++'s /GS) value type
};

// Flags computed by a runtime compiler
enum CorInfoMethodRuntimeFlags
{
    CORINFO_FLG_BAD_INLINEE         = 0x00000001, // The method is not suitable for inlining
    // unused                       = 0x00000002, // The method was compiled by the interpreter
    // unused                       = 0x00000004,
    CORINFO_FLG_SWITCHED_TO_MIN_OPT = 0x00000008, // The JIT decided to switch to MinOpt for this method, when it was not requested
    CORINFO_FLG_SWITCHED_TO_OPTIMIZED = 0x00000010, // The JIT decided to switch to tier 1 for this method, when a different tier was requested
};


enum CORINFO_ACCESS_FLAGS
{
    CORINFO_ACCESS_ANY        = 0x0000, // Normal access
    CORINFO_ACCESS_THIS       = 0x0001, // Accessed via the this reference
    CORINFO_ACCESS_PREFER_SLOT_OVER_TEMPORARY_ENTRYPOINT = 0x0002, // Prefer access to a method via slot over using the temporary entrypoint

    CORINFO_ACCESS_NONNULL    = 0x0004, // Instance is guaranteed non-null

    CORINFO_ACCESS_LDFTN      = 0x0010, // Accessed via ldftn
    CORINFO_ACCESS_UNMANAGED_CALLER_MAYBE = 0x0020, // Method might be attributed with UnmanagedCallersOnlyAttribute.

    // Field access flags
    CORINFO_ACCESS_GET        = 0x0100, // Field get (ldfld)
    CORINFO_ACCESS_SET        = 0x0200, // Field set (stfld)
    CORINFO_ACCESS_ADDRESS    = 0x0400, // Field address (ldflda)
    CORINFO_ACCESS_INIT_ARRAY = 0x0800, // Field use for InitializeArray
    // UNUSED                 = 0x4000,
    CORINFO_ACCESS_INLINECHECK= 0x8000, // Return fieldFlags and fieldAccessor only. Used by JIT64 during inlining.
};

// These are the flags set on an CORINFO_EH_CLAUSE
// Keep values in sync with COR_ILEXCEPTION_CLAUSE flags
enum CORINFO_EH_CLAUSE_FLAGS
{
    CORINFO_EH_CLAUSE_NONE      = 0,
    CORINFO_EH_CLAUSE_FILTER    = 0x0001, // If this bit is on, then this EH entry is for a filter
    CORINFO_EH_CLAUSE_FINALLY   = 0x0002, // This clause is a finally clause
    CORINFO_EH_CLAUSE_FAULT     = 0x0004, // This clause is a fault clause
    // UNUSED                   = 0x0008,
    CORINFO_EH_CLAUSE_SAMETRY   = 0x0010, // This clause covers same try block as the previous one
};

// These are used to detect array methods as NamedIntrinsic in JIT importer,
// which otherwise don't have a name.
enum class CorInfoArrayIntrinsic
{
    GET = 0,
    SET = 1,
    ADDRESS = 2,

    ILLEGAL
};

// Can a value be accessed directly from JITed code.
enum InfoAccessType
{
    IAT_VALUE,      // The info value is directly available
    IAT_PVALUE,     // The value needs to be accessed via an         indirection
    IAT_PPVALUE,    // The value needs to be accessed via a double   indirection
    IAT_RELPVALUE   // The value needs to be accessed via a relative indirection
};

enum class CorInfoReloc
{
    NONE,

    // General relocation types
    DIRECT,                                // Direct/absolute pointer sized address
    RELATIVE32,                            // 32-bit relative address from byte following reloc

    // Arm64 relocs
    ARM64_BRANCH26,                        // Arm64: B, BL
    ARM64_PAGEBASE_REL21,                  // ADRP
    ARM64_PAGEOFFSET_12A,                  // ADD/ADDS (immediate) with zero shift, for page offset
    ARM64_PAGEOFFSET_12L,                  // LDR (indexed, unsigned immediate), for page offset
    // Linux arm64
    ARM64_LIN_TLSDESC_ADR_PAGE21,
    ARM64_LIN_TLSDESC_LD64_LO12,
    ARM64_LIN_TLSDESC_ADD_LO12,
    ARM64_LIN_TLSDESC_CALL,
    // Windows arm64
    ARM64_WIN_TLS_SECREL_HIGH12A,          // ADD high 12-bit offset for tls
    ARM64_WIN_TLS_SECREL_LOW12A,           // ADD low 12-bit offset for tls

    // Windows x64
    AMD64_WIN_SECREL,

    // Linux x64
    // GD model
    AMD64_LIN_TLSGD,

    // Arm32 relocs
    ARM32_THUMB_BRANCH24,                  // Thumb2: B, BL
    ARM32_THUMB_MOV32,                     // Thumb2: MOVW/MOVT
    // The identifier for ARM32-specific PC-relative address
    // computation corresponds to the following instruction
    // sequence:
    //  l0: movw rX, #imm_lo  // 4 byte
    //  l4: movt rX, #imm_hi  // 4 byte
    //  l8: add  rX, pc <- after this instruction rX = relocTarget
    //
    // Program counter at l8 is address of l8 + 4
    // Address of relocated movw/movt is l0
    // So, imm should be calculated as the following:
    //  imm = relocTarget - (l8 + 4) = relocTarget - (l0 + 8 + 4) = relocTarget - (l_0 + 12)
    // So, the value of offset correction is 12
    ARM32_THUMB_MOV32_PCREL,               // Thumb2: MOVW/MOVT

    // LoongArch64 relocs
    LOONGARCH64_PC,                        // LoongArch64: pcalau12i+imm12
    LOONGARCH64_JIR,                       // LoongArch64: pcaddu18i+jirl

    // RISCV64 relocs
    RISCV64_CALL_PLT,                      // RiscV64: auipc + jalr
    RISCV64_PCREL_I,                       // RiscV64: auipc + I-type
    RISCV64_PCREL_S,                       // RiscV64: auipc + S-type

    // Wasm relocs
    WASM_FUNCTION_INDEX_LEB,             // Wasm: a function index encoded as a 5-byte varuint32. Used for the immediate argument of a call instruction.
    WASM_TABLE_INDEX_SLEB,               // Wasm: a function table index encoded as a 5-byte varint32. Used to refer to the immediate argument of a
                                           //  i32.const instruction, e.g. taking the address of a function.
    WASM_TABLE_INDEX_I32,                // Wasm: a function table index stored as a 4-byte little-endian uint32 in the data section,
                                           //  e.g. recording a function reference in a JIT-emitted constant pool entry.
    WASM_MEMORY_ADDR_LEB,                // Wasm: a linear memory index encoded as a 5-byte varuint32. Used for the immediate argument of a load or store instruction,
                                           //  e.g. directly loading from or storing to a C++ global.
    WASM_MEMORY_ADDR_SLEB,               // Wasm: a linear memory index encoded as a 5-byte varint32. Used for the immediate argument of a i32.const instruction,
                                           //  e.g. taking the address of a C++ global.
    WASM_MEMORY_ADDR_REL_SLEB,          // Wasm: a relative linear memory index encoded as a 5-byte varint32. Used as the immediate argument of an i32.const instruction,
                                           // e.g. in R2R scenarios as an offset from __image_base
    WASM_TYPE_INDEX_LEB,                 // Wasm: a type index encoded as a 5-byte varuint32, e.g. the type immediate in a call_indirect.
    WASM_GLOBAL_INDEX_LEB,               // Wasm: a global index encoded as a 5-byte varuint32, e.g. the index immediate in a get_global.
    WASM_MEMORY_ADDR_REL_LEB,            // Wasm: a relative linear memory index encoded as a 5-byte varuint32. Used as the immediate argument of a load or store instruction,
                                           // e.g. in R2R scenarios as an offset from __image_base
    WASM_CLR_RESTORE_CONTEXT_EXCEPTION_TAG_LEB, // Wasm: an exception tag index encoded as a 5-byte varuint32. Used to refer to the CoreCLR restore context exception tag.
    WASM_METHOD_RELATIVE_VIRTUAL_IP_I32, // Wasm: the current method's virtual IP relative to the image virtual IP base, stored as a 4-byte uint32.
    WASM_METHOD_FRAME_IDENTITY_SLEB, // Wasm: the current method's runtime-specific shadow-frame identity, encoded as a 5-byte varint32.
    WASM_DEFERRED_CALL, // Wasm: metadata for a deferred direct call; the target is its exact signature handle and the location is its first immediate byte. Does not write bytes.
};

enum CorInfoGCType
{
    TYPE_GC_NONE,   // no embedded objectrefs
    TYPE_GC_REF,    // Is an object ref
    TYPE_GC_BYREF,  // Is an interior pointer - promote it but don't scan it
    TYPE_GC_OTHER   // requires type-specific treatment
};

enum CorInfoClassId
{
    CLASSID_SYSTEM_OBJECT,
    CLASSID_TYPED_BYREF,
    CLASSID_TYPE_HANDLE,
    CLASSID_FIELD_HANDLE,
    CLASSID_METHOD_HANDLE,
    CLASSID_STRING,
    CLASSID_ARGUMENT_HANDLE,
    CLASSID_RUNTIME_TYPE,
    CLASSID_NUMERICS_VECTORT,
};

enum CorInfoInline
{
    INLINE_PASS                     = 0,    // Inlining OK
    INLINE_PREJIT_SUCCESS           = 1,    // Inline check for prejit checking usage succeeded
    INLINE_CHECK_CAN_INLINE_SUCCESS = 2,    // JIT detected it is permitted to try to actually inline
    INLINE_CHECK_CAN_INLINE_VMFAIL  = 3,    // VM specified that inline must fail via the CanInline api

    // failures are negative
    INLINE_FAIL                     = -1,   // Inlining not OK for this case only
    INLINE_NEVER                    = -2,   // This method should never be inlined, regardless of context
};

// If you add more values here, keep it in sync with TailCallTypeMap in ..\vm\ClrEtwAll.man
// and the string enum in CEEInfo::reportTailCallDecision in ..\vm\JITInterface.cpp
enum CorInfoTailCall
{
    TAILCALL_OPTIMIZED      = 0,    // Optimized tail call (epilog + jmp)
    TAILCALL_RECURSIVE      = 1,    // Optimized into a loop (only when a method tail calls itself)
    TAILCALL_HELPER         = 2,    // Helper assisted tail call (call to JIT_TailCall)

    // failures are negative
    TAILCALL_FAIL           = -1,   // Couldn't do a tail call
};

enum CorInfoInitClassResult
{
    CORINFO_INITCLASS_NOT_REQUIRED  = 0x00, // No class initialization required, but the class is not actually initialized yet
                                            // (e.g. we are guaranteed to run the static constructor in method prolog)
    CORINFO_INITCLASS_INITIALIZED   = 0x01, // Class initialized
    CORINFO_INITCLASS_USE_HELPER    = 0x02, // The JIT must insert class initialization helper call.
    CORINFO_INITCLASS_DONT_INLINE   = 0x04, // The JIT should not inline the method requesting the class initialization. The class
                                            // initialization requires helper class now, but will not require initialization
                                            // if the method is compiled standalone. Or the method cannot be inlined due to some
                                            // requirement around class initialization such as shared generics.
};

inline bool dontInline(CorInfoInline val) {
    return(val < 0);
}

// Patchpoint info is passed back and forth across the interface
// but is opaque.

struct PatchpointInfo;

// Cookie types consumed by the code generator (these are opaque values
// not inspected by the code generator):

typedef struct CORINFO_MODULE_STRUCT_*      CORINFO_MODULE_HANDLE;
typedef struct CORINFO_DEPENDENCY_STRUCT_*  CORINFO_DEPENDENCY_HANDLE;
typedef struct CORINFO_CLASS_STRUCT_*       CORINFO_CLASS_HANDLE;
typedef struct CORINFO_METHOD_STRUCT_*      CORINFO_METHOD_HANDLE;
typedef struct CORINFO_FIELD_STRUCT_*       CORINFO_FIELD_HANDLE;
typedef struct CORINFO_OBJECT_STRUCT_*      CORINFO_OBJECT_HANDLE;
typedef struct CORINFO_ARG_LIST_STRUCT_*    CORINFO_ARG_LIST_HANDLE;    // represents a list of argument types
typedef struct CORINFO_JUST_MY_CODE_HANDLE_*CORINFO_JUST_MY_CODE_HANDLE;
typedef struct CORINFO_PROFILING_STRUCT_*   CORINFO_PROFILING_HANDLE;   // a handle guaranteed to be unique per process
typedef struct CORINFO_GENERIC_STRUCT_*     CORINFO_GENERIC_HANDLE;     // a generic handle (could be any of the above)
typedef struct CORINFO_WASM_TYPE_SYMBOL_STRUCT_* CORINFO_WASM_TYPE_SYMBOL_HANDLE; // a handle for WASM type symbols
typedef struct CORINFO_WASM_GLOBAL_SYMBOL_STRUCT_* CORINFO_WASM_GLOBAL_SYMBOL_HANDLE; // a handle for a WASM global symbol

// what is actually passed on the varargs call
typedef struct CORINFO_VarArgInfo *         CORINFO_VARARGS_HANDLE;

// Generic tokens are resolved with respect to a context, which is usually the method
// being compiled. The CORINFO_CONTEXT_HANDLE indicates which exact instantiation
// (or the open instantiation) is being referred to.
typedef struct CORINFO_CONTEXT_STRUCT_*     CORINFO_CONTEXT_HANDLE;

// MethodSignatureInfo is an opaque handle for passing method signature information across the Jit/EE interface
struct MethodSignatureInfo;

typedef struct CORINFO_DEPENDENCY_STRUCT_
{
    CORINFO_MODULE_HANDLE moduleFrom;
    CORINFO_MODULE_HANDLE moduleTo;
} CORINFO_DEPENDENCY;

// Bit-twiddling of contexts assumes word-alignment of method handles and type handles
// If this ever changes, some other encoding will be needed
enum CorInfoContextFlags
{
    CORINFO_CONTEXTFLAGS_METHOD = 0x00, // CORINFO_CONTEXT_HANDLE is really a CORINFO_METHOD_HANDLE
    CORINFO_CONTEXTFLAGS_CLASS  = 0x01, // CORINFO_CONTEXT_HANDLE is really a CORINFO_CLASS_HANDLE
    CORINFO_CONTEXTFLAGS_MASK   = 0x01
};

#define METHOD_BEING_COMPILED_CONTEXT() ((CORINFO_CONTEXT_HANDLE)1)
#define MAKE_CLASSCONTEXT(c)  (CORINFO_CONTEXT_HANDLE((size_t) (c) | CORINFO_CONTEXTFLAGS_CLASS))
#define MAKE_METHODCONTEXT(m) (CORINFO_CONTEXT_HANDLE((size_t) (m) | CORINFO_CONTEXTFLAGS_METHOD))

enum CorInfoSigInfoFlags
{
    CORINFO_SIGFLAG_IS_LOCAL_SIG           = 0x01,
    CORINFO_SIGFLAG_IL_STUB                = 0x02,
    // unused                              = 0x04,
    CORINFO_SIGFLAG_FAT_CALL               = 0x08,
};

struct CORINFO_SIG_INST
{
    unsigned                classInstCount;
    CORINFO_CLASS_HANDLE *  classInst; // (representative, not exact) instantiation for class type variables in signature
    unsigned                methInstCount;
    CORINFO_CLASS_HANDLE *  methInst; // (representative, not exact) instantiation for method type variables in signature
};

struct CORINFO_SIG_INFO
{
    CorInfoCallConv         callConv;
    CORINFO_CLASS_HANDLE    retTypeClass;   // if the return type is a value class, this is its handle (enums are normalized)
    CORINFO_CLASS_HANDLE    retTypeSigClass;// returns the value class as it is in the sig (enums are not converted to primitives)
    CorInfoType             retType : 8;
    unsigned                flags   : 8;    // used by IL stubs code
    unsigned                numArgs : 16;
    struct CORINFO_SIG_INST sigInst;        // information about how type variables are being instantiated in generic code
    CORINFO_ARG_LIST_HANDLE args;
    PCCOR_SIGNATURE         pSig;
    unsigned                cbSig;
    MethodSignatureInfo*    methodSignature;// used in place of pSig and cbSig to reference a method signature object handle
    CORINFO_MODULE_HANDLE   scope;          // passed to getArgClass
    mdToken                 token;

    CorInfoCallConv     getCallConv()       { return CorInfoCallConv((callConv & CORINFO_CALLCONV_MASK)); }
    bool                hasThis()           { return ((callConv & CORINFO_CALLCONV_HASTHIS) != 0); }
    bool                hasExplicitThis()   { return ((callConv & CORINFO_CALLCONV_EXPLICITTHIS) != 0); }
    bool                hasImplicitThis()   { return ((callConv & (CORINFO_CALLCONV_HASTHIS | CORINFO_CALLCONV_EXPLICITTHIS)) == CORINFO_CALLCONV_HASTHIS); }
    unsigned            totalILArgs()       { return (numArgs + (hasImplicitThis() ? 1 : 0)); }
    bool                isVarArg()          { return ((getCallConv() == CORINFO_CALLCONV_VARARG) || (getCallConv() == CORINFO_CALLCONV_NATIVEVARARG)); }
    bool                hasTypeArg()        { return ((callConv & CORINFO_CALLCONV_PARAMTYPE) != 0); }
    bool                isAsyncCall()       { return ((callConv & CORINFO_CALLCONV_ASYNCCALL) != 0); }
};

struct CORINFO_METHOD_INFO
{
    CORINFO_METHOD_HANDLE       ftn;
    CORINFO_MODULE_HANDLE       scope;
    uint8_t *                   ILCode;
    unsigned                    ILCodeSize;
    unsigned                    maxStack;
    unsigned                    EHcount;
    CorInfoOptions              options;
    CorInfoRegionKind           regionKind;
    CORINFO_SIG_INFO            args;
    CORINFO_SIG_INFO            locals;
};

//----------------------------------------------------------------------------
// Looking up handles and addresses.
//
// When the JIT requests a handle, the EE may direct the JIT that it must
// access the handle in a variety of ways.  These are packed as
//    CORINFO_CONST_LOOKUP
// or CORINFO_LOOKUP (contains either a CORINFO_CONST_LOOKUP or a CORINFO_RUNTIME_LOOKUP)
//
// Constant Lookups v. Runtime Lookups (i.e. when will Runtime Lookups be generated?)
// -----------------------------------------------------------------------------------
//
// CORINFO_LOOKUP_KIND is part of the result type of embedGenericHandle,
// getVirtualCallInfo and any other functions that may require a
// runtime lookup when compiling shared generic code.
//
// CORINFO_LOOKUP_KIND indicates whether a particular token in the instruction stream can be:
// (a) Mapped to a handle (type, field or method) at compile-time (!needsRuntimeLookup)
// (b) Must be looked up at run-time, and if so which runtime lookup technique should be used (see below)
//
// If the JIT or EE does not support code sharing for generic code, then
// all CORINFO_LOOKUP results will be "constant lookups", i.e.
// the needsRuntimeLookup of CORINFO_LOOKUP.lookupKind.needsRuntimeLookup
// will be false.
//
// Constant Lookups
// ----------------
//
// Constant Lookups are either:
//     IAT_VALUE: immediate (relocatable) values,
//     IAT_PVALUE: immediate values access via an indirection through an immediate (relocatable) address
//     IAT_RELPVALUE: immediate values access via a relative indirection through an immediate offset
//     IAT_PPVALUE: immediate values access via a double indirection through an immediate (relocatable) address
//
// Runtime Lookups
// ---------------
//
// CORINFO_LOOKUP_KIND is part of the result type of embedGenericHandle,
// getVirtualCallInfo and any other functions that may require a
// runtime lookup when compiling shared generic code.
//
// CORINFO_LOOKUP_KIND indicates whether a particular token in the instruction stream can be:
// (a) Mapped to a handle (type, field or method) at compile-time (!needsRuntimeLookup)
// (b) Must be looked up at run-time using the class dictionary
//     stored in the vtable of the this pointer (needsRuntimeLookup && THISOBJ)
// (c) Must be looked up at run-time using the method dictionary
//     stored in the method descriptor parameter passed to a generic
//     method (needsRuntimeLookup && METHODPARAM)
// (d) Must be looked up at run-time using the class dictionary stored
//     in the vtable parameter passed to a method in a generic
//     struct (needsRuntimeLookup && CLASSPARAM)

struct CORINFO_CONST_LOOKUP
{
    // If the handle is obtained at compile-time, then this handle is the "exact" handle (class, method, or field)
    // Otherwise, it's a representative...
    // If accessType is
    //     IAT_VALUE     --> "handle" stores the real handle or "addr " stores the computed address
    //     IAT_PVALUE    --> "addr" stores a pointer to a location which will hold the real handle
    //     IAT_RELPVALUE --> "addr" stores a relative pointer to a location which will hold the real handle
    //     IAT_PPVALUE   --> "addr" stores a double indirection to a location which will hold the real handle
    InfoAccessType              accessType;
    union
    {
        CORINFO_GENERIC_HANDLE  handle;
        void *                  addr;
    };
};

enum CORINFO_RUNTIME_LOOKUP_KIND
{
    CORINFO_LOOKUP_THISOBJ,
    CORINFO_LOOKUP_METHODPARAM,
    CORINFO_LOOKUP_CLASSPARAM,
    CORINFO_LOOKUP_NOT_SUPPORTED, // Returned for attempts to inline dictionary lookups
};

struct CORINFO_LOOKUP_KIND
{
    bool                        needsRuntimeLookup;
    CORINFO_RUNTIME_LOOKUP_KIND runtimeLookupKind;
} ;


// CORINFO_RUNTIME_LOOKUP indicates the details of the runtime lookup
// operation to be performed.
//
// CORINFO_MAXINDIRECTIONS is the maximum number of
// indirections used by runtime lookups.
// This accounts for up to 2 indirections to get at a dictionary followed by a possible spill slot
//
#define CORINFO_MAXINDIRECTIONS 4
#define CORINFO_USEHELPER ((uint16_t) 0xffff)
#define CORINFO_USENULL ((uint16_t) 0xfffe)
#define CORINFO_NO_SIZE_CHECK ((uint16_t) 0xffff)

struct CORINFO_RUNTIME_LOOKUP
{
    // This is signature you must pass back to the runtime lookup helper
    void*                   signature;

    // Here is the helper to call.
    CorInfoHelpFunc         helper;

    // Number of indirections to get there
    // CORINFO_USEHELPER = don't know how to get it, so use helper function at run-time instead.
    //                     For AOT the entry point of the helper is stored in helperEntryPoint.
    // CORINFO_USENULL = the context should be null because the callee doesn't actually use it
    // 0 = use the this pointer itself (e.g. token is C<!0> inside code in sealed class C)
    //     or method desc itself (e.g. token is method void M::mymeth<!!0>() inside code in M::mymeth)
    // Otherwise, follow each byte-offset stored in the "offsets[]" array (may be negative)
    uint16_t                indirections;

    // If set, test for null and branch to helper if null
    bool                    testForNull;

    uint16_t                sizeOffset;
    size_t                  offsets[CORINFO_MAXINDIRECTIONS];

    // If set, first offset is indirect.
    // 0 means that value stored at first offset (offsets[0]) from pointer is next pointer, to which the next offset
    // (offsets[1]) is added and so on.
    // 1 means that value stored at first offset (offsets[0]) from pointer is offset1, and the next pointer is
    // stored at pointer+offsets[0]+offset1.
    bool                indirectFirstOffset;

    // If set, second offset is indirect.
    // 0 means that value stored at second offset (offsets[1]) from pointer is next pointer, to which the next offset
    // (offsets[2]) is added and so on.
    // 1 means that value stored at second offset (offsets[1]) from pointer is offset2, and the next pointer is
    // stored at pointer+offsets[1]+offset2.
    bool                indirectSecondOffset;

    // Used for the helper call's entry point when indirections ==
    // CORINFO_USEHELPER and this is an AOT compilation
    CORINFO_CONST_LOOKUP helperEntryPoint;
};

// EE-private request for a deferred lookup. The JIT passes both fields back unchanged.
struct CORINFO_DEFERRED_LOOKUP
{
    int32_t kind;
    void*   data;
};

// Result of calling embedGenericHandle
struct CORINFO_LOOKUP
{
    CORINFO_LOOKUP_KIND     lookupKind;

    union
    {
        // EE-private request for a getCallInfo field whose runtime form is deferred.
        CORINFO_DEFERRED_LOOKUP deferredLookup;

        // Valid for a prepared runtime lookup.
        CORINFO_RUNTIME_LOOKUP  runtimeLookup;

        // If the handle is obtained at compile-time, then this handle is the "exact" handle (class, method, or field)
        // Otherwise, it's a representative...  If accessType is
        //     IAT_VALUE --> "handle" stores the real handle or "addr " stores the computed address
        //     IAT_PVALUE --> "addr" stores a pointer to a location which will hold the real handle
        //     IAT_RELPVALUE --> "addr" stores a relative pointer to a location which will hold the real handle
        //     IAT_PPVALUE --> "addr" stores a double indirection to a location which will hold the real handle
        CORINFO_CONST_LOOKUP    constLookup;
    };
};

enum CorInfoGenericHandleType
{
    CORINFO_HANDLETYPE_UNKNOWN,
    CORINFO_HANDLETYPE_CLASS,
    CORINFO_HANDLETYPE_METHOD,
    CORINFO_HANDLETYPE_FIELD
};

//----------------------------------------------------------------------------
// Embedding type, method and field handles (for "ldtoken" or to pass back to helpers)

// Result of calling embedGenericHandle
struct CORINFO_GENERICHANDLE_RESULT
{
    CORINFO_LOOKUP          lookup;

    // compileTimeHandle is guaranteed to be either NULL or a handle that is usable during compile time.
    // It must not be embedded in the code because it might not be valid at run-time.
    CORINFO_GENERIC_HANDLE  compileTimeHandle;

    // Type of the result
    CorInfoGenericHandleType handleType;
};

#define CORINFO_ACCESS_ALLOWED_MAX_ARGS 4

enum CorInfoAccessAllowedHelperArgType
{
    CORINFO_HELPER_ARG_TYPE_Invalid = 0,
    CORINFO_HELPER_ARG_TYPE_Field   = 1,
    CORINFO_HELPER_ARG_TYPE_Method  = 2,
    CORINFO_HELPER_ARG_TYPE_Class   = 3,
    CORINFO_HELPER_ARG_TYPE_Module  = 4,
    CORINFO_HELPER_ARG_TYPE_Const   = 5,
};
struct CORINFO_HELPER_ARG
{
    union
    {
        CORINFO_FIELD_HANDLE fieldHandle;
        CORINFO_METHOD_HANDLE methodHandle;
        CORINFO_CLASS_HANDLE classHandle;
        CORINFO_MODULE_HANDLE moduleHandle;
        size_t constant;
    };
    CorInfoAccessAllowedHelperArgType argType;

    void Set(CORINFO_METHOD_HANDLE handle)
    {
        argType = CORINFO_HELPER_ARG_TYPE_Method;
        methodHandle = handle;
    }

    void Set(CORINFO_FIELD_HANDLE handle)
    {
        argType = CORINFO_HELPER_ARG_TYPE_Field;
        fieldHandle = handle;
    }

    void Set(CORINFO_CLASS_HANDLE handle)
    {
        argType = CORINFO_HELPER_ARG_TYPE_Class;
        classHandle = handle;
    }

    void Set(size_t value)
    {
        argType = CORINFO_HELPER_ARG_TYPE_Const;
        constant = value;
    }
};

struct CORINFO_HELPER_DESC
{
    CorInfoHelpFunc helperNum;
    unsigned numArgs;
    CORINFO_HELPER_ARG args[CORINFO_ACCESS_ALLOWED_MAX_ARGS];
};

//----------------------------------------------------------------------------
// getCallInfo and CORINFO_CALL_INFO: The EE instructs the JIT about how to make a call
//
// callKind
// --------
//
// CORINFO_CALL :
//   Indicates that the JIT can use getFunctionEntryPoint to make a call,
//   i.e. there is nothing abnormal about the call.  The JITs know what to do if they get this.
//   Except in the case of constraint calls (see below), [targetMethodHandle] will hold
//   the CORINFO_METHOD_HANDLE that a call to findMethod would
//   have returned.
//   This flag may be combined with nullInstanceCheck=TRUE for uses of callvirt on methods that can
//   be resolved at compile-time (non-virtual, final or sealed).
//
// CORINFO_CALL_CODE_POINTER (shared generic code only) :
//   Indicates that the JIT should do an indirect call to the entrypoint given by address, which may be specified
//   as a runtime lookup by CORINFO_CALL_INFO::codePointerLookup.
//   [targetMethodHandle] will not hold a valid value.
//   This flag may be combined with nullInstanceCheck=TRUE for uses of callvirt on methods whose target method can
//   be resolved at compile-time but whose instantiation can be resolved only through runtime lookup.
//
// CORINFO_VIRTUALCALL_STUB (interface calls) :
//   Indicates that the EE supports "stub dispatch" and request the JIT to make a
//   "stub dispatch" call (an indirect call through CORINFO_CALL_INFO::stubLookup,
//   similar to CORINFO_CALL_CODE_POINTER).
//   "Stub dispatch" is a specialized calling sequence (that may require use of NOPs)
//   which allow the runtime to determine the call-site after the call has been dispatched.
//   If the call is too complex for the JIT (e.g. because
//   fetching the dispatch stub requires a runtime lookup, i.e. lookupKind.needsRuntimeLookup
//   is set) then the JIT is allowed to implement the call as if it were CORINFO_VIRTUALCALL_LDVIRTFTN
//   [targetMethodHandle] will hold the CORINFO_METHOD_HANDLE that a call to findMethod would
//   have returned.
//   This flag is always accompanied by nullInstanceCheck=TRUE.
//
// CORINFO_VIRTUALCALL_LDVIRTFTN (virtual generic methods) :
//   Indicates that the EE provides no way to implement the call directly and
//   that the JIT should use a LDVIRTFTN sequence (as implemented by CORINFO_HELP_VIRTUAL_FUNC_PTR)
//   followed by an indirect call.
//   [targetMethodHandle] will hold the CORINFO_METHOD_HANDLE that a call to findMethod would
//   have returned.
//   This flag is always accompanied by nullInstanceCheck=TRUE though typically the null check will
//   be implicit in the access through the instance pointer.
//
//  CORINFO_VIRTUALCALL_VTABLE (regular virtual methods) :
//   Indicates that the EE supports vtable dispatch and that the JIT should use getVTableOffset etc.
//   to implement the call.
//   [targetMethodHandle] will hold the CORINFO_METHOD_HANDLE that a call to findMethod would
//   have returned.
//   This flag is always accompanied by nullInstanceCheck=TRUE though typically the null check will
//   be implicit in the access through the instance pointer.
//
// thisTransform and constraint calls
// ----------------------------------
//
// For everything besides "constrained." calls "thisTransform" is set to
// CORINFO_NO_THIS_TRANSFORM.
//
// For "constrained." calls the EE attempts to resolve the call at compile
// time to a more specific method, or (shared generic code only) to a runtime lookup
// for a code pointer for the more specific method.
//
// In order to permit this, the "this" pointer supplied for a "constrained." call
// is a byref to an arbitrary type (see the IL spec). The "thisTransform" field
// will indicate how the JIT must transform the "this" pointer in order
// to be able to call the resolved method:
//
//  CORINFO_NO_THIS_TRANSFORM --> Leave it as a byref to an unboxed value type
//  CORINFO_BOX_THIS          --> Box it to produce an object
//  CORINFO_DEREF_THIS        --> Deref the byref to get an object reference
//
// In addition, the "kind" field will be set as follows for constraint calls:
//
//    CORINFO_CALL              --> the call was resolved at compile time, and
//                                  can be compiled like a normal call.
//    CORINFO_CALL_CODE_POINTER --> the call was resolved, but the target address will be
//                                  computed at runtime.  Only returned for shared generic code.
//    CORINFO_VIRTUALCALL_STUB,
//    CORINFO_VIRTUALCALL_LDVIRTFTN,
//    CORINFO_VIRTUALCALL_VTABLE   --> usual values indicating that a virtual call must be made

enum CORINFO_CALL_KIND
{
    CORINFO_CALL,
    CORINFO_CALL_CODE_POINTER,
    CORINFO_VIRTUALCALL_STUB,
    CORINFO_VIRTUALCALL_LDVIRTFTN,
    CORINFO_VIRTUALCALL_VTABLE
};

// Indicates that the CORINFO_VIRTUALCALL_VTABLE lookup needn't do a chunk indirection
#define CORINFO_VIRTUALCALL_NO_CHUNK 0xFFFFFFFF

enum CORINFO_THIS_TRANSFORM
{
    CORINFO_NO_THIS_TRANSFORM,
    CORINFO_BOX_THIS,
    CORINFO_DEREF_THIS
};

enum CORINFO_CALLINFO_FLAGS
{
    CORINFO_CALLINFO_NONE           = 0x0000,
    CORINFO_CALLINFO_ALLOWINSTPARAM = 0x0001,   // Can the compiler generate code to pass an instantiation parameters? Simple compilers should not use this flag
    CORINFO_CALLINFO_CALLVIRT       = 0x0002,   // Is it a virtual call?
    // UNUSED                       = 0x0004,
    CORINFO_CALLINFO_DISALLOW_STUB  = 0x0008,   // Do not use a stub for this call, even if it is a virtual call.
    CORINFO_CALLINFO_SECURITYCHECKS = 0x0010,   // Perform security checks.
    CORINFO_CALLINFO_LDFTN          = 0x0020,   // Resolving target of LDFTN
    // UNUSED                       = 0x0040,
};

enum CorInfoIsAccessAllowedResult
{
    CORINFO_ACCESS_ALLOWED = 0,           // Call allowed
    CORINFO_ACCESS_ILLEGAL = 1,           // Call not allowed
};


// This enum is used for JIT to tell EE where this token comes from.
// E.g. Depending on different opcodes, we might allow/disallow certain types of tokens or
// return different types of handles (e.g. boxed vs. regular entrypoints)
enum CorInfoTokenKind
{
    CORINFO_TOKENKIND_Class     = 0x01,
    CORINFO_TOKENKIND_Method    = 0x02,
    CORINFO_TOKENKIND_Field     = 0x04,
    CORINFO_TOKENKIND_Mask      = 0x07,

    // token comes from CEE_LDTOKEN
    CORINFO_TOKENKIND_Ldtoken   = 0x10 | CORINFO_TOKENKIND_Class | CORINFO_TOKENKIND_Method | CORINFO_TOKENKIND_Field,

    // token comes from CEE_CASTCLASS or CEE_ISINST
    CORINFO_TOKENKIND_Casting   = 0x20 | CORINFO_TOKENKIND_Class,

    // token comes from CEE_NEWARR
    CORINFO_TOKENKIND_Newarr    = 0x40 | CORINFO_TOKENKIND_Class,

    // token comes from CEE_BOX
    CORINFO_TOKENKIND_Box       = 0x80 | CORINFO_TOKENKIND_Class,

    // token comes from CEE_CONSTRAINED
    CORINFO_TOKENKIND_Constrained = 0x100 | CORINFO_TOKENKIND_Class,

    // token comes from CEE_NEWOBJ
    CORINFO_TOKENKIND_NewObj    = 0x200 | CORINFO_TOKENKIND_Method,

    // token comes from CEE_LDVIRTFTN
    CORINFO_TOKENKIND_Ldvirtftn = 0x400 | CORINFO_TOKENKIND_Method,

    // token comes from devirtualizing a method
    CORINFO_TOKENKIND_DevirtualizedMethod = 0x800 | CORINFO_TOKENKIND_Method,

    // A resolved method template with its owner and MethodSpec expressed in the root context.
    CORINFO_TOKENKIND_MethodExpression = 0x10000 | CORINFO_TOKENKIND_Method,
    CORINFO_TOKENKIND_MethodEntryExpression = 0x20000 | CORINFO_TOKENKIND_Method,
    CORINFO_TOKENKIND_DispatchStubExpression = 0x40000 | CORINFO_TOKENKIND_Method,

    // Signature-only query to embedGenericHandle in the root method context.
    CORINFO_TOKENKIND_TypeExpression = 0x4000 | CORINFO_TOKENKIND_Class,

    // Resolve a TypeDef/TypeRef for use as a named type in a root TypeExpression.
    // A null hClass means the root dictionary cannot safely retain this definition.
    CORINFO_TOKENKIND_TypeExpressionDefinition = 0x8000 | CORINFO_TOKENKIND_Class,

    // token comes from runtime async awaiting pattern
    CORINFO_TOKENKIND_Await = 0x2000 | CORINFO_TOKENKIND_Method,
};

struct CORINFO_RESOLVED_TOKEN
{
    //
    // [In] arguments of resolveToken
    //
    CORINFO_CONTEXT_HANDLE  tokenContext;       //Context for resolution of generic arguments
    CORINFO_MODULE_HANDLE   tokenScope;
    mdToken                 token;              //The source token
    CorInfoTokenKind        tokenType;

    //
    // [Out] arguments of resolveToken.
    // - Type handle is always non-NULL.
    // - At most one of method and field handles is non-NULL (according to the token type).
    // - Method handle is an instantiating stub only for generic methods. Type handle
    //   is required to provide the full context for methods in generic types.
    //
    CORINFO_CLASS_HANDLE    hClass;
    CORINFO_METHOD_HANDLE   hMethod;
    CORINFO_FIELD_HANDLE    hField;

    //
    // [Out] TypeSpec and MethodSpec signatures for generics. NULL otherwise.
    //
    PCCOR_SIGNATURE         pTypeSpec;
    uint32_t                cbTypeSpec;
    PCCOR_SIGNATURE         pMethodSpec;
    uint32_t                cbMethodSpec;
};

struct CORINFO_CALL_INFO
{
    CORINFO_METHOD_HANDLE   hMethod;            //target method handle
    unsigned                methodFlags;        //flags for the target method

    unsigned                classFlags;         //flags for CORINFO_RESOLVED_TOKEN::hClass

    CORINFO_SIG_INFO        sig;

    //If set to:
    //  - CORINFO_ACCESS_ALLOWED - The access is allowed.
    //  - CORINFO_ACCESS_ILLEGAL - This access cannot be allowed (i.e. it is public calling private).  The
    //      JIT may either insert the callsiteCalloutHelper into the code (as per a verification error) or
    //      call throwExceptionFromHelper on the callsiteCalloutHelper.  In this case callsiteCalloutHelper
    //      is guaranteed not to return.
    CorInfoIsAccessAllowedResult accessAllowed;
    CORINFO_HELPER_DESC     callsiteCalloutHelper;

    // See above section on constraintCalls to understand when these are set to unusual values.
    CORINFO_THIS_TRANSFORM  thisTransform;

    CORINFO_CALL_KIND       kind;
    bool                    nullInstanceCheck;

    // Context for inlining and hidden arg
    CORINFO_CONTEXT_HANDLE  contextHandle;
    bool                    exactContextNeedsRuntimeLookup; // Set if contextHandle is approx handle. Runtime lookup is required to get the exact handle.
    // The token can supply argument bindings for inlining. An override supplies its
    // own declaring type. For a forwardable direct call that takes a hidden argument,
    // the context handle's tag tells the JIT which argument the callee consumes, a
    // method dictionary or its declaring type. A direct instance call can also
    // qualify through its receiver alone.
    bool canForwardTypeArguments;
    // The root dictionary can retain the method template for a composed context, callable entry or dispatch stub.
    bool canForwardMethodContext;

    // If kind.CORINFO_VIRTUALCALL_STUB then stubLookup will be set.
    // For CORINFO_CALL_CODE_POINTER or a CORINFO_VIRTUALCALL_LDVIRTFTN using a dispatch cell,
    // codePointerLookup describes the target lookup.
    // Pass runtime entry-point and dispatch-cell lookups to prepareCallLookup before materialization.
    union
    {
        CORINFO_LOOKUP      stubLookup;

        CORINFO_LOOKUP      codePointerLookup;
    };

    // Lookup for the hidden instantiation argument when sig.hasTypeArg().
    // If needsRuntimeLookup is set, this contains an EE-private deferredLookup.
    // Pass it to prepareCallLookup before using it. Otherwise constLookup is ready to use.
    CORINFO_LOOKUP          instParamLookup;
};

enum CORINFO_DEVIRTUALIZATION_DETAIL
{
    CORINFO_DEVIRTUALIZATION_UNKNOWN,                              // no details available
    CORINFO_DEVIRTUALIZATION_SUCCESS,                              // devirtualization was successful
    CORINFO_DEVIRTUALIZATION_FAILED_CANON,                         // object class or method was canonical
    CORINFO_DEVIRTUALIZATION_FAILED_COM,                           // object class was com
    CORINFO_DEVIRTUALIZATION_FAILED_CAST,                          // object class could not be cast to interface class
    CORINFO_DEVIRTUALIZATION_FAILED_LOOKUP,                        // interface method could not be found
    CORINFO_DEVIRTUALIZATION_FAILED_DIM,                           // interface method was default interface method
    CORINFO_DEVIRTUALIZATION_FAILED_SUBCLASS,                      // object not subclass of base class
    CORINFO_DEVIRTUALIZATION_FAILED_SLOT,                          // virtual method installed via explicit override
    CORINFO_DEVIRTUALIZATION_FAILED_BUBBLE,                        // devirtualization crossed version bubble
    CORINFO_DEVIRTUALIZATION_MULTIPLE_IMPL,                        // object has multiple implementations of interface class
    CORINFO_DEVIRTUALIZATION_FAILED_BUBBLE_CLASS_DECL,             // decl method is defined on class and decl method not in version bubble, and decl method not in closest to version bubble
    CORINFO_DEVIRTUALIZATION_FAILED_BUBBLE_INTERFACE_DECL,         // decl method is defined on interface and not in version bubble, and implementation type not entirely defined in bubble
    CORINFO_DEVIRTUALIZATION_FAILED_BUBBLE_IMPL,                   // object class not defined within version bubble
    CORINFO_DEVIRTUALIZATION_FAILED_BUBBLE_IMPL_NOT_REFERENCEABLE, // object class cannot be referenced from R2R code due to missing tokens
    CORINFO_DEVIRTUALIZATION_FAILED_DUPLICATE_INTERFACE,           // crossgen2 virtual method algorithm and runtime algorithm differ in the presence of duplicate interface implementations
    CORINFO_DEVIRTUALIZATION_FAILED_DECL_NOT_REPRESENTABLE,        // Decl method cannot be represented in R2R image
    CORINFO_DEVIRTUALIZATION_FAILED_TYPE_EQUIVALENCE,              // Support for type equivalence in devirtualization is not yet implemented in crossgen2
    CORINFO_DEVIRTUALIZATION_COUNT,                                // sentinel for maximum value
};

// A devirtualized entry either supplies its lookup directly or supplies the token
// to embed if the JIT accepts the entry and needs its method dictionary.
struct CORINFO_DEVIRTUALIZATION_LOOKUP
{
    CORINFO_LOOKUP lookup;
    bool           fromEntryToken;
};

struct CORINFO_DEVIRTUALIZATION_INFO
{
    //
    // [In] arguments of resolveVirtualMethod
    //
    CORINFO_METHOD_HANDLE       virtualMethod;
    CORINFO_CLASS_HANDLE        objClass;
    CORINFO_CONTEXT_HANDLE      context;
    CORINFO_RESOLVED_TOKEN     *pResolvedTokenVirtualMethod;

    //
    // [Out] results of resolveVirtualMethod.
    // - devirtualizedMethod is set to MethodDesc of devirt'ed method iff we were able to devirtualize.
    //      invariant is `resolveVirtualMethod(...) == (devirtualizedMethod != nullptr)`.
    // - tokenLookupContext is set to the wrapped context handle to use for token lookups and the instantiation
    //   parameter after devirtualization.
    // - details on the computation done by the jit host
    // - resolvedTokenDevirtualizedMethod is used as the parameter to getCallInfo when targeting an R2R image.
    // - resolvedTokenDevirtualizedUnboxedMethod is set when devirtualizedMethod is an unboxing stub. Its hMethod
    //   is the unboxed entry point, and the resolved token is used as the parameter to getCallInfo when targeting
    //   an R2R image.
    // - instParamLookup contains all the information necessary to pass the instantiation parameter for
    //   the devirtualized method or its unboxed entry point.
    //   A runtime lookup belongs to the entry whose resolved token is published, the unboxed body
    //   when resolvedTokenDevirtualizedUnboxedMethod is set and the devirtualized method otherwise.
    //   Offering a deferred lookup commits the EE to completing it through embedGenericHandle on
    //   that token for any caller sharing the queried context. The JIT accepts or declines the
    //   entry without further queries and may request the lookup only if the argument survives
    //   inlining. Declining the entry abandons the lookup.
    //
    CORINFO_METHOD_HANDLE           devirtualizedMethod;
    CORINFO_CONTEXT_HANDLE          tokenLookupContext;
    CORINFO_DEVIRTUALIZATION_DETAIL detail;
    CORINFO_RESOLVED_TOKEN          resolvedTokenDevirtualizedMethod;
    CORINFO_RESOLVED_TOKEN          resolvedTokenDevirtualizedUnboxedMethod;
    CORINFO_DEVIRTUALIZATION_LOOKUP instParamLookup;
};

//----------------------------------------------------------------------------
// getFieldInfo and CORINFO_FIELD_INFO: The EE instructs the JIT about how to access a field

enum CORINFO_FIELD_ACCESSOR
{
    CORINFO_FIELD_INSTANCE,                 // regular instance field at given offset from this-ptr
    CORINFO_FIELD_INSTANCE_WITH_BASE,       // instance field with base offset (used by Ready-to-Run)
    CORINFO_FIELD_INSTANCE_HELPER,          // instance field accessed using helper (arguments are this, FieldDesc * and the value)
    CORINFO_FIELD_INSTANCE_ADDR_HELPER,     // instance field accessed using address-of helper (arguments are this and FieldDesc *)

    CORINFO_FIELD_STATIC_ADDRESS,           // field at given address
    CORINFO_FIELD_STATIC_RVA_ADDRESS,       // RVA field at given address
    CORINFO_FIELD_STATIC_SHARED_STATIC_HELPER, // static field accessed using the "shared static" helper (arguments are ModuleID + ClassID)
    CORINFO_FIELD_STATIC_GENERICS_STATIC_HELPER, // static field access using the "generic static" helper (argument is MethodTable *)
    CORINFO_FIELD_STATIC_ADDR_HELPER,       // static field accessed using address-of helper (argument is FieldDesc *)
    CORINFO_FIELD_STATIC_TLS,               // unmanaged TLS access
    CORINFO_FIELD_STATIC_TLS_MANAGED,       // managed TLS access
    CORINFO_FIELD_STATIC_READYTORUN_HELPER, // static field access using a runtime lookup helper
    CORINFO_FIELD_STATIC_RELOCATABLE,       // static field access using relocation (used in AOT)
    CORINFO_FIELD_INTRINSIC_ZERO,           // intrinsic zero (IntPtr.Zero, UIntPtr.Zero)
    CORINFO_FIELD_INTRINSIC_EMPTY_STRING,   // intrinsic emptry string (String.Empty)
    CORINFO_FIELD_INTRINSIC_ISLITTLEENDIAN, // intrinsic BitConverter.IsLittleEndian
};

// Set of flags returned in CORINFO_FIELD_INFO::fieldFlags
enum CORINFO_FIELD_FLAGS
{
    CORINFO_FLG_FIELD_STATIC                    = 0x00000001,
    CORINFO_FLG_FIELD_UNMANAGED                 = 0x00000002, // RVA field
    CORINFO_FLG_FIELD_FINAL                     = 0x00000004,
    CORINFO_FLG_FIELD_STATIC_IN_HEAP            = 0x00000008, // See code:#StaticFields. This static field is in the GC heap as a boxed object
    CORINFO_FLG_FIELD_INITCLASS                 = 0x00000020, // initClass has to be called before accessing the field
};

struct CORINFO_FIELD_INFO
{
    CORINFO_FIELD_ACCESSOR  fieldAccessor;
    unsigned                fieldFlags;

    // Helper to use if the field access requires it
    CorInfoHelpFunc         helper;

    // Field offset if there is one
    uint32_t                offset;

    CorInfoType             fieldType;
    CORINFO_CLASS_HANDLE    structType; //possibly null

    //See CORINFO_CALL_INFO.accessAllowed
    CorInfoIsAccessAllowedResult accessAllowed;
    CORINFO_HELPER_DESC     accessCalloutHelper;

    CORINFO_CONST_LOOKUP    fieldLookup;        // Used by Ready-to-Run
};

//----------------------------------------------------------------------------
// getThreadLocalStaticBlocksInfo and CORINFO_THREAD_STATIC_BLOCKS_INFO: The EE instructs the JIT about how to access a thread local field

struct CORINFO_THREAD_STATIC_BLOCKS_INFO
{
    CORINFO_CONST_LOOKUP tlsIndex;              // windows specific
    void* tlsGetAddrFtnPtr;                     // linux/x64 specific - address of __tls_get_addr() function
    void* tlsIndexObject;                       // linux/x64 specific - address of tls_index object
    void* threadVarsSection;                    // osx x64/arm64 specific - address of __thread_vars section of `t_ThreadStatics`
    uint32_t offsetOfThreadLocalStoragePointer; // windows specific
    uint32_t offsetOfMaxThreadStaticBlocks;
    uint32_t offsetOfThreadStaticBlocks;
    uint32_t offsetOfBaseOfThreadLocalData;
};

//----------------------------------------------------------------------------
// getThreadLocalStaticInfo_NativeAOT and CORINFO_THREAD_STATIC_INFO_NATIVEAOT: The EE instructs the JIT about how to access a thread local field

struct CORINFO_THREAD_STATIC_INFO_NATIVEAOT
{
    uint32_t offsetOfThreadLocalStoragePointer;
    CORINFO_CONST_LOOKUP tlsRootObject;
    CORINFO_CONST_LOOKUP tlsIndexObject;
    CORINFO_CONST_LOOKUP threadStaticBaseSlow;
    CORINFO_CONST_LOOKUP tlsGetAddrFtnPtr;
};

//----------------------------------------------------------------------------
// Exception handling

struct CORINFO_EH_CLAUSE
{
    CORINFO_EH_CLAUSE_FLAGS     Flags;
    uint32_t                    TryOffset;
    uint32_t                    TryLength;
    uint32_t                    HandlerOffset;
    uint32_t                    HandlerLength;
    union
    {
        uint32_t                ClassToken;       // use for type-based exception handlers
        uint32_t                FilterOffset;     // use for filter-based exception handlers (COR_ILEXCEPTION_FILTER is set)
    };
};

enum CorInfoArch
{
    CORINFO_ARCH_X86,
    CORINFO_ARCH_X64,
    CORINFO_ARCH_ARM,
    CORINFO_ARCH_ARM64,
    CORINFO_ARCH_LOONGARCH64,
    CORINFO_ARCH_RISCV64,
    CORINFO_ARCH_WASM32,
};

enum CORINFO_OS
{
    CORINFO_WINNT,
    CORINFO_UNIX,
    CORINFO_APPLE,
};

enum CORINFO_RUNTIME_ABI
{
    CORINFO_CORECLR_ABI = 0x200,
    CORINFO_NATIVEAOT_ABI = 0x300,
};

// For some highly optimized paths, the JIT must generate code that directly
// manipulates internal EE data structures. The getEEInfo() helper returns
// this structure containing the needed offsets and values.
struct CORINFO_EE_INFO
{
    // Information about the InlinedCallFrame structure layout
    struct InlinedCallFrameInfo
    {
        // Size of the Frame structure
        unsigned    size;

        // Size of the Frame structure when it also contains the secret stub arg
        unsigned    sizeWithSecretStubArg;

        unsigned    offsetOfFrameLink;
        unsigned    offsetOfCallSiteSP;
        unsigned    offsetOfCalleeSavedFP;
        unsigned    offsetOfCallTarget;
        unsigned    offsetOfReturnAddress;
        unsigned    offsetOfSecretStubArg;
        // This offset is used only for ARM
        unsigned    offsetOfSPAfterProlog;
    }
    inlinedCallFrameInfo;

    // Offsets into the Thread structure
    unsigned    offsetOfThreadFrame;            // offset of the current Frame
    unsigned    offsetOfGCState;                // offset of the preemptive/cooperative state of the Thread

    // Delegate offsets
    unsigned    offsetOfDelegateInstance;
    unsigned    offsetOfDelegateFirstTarget;

    // Reverse PInvoke offsets
    unsigned    sizeOfReversePInvokeFrame;

    // OS Page size
    size_t      osPageSize;

    // Null object offset
    size_t      maxUncheckedOffsetForNullObject;

    // Target ABI. Combined with target architecture and OS to determine
    // GC, EH, and unwind styles.
    CORINFO_RUNTIME_ABI targetAbi;

    CORINFO_OS  osType;
};

// Keep in sync with ContinuationFlags enum in BCL sources
enum CorInfoContinuationFlags
{
    // If this bit is set the continuation should continue on the thread
    // pool.
    CORINFO_CONTINUATION_CONTINUE_ON_THREAD_POOL = 1 << 0,
    // If this bit is set the continuation context is a
    // SynchronizationContext that we should continue on.
    CORINFO_CONTINUATION_CONTINUE_ON_CAPTURED_SYNCHRONIZATION_CONTEXT = 1 << 1,
    // If this bit is set the continuation context is a TaskScheduler that
    // we should continue on.
    CORINFO_CONTINUATION_CONTINUE_ON_CAPTURED_TASK_SCHEDULER = 1 << 2,
    // If this bit is set this is an await of valueTask.AsTask()
    // (common pattern when returning a value-task in an async version)
    CORINFO_CONTINUATION_VALUETASK_ADAPTED_TO_TASK = 1 << 3,

    // The flags encode where in the continuation various members are stored.
    // If the encoded index is 0, it means no such member is present.
    // Otherwise the exact offset of the member is computed as
    //   OFFSETOF__CORINFO_Continuation__data + (index - 1) * PointerSize

    CORINFO_CONTINUATION_EXECUTION_CONTEXT_INDEX_FIRST_BIT = 4,
    CORINFO_CONTINUATION_EXECUTION_CONTEXT_INDEX_NUM_BITS = 2,

    CORINFO_CONTINUATION_CONTEXT_INDEX_FIRST_BIT = 6,
    CORINFO_CONTINUATION_CONTEXT_INDEX_NUM_BITS = 2,

    CORINFO_CONTINUATION_EXCEPTION_INDEX_FIRST_BIT = 8,
    CORINFO_CONTINUATION_EXCEPTION_INDEX_NUM_BITS = 3,

    // For JIT, the continuation stores space for every possible type of
    // async callee's result. We need to represent the offset to each of
    // these, so we allocate the rest of the bits for this.
    CORINFO_CONTINUATION_RESULT_INDEX_FIRST_BIT = 11,
    CORINFO_CONTINUATION_RESULT_INDEX_NUM_BITS = 21,
};

struct CORINFO_ASYNC_INFO
{
    // Class handle for System.Runtime.CompilerServices.Continuation
    CORINFO_CLASS_HANDLE continuationClsHnd;
    // 'Next' field
    CORINFO_FIELD_HANDLE continuationNextFldHnd;
    // 'ResumeInfo' field
    CORINFO_FIELD_HANDLE continuationResumeInfoFldHnd;
    // 'State' field
    CORINFO_FIELD_HANDLE continuationStateFldHnd;
    // 'Flags' field
    CORINFO_FIELD_HANDLE continuationFlagsFldHnd;
    // Method handle for AsyncHelpers.CaptureExecutionContext, used during suspension
    CORINFO_METHOD_HANDLE captureExecutionContextMethHnd;
    // Method handle for AsyncHelpers.CaptureContinuationContext, used during suspension
    CORINFO_METHOD_HANDLE captureContinuationContextMethHnd;
    // Method handle for AsyncHelpers.CaptureContexts, used at the beginning of async methods
    CORINFO_METHOD_HANDLE captureContextsMethHnd;
    // Method handle for AsyncHelpers.RestoreContexts, used before normal returns from async methods
    CORINFO_METHOD_HANDLE restoreContextsMethHnd;
    // Method handle for AsyncHelpers.RestoreContextsOnSuspension, used before suspending in async methods
    CORINFO_METHOD_HANDLE restoreContextsOnSuspensionMethHnd;
    // Method handle for AsyncHelpers.RestoreInlinedFrameContexts, used when an inlined
    // async callee logically returns to its caller after having been resumed
    CORINFO_METHOD_HANDLE restoreInlinedFrameContextsMethHnd;
    // Method handles for AsyncHelpers.CaptureInlinedFrameTransition*, used on suspension to capture
    // the contexts each inlined async frame hands to its caller
    CORINFO_METHOD_HANDLE captureInlinedFrameTransitionWithContinuationContextMethHnd;
    CORINFO_METHOD_HANDLE captureInlinedFrameTransitionNoContinuationContextMethHnd;
    CORINFO_METHOD_HANDLE captureInlinedFrameTransitionContinueOnThreadPoolMethHnd;
    // Finish suspension without saving continuation context (i.e. custom awaiter or ConfigureAwait(false))
    CORINFO_METHOD_HANDLE finishSuspensionNoContinuationContextMethHnd;
    // Finish suspension with saving continuation context (i.e. normal task await)
    CORINFO_METHOD_HANDLE finishSuspensionWithContinuationContextMethHnd;
};

// The well-known wasm globals that JIT-generated code references via
// WASM_GLOBAL_INDEX_LEB relocations. Each handle is the relocation target for the
// corresponding well-known global; the object writer resolves it to the final wasm global index.
struct CORINFO_WASM_WELLKNOWN_GLOBALS
{
    // Shadow stack pointer global (read at the root frame, then threaded through locals).
    CORINFO_WASM_GLOBAL_SYMBOL_HANDLE stackPointer;
    // Image base global (__memory_base), added to static data offsets.
    CORINFO_WASM_GLOBAL_SYMBOL_HANDLE imageBase;
    // Table base global (__table_base), added to funclet pointer offsets.
    CORINFO_WASM_GLOBAL_SYMBOL_HANDLE tableBase;
    // Runtime-async continuation return slot (Wasm analogue of REG_ASYNC_CONTINUATION_RET).
    CORINFO_WASM_GLOBAL_SYMBOL_HANDLE asyncContinuation;
};

// Flags passed from JIT to runtime.
enum CORINFO_GET_TAILCALL_HELPERS_FLAGS
{
    // The callsite is a callvirt instruction.
    CORINFO_TAILCALL_IS_CALLVIRT       = 0x00000001,
    CORINFO_TAILCALL_THIS_ARG_IS_BYREF = 0x00000002,
};

// Flags passed from runtime to JIT.
enum CORINFO_TAILCALL_HELPERS_FLAGS
{
    // The StoreArgs stub needs to be passed the target function pointer as the
    // first argument.
    CORINFO_TAILCALL_STORE_TARGET = 0x00000001,
};

struct CORINFO_TAILCALL_HELPERS
{
    CORINFO_TAILCALL_HELPERS_FLAGS flags;
    CORINFO_METHOD_HANDLE          hStoreArgs;
    CORINFO_METHOD_HANDLE          hCallTarget;
    CORINFO_METHOD_HANDLE          hDispatcher;
};

// This is used to indicate that a finally has been called
// "locally" by the try block
enum { LCL_FINALLY_MARK = 0xFC }; // FC = "Finally Call"

/**********************************************************************************
 * The following is the internal structure of an object that the compiler knows about
 * when it generates code
 **********************************************************************************/

#ifdef TARGET_64BIT
typedef uint64_t TARGET_SIZE_T;
#else
typedef uint32_t TARGET_SIZE_T;
#endif

typedef TARGET_SIZE_T CORINFO_MethodPtr;            // a generic method pointer

struct CORINFO_Object
{
    CORINFO_MethodPtr      *methTable;      // the vtable for the object
};

struct CORINFO_String : public CORINFO_Object
{
    unsigned                stringLen;
    char16_t                chars[1];       // actually of variable size
};

struct CORINFO_Array : public CORINFO_Object
{
    unsigned                length;
#ifdef HOST_64BIT
    unsigned                alignpad;
#endif // HOST_64BIT

#if 0
    // Multi-dimensional arrays have the dimension lengths and bounds here.
    // The element count of these arrays is the array rank (the number of dimensions in the
    // multi-dimensional array). So, there is one element for each dimension. The upper bound
    // of a dimension is `dimBound[d] + dimLength[d] - 1`.
    int                     dimLength[rank]; // Number of array elements in each dimension.
    int                     dimBound[rank];  // Lower bound of each dimension (possibly negative).
#endif

    union
    {
        int8_t              i1Elems[1];    // actually of variable size
        uint8_t             u1Elems[1];
        int16_t             i2Elems[1];
        uint16_t            u2Elems[1];
        int32_t             i4Elems[1];
        uint32_t            u4Elems[1];
        float               r4Elems[1];
    };
};

struct CORINFO_Array8 : public CORINFO_Object
{
    unsigned                length;
#ifdef HOST_64BIT
    unsigned                alignpad;
#endif // HOST_64BIT

    union
    {
        double              r8Elems[1];
        int64_t             i8Elems[1];
        uint64_t            u8Elems[1];
    };
};


struct CORINFO_RefArray : public CORINFO_Object
{
    unsigned                length;
#ifdef HOST_64BIT
    unsigned                alignpad;
#endif // HOST_64BIT

#if 0
    /* Multi-dimensional arrays have the lengths and bounds here */
    unsigned                dimLength[length];
    unsigned                dimBound[length];
#endif

    CORINFO_Object*         refElems[1];    // actually of variable size;
};

// The jit assumes the CORINFO_VARARGS_HANDLE is a pointer to a subclass of this
struct CORINFO_VarArgInfo
{
    unsigned                argBytes;       // number of bytes the arguments take up.
                                            // (The CORINFO_VARARGS_HANDLE counts as an arg)
};

// Note: Keep synchronized with AsyncHelpers.ResumeInfo
// Any changes to this are an R2R breaking change. Update the R2R verion as needed
struct CORINFO_AsyncResumeInfo
{
    // delegate*<Continuation, ref byte, Continuation>
    TARGET_SIZE_T Resume;
    // Pointer in main code for diagnostics. See comments on
    // ICorDebugInfo::AsyncSuspensionPoint::DiagnosticNativeOffset and
    // ResumeInfo.DiagnosticIP in SPC.
    // This can be null for handrolled continuations without diagnostics.
    TARGET_SIZE_T DiagnosticIP;
};

struct CORINFO_TYPE_LAYOUT_NODE
{
    // Type handle if this is a SIMD type, i.e. for intrinsic types in
    // System.Numerics and System.Runtime.Intrinsics namespaces. This handle
    // should be used for SIMD type recognition ONLY. During prejitting the
    // returned handle cannot safely be used for arbitrary JIT-EE calls. The
    // safe operations on this handle are:
    // - getClassNameFromMetadata
    // - getClassSize
    // - getHfaType
    // - getTypeInstantiationArgument, but only under the assumption that the returned type handle
    //   is used for primitive type recognition via getTypeForPrimitiveNumericClass
    CORINFO_CLASS_HANDLE simdTypeHnd;
    // Field handle that should only be used for diagnostic purposes. During
    // prejit we cannot allow arbitrary JIT-EE calls with this field handle, but it can be used
    // for diagnostic purposes (e.g. to obtain the field name).
    CORINFO_FIELD_HANDLE diagFieldHnd;
    // Index of parent node in the tree
    unsigned parent;
    // Offset into the root type of the field
    unsigned offset;
    // Size of the type.
    unsigned size;
    // Number of fields for type == CORINFO_TYPE_VALUECLASS. This is the number of nodes added.
    unsigned numFields;
    // Type of the field.
    CorInfoType type;
    // For type == CORINFO_TYPE_VALUECLASS indicates whether the type has significant padding.
    // That is, whether or not the JIT always needs to preserve data stored in
    // the parts that are not covered by fields.
    bool hasSignificantPadding;
};

enum class GetTypeLayoutResult
{
    Success,
    Partial,
    Failure,
};

#define MAX_SWIFT_LOWERED_ELEMENTS 4

struct CORINFO_SWIFT_LOWERING
{
    bool byReference;
    CorInfoType loweredElements[MAX_SWIFT_LOWERED_ELEMENTS];
    uint32_t offsets[MAX_SWIFT_LOWERED_ELEMENTS];
    size_t numLoweredElements;
};

#define MAX_FPSTRUCT_LOWERED_ELEMENTS 2

// Lowering information on fields of a struct passed by hardware floating-point calling convention on RISC-V and LoongArch
struct CORINFO_FPSTRUCT_LOWERING
{
    // Whether the struct should be passed by integer calling convention (cannot be passed by FP calling convention).
    bool byIntegerCallConv;
    // Types of lowered struct fields.
    // Note: the integer field is denoted with a signed type reflecting size only so e.g. ushort is reported
    // as CORINFO_TYPE_SHORT and object or string is reported as CORINFO_TYPE_LONG.
    CorInfoType loweredElements[MAX_FPSTRUCT_LOWERED_ELEMENTS];
    // Offsets of lowered struct fields.
    uint32_t offsets[MAX_FPSTRUCT_LOWERED_ELEMENTS];
    // Number of lowered struct fields.
    size_t numLoweredElements;
};

#define SIZEOF__CORINFO_Object                            TARGET_POINTER_SIZE /* methTable */

#define CORINFO_Array_MaxLength                           0x7FFFFFC7
#define CORINFO_String_MaxLength                          0x3FFFFFDF

#define OFFSETOF__CORINFO_Array__length                   SIZEOF__CORINFO_Object
#ifdef TARGET_64BIT
#define OFFSETOF__CORINFO_Array__data                     (OFFSETOF__CORINFO_Array__length + sizeof(uint32_t) /* length */ + sizeof(uint32_t) /* alignpad */)
#else
#define OFFSETOF__CORINFO_Array__data                     (OFFSETOF__CORINFO_Array__length + sizeof(uint32_t) /* length */)
#endif

#define OFFSETOF__CORINFO_TypedReference__dataPtr         0
#define OFFSETOF__CORINFO_TypedReference__type            (OFFSETOF__CORINFO_TypedReference__dataPtr + TARGET_POINTER_SIZE /* dataPtr */)

#define OFFSETOF__CORINFO_String__stringLen               SIZEOF__CORINFO_Object
#define OFFSETOF__CORINFO_String__chars                   (OFFSETOF__CORINFO_String__stringLen + sizeof(uint32_t) /* stringLen */)

#define OFFSETOF__CORINFO_NullableOfT__hasValue           0

#define OFFSETOF__CORINFO_Span__reference                 0
#define OFFSETOF__CORINFO_Span__length                    TARGET_POINTER_SIZE

#define OFFSETOF__CORINFO_Continuation__data              (SIZEOF__CORINFO_Object + TARGET_POINTER_SIZE /* Next */ + TARGET_POINTER_SIZE /* Resume */ + 8 /* Flags + State */)


/* data to optimize delegate construction */
struct DelegateCtorArgs
{
    void * pMethod;
    void * pArg3;
    void * pArg4;
    void * pArg5;
};

// use offsetof to get the offset of the fields above
#include <stddef.h> // offsetof

// Guard-stack cookie for preventing against stack buffer overruns
typedef size_t GSCookie;

#include "cordebuginfo.h"

/**********************************************************************************/
// Some compilers cannot arbitrarily allow the handler nesting level to grow
// arbitrarily during Edit'n'Continue.
// This is the maximum nesting level that a compiler needs to support for EnC

const int MAX_EnC_HANDLER_NESTING_LEVEL = 6;

// Results from type comparison queries
enum class TypeCompareState
{
    MustNot = -1, // types are not equal
    May = 0,      // types may be equal (must test at runtime)
    Must = 1,     // type are equal
};

//
// This interface is logically split into sections for each class of information
// (ICorMethodInfo, ICorModuleInfo, etc.). This split used to exist physically as well
// using virtual inheritance, but was eliminated to improve efficiency of the JIT-EE
// interface calls.
//
class ICorStaticInfo
{
public:
    /**********************************************************************************/
    //
    // ICorMethodInfo
    //
    /**********************************************************************************/

    // Quick check whether the method is a jit intrinsic. Returns the same value as getMethodAttribs(ftn) & CORINFO_FLG_INTRINSIC, except faster.
    CORINFO_VIRTUAL bool isIntrinsic(CORINFO_METHOD_HANDLE ftn) CORINFO_PURE;

    // Check whether the value type instance pointer ('this') passed to a value
    // type instance method 'ftn' could possibly escape the method when it is
    // called.
    //
    // A 'false' result means the runtime can guarantee, based on the ECMA-335
    // augment III.1.7.7, that the instance pointer does not escape 'ftn'. A
    // 'true' (conservative) result means no such guarantee can be made.
    //
    CORINFO_VIRTUAL bool canValueClassInstancePointerEscape(CORINFO_METHOD_HANDLE ftn) CORINFO_PURE;

    // Notify EE about intent to rely on given MethodInfo in the current method
    // EE returns false if we're not allowed to do so and the methodinfo may change.
    // Example of a scenario addressed by notifyMethodInfoUsage:
    //  1) Crossgen (with --opt-cross-module=MyLib) attempts to inline a call from MyLib.dll into MyApp.dll
    //     and realizes that the call always throws.
    //  2) JIT aborts the inlining attempt and marks the call as no-return instead. The code that follows the call is
    //     replaced with a breakpoint instruction that is expected to be unreachable.
    //  3) MyLib is updated to a new version so it's no longer within the same version bubble with MyApp.dll
    //     and the new version of the call no longer throws and does some work.
    //  4) The breakpoint instruction is now reachable in the MyApp.dll.
    //
    CORINFO_VIRTUAL bool notifyMethodInfoUsage(CORINFO_METHOD_HANDLE ftn) CORINFO_PURE;

    // return flags (a bitfield of CorInfoFlags values)
    CORINFO_VIRTUAL uint32_t getMethodAttribs (
            CORINFO_METHOD_HANDLE       ftn         /* IN */
            ) CORINFO_PURE;

    // sets private JIT flags, which can be, retrieved using getAttrib.
    CORINFO_VIRTUAL void setMethodAttribs (
            CORINFO_METHOD_HANDLE       ftn,        /* IN */
            CorInfoMethodRuntimeFlags   attribs     /* IN */
            ) CORINFO_PURE;

    // Given a method descriptor ftnHnd, extract signature information into sigInfo
    //
    // 'memberParent' is typically only set when verifying.  It should be the
    // result of calling getMemberParent.
    CORINFO_VIRTUAL void getMethodSig (
             CORINFO_METHOD_HANDLE      ftn,        /* IN  */
             CORINFO_SIG_INFO          *sig,        /* OUT */
             CORINFO_CLASS_HANDLE       memberParent = NULL /* IN */
             ) CORINFO_PURE;

    /*********************************************************************
     * Note the following methods can only be used on functions known
     * to be IL.  This includes the method being compiled and any method
     * that 'getMethodInfo' returns true for
     *********************************************************************/

    // return information about a method private to the implementation
    //      returns false if method is not IL, or is otherwise unavailable.
    //      This method is used to fetch data needed to inline functions
    CORINFO_VIRTUAL bool getMethodInfo (
            CORINFO_METHOD_HANDLE   ftn,            /* IN  */
            CORINFO_METHOD_INFO*    info,           /* OUT */
            CORINFO_CONTEXT_HANDLE  context = NULL  /* IN  */
            ) CORINFO_PURE;

    //------------------------------------------------------------------------------
    // haveSameMethodDefinition: Check if two method handles have the same
    // method definition.
    //
    // Arguments:
    //    meth1 - First method handle
    //    meth2 - Second method handle
    //
    // Return Value:
    //   True if the methods share definitions.
    //
    // Remarks:
    //   For example, Foo<int> and Foo<uint> have different method handles but
    //   share the same method definition.
    //
    CORINFO_VIRTUAL bool haveSameMethodDefinition(
        CORINFO_METHOD_HANDLE meth1Hnd,
        CORINFO_METHOD_HANDLE meth2Hnd) CORINFO_PURE;

    //------------------------------------------------------------------------------
    // getTypeDefinition: Get the (unconstructed) type definition from a given type handle.
    //
    // Arguments:
    //    type - The input type handle
    //
    // Return Value:
    //   The type handle for the (unconstructed) type definition from type.
    //
    // Remarks:
    //   This is equivalent of Type.GetGenericTypeDefinition(). Given a generic type handle, it will
    //   return the original type definition (eg. for Foo<int> it will return Foo<>). If called with
    //   an unconstructed generic type, the method returns the same type as the input. This method
    //   should only be called when the input type is in fact a generic type.
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getTypeDefinition(CORINFO_CLASS_HANDLE type) CORINFO_PURE;

    // Decides if you have any limitations for inlining. If everything's OK, it will return
    // INLINE_PASS.
    //
    // The callerHnd must be the immediate caller (i.e. when we have a chain of inlined calls)

    CORINFO_VIRTUAL CorInfoInline canInline (
            CORINFO_METHOD_HANDLE       callerHnd,                  /* IN  */
            CORINFO_METHOD_HANDLE       calleeHnd                   /* IN  */
            ) CORINFO_PURE;

    // Report that an inlining related process has begun. This will always be paired with
    // a call to reportInliningDecision unless the jit fails.
    CORINFO_VIRTUAL void beginInlining (CORINFO_METHOD_HANDLE inlinerHnd,
                                CORINFO_METHOD_HANDLE inlineeHnd) CORINFO_PURE;

    // Reports whether or not a method can be inlined, and why.  canInline is responsible for reporting all
    // inlining results when it returns INLINE_FAIL and INLINE_NEVER.  All other results are reported by the
    // JIT.
    CORINFO_VIRTUAL void reportInliningDecision (CORINFO_METHOD_HANDLE inlinerHnd,
                                         CORINFO_METHOD_HANDLE inlineeHnd,
                                         CorInfoInline inlineResult,
                                         const char * reason) CORINFO_PURE;


    // Returns false if the call is across security boundaries thus we cannot tailcall
    //
    // The callerHnd must be the immediate caller (i.e. when we have a chain of inlined calls)
    CORINFO_VIRTUAL bool canTailCall (
            CORINFO_METHOD_HANDLE   callerHnd,          /* IN */
            CORINFO_METHOD_HANDLE   declaredCalleeHnd,  /* IN */
            CORINFO_METHOD_HANDLE   exactCalleeHnd,     /* IN */
            bool                    fIsTailPrefix       /* IN */
            ) CORINFO_PURE;

    // Reports whether or not a method can be tail called, and why.
    // canTailCall is responsible for reporting all results when it returns
    // false.  All other results are reported by the JIT.
    CORINFO_VIRTUAL void reportTailCallDecision (CORINFO_METHOD_HANDLE callerHnd,
                                         CORINFO_METHOD_HANDLE calleeHnd,
                                         bool fIsTailPrefix,
                                         CorInfoTailCall tailCallResult,
                                         const char * reason) CORINFO_PURE;

    // get individual exception handler
    CORINFO_VIRTUAL void getEHinfo(
            CORINFO_METHOD_HANDLE ftn,              /* IN  */
            unsigned              EHnumber,         /* IN */
            CORINFO_EH_CLAUSE*    clause            /* OUT */
            ) CORINFO_PURE;

    // return class it belongs to
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getMethodClass (
            CORINFO_METHOD_HANDLE       method
            ) CORINFO_PURE;

    // This function returns the offset of the specified method in the
    // vtable of it's owning class or interface.
    CORINFO_VIRTUAL void getMethodVTableOffset (
            CORINFO_METHOD_HANDLE       method,                 /* IN */
            unsigned*                   offsetOfIndirection,    /* OUT */
            unsigned*                   offsetAfterIndirection, /* OUT */
            bool*                       isRelative              /* OUT */
            ) CORINFO_PURE;

    // Finds the virtual method in info->objClass that overrides info->virtualMethod,
    // or the method in info->objClass that implements the interface method
    // represented by info->virtualMethod.
    //
    // Returns false if devirtualization is not possible.
    CORINFO_VIRTUAL bool resolveVirtualMethod(CORINFO_DEVIRTUALIZATION_INFO * info) CORINFO_PURE;

    // Get the other variant of an async method, if possible.
    // If this is a method with async calling convention: returns the corresponding task-returning method.
    // If this is a task-returning method: returns the corresponding method with async calling convention.
    // Otherwise returns null.
    // variantIsThunk is set to true if the returned method is a thunk provided by the VM.
    CORINFO_VIRTUAL CORINFO_METHOD_HANDLE getAsyncOtherVariant(
        CORINFO_METHOD_HANDLE ftn,
        bool*                 variantIsThunk
        ) CORINFO_PURE;

    // Given T, return the type of the default Comparer<T>.
    // Returns null if the type can't be determined exactly.
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getDefaultComparerClass(
            CORINFO_CLASS_HANDLE elemType
            ) CORINFO_PURE;

    // Given T, return the type of the default EqualityComparer<T>.
    // Returns null if the type can't be determined exactly.
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getDefaultEqualityComparerClass(
            CORINFO_CLASS_HANDLE elemType
            ) CORINFO_PURE;

    // Given T, return the type of the SZArrayHelper enumerator
    // Returns null if the type can't be determined exactly.
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getSZArrayHelperEnumeratorClass(
            CORINFO_CLASS_HANDLE elemType
            ) CORINFO_PURE;

    // Given resolved token that corresponds to an intrinsic classified to
    // get a raw handle (NI_System_Activator_AllocatorOf etc.), fetch the
    // handle associated with the token. If this is not possible at
    // compile-time (because the current method's code is shared and the
    // token contains generic parameters) then indicate how the handle
    // should be looked up at runtime.
    CORINFO_VIRTUAL void expandRawHandleIntrinsic(
        CORINFO_RESOLVED_TOKEN *        pResolvedToken,
        CORINFO_METHOD_HANDLE           callerHandle,
        CORINFO_GENERICHANDLE_RESULT *  pResult) CORINFO_PURE;

    // Is the given type in System.Private.Corelib and marked with IntrinsicAttribute?
    // This defaults to false.
    CORINFO_VIRTUAL bool isIntrinsicType(
            CORINFO_CLASS_HANDLE        classHnd
            ) { return false; }

    // return the entry point calling convention for any of the following
    // - a P/Invoke
    // - a method marked with UnmanagedCallersOnly
    // - a function pointer with the CORINFO_CALLCONV_UNMANAGED calling convention.
    CORINFO_VIRTUAL CorInfoCallConvExtension getUnmanagedCallConv(
            CORINFO_METHOD_HANDLE       method,
            CORINFO_SIG_INFO*           callSiteSig,
            bool*                       pSuppressGCTransition /* OUT */
            ) CORINFO_PURE;

    // return if any marshaling is required for PInvoke methods.  Note that
    // method == 0 => calli.  The call site sig is only needed for the varargs or calli case
    CORINFO_VIRTUAL bool pInvokeMarshalingRequired(
            CORINFO_METHOD_HANDLE       method,
            CORINFO_SIG_INFO*           callSiteSig
            ) CORINFO_PURE;

    // Check constraints on method type arguments (only).
    CORINFO_VIRTUAL bool satisfiesMethodConstraints(
            CORINFO_CLASS_HANDLE        parent, // the exact parent of the method
            CORINFO_METHOD_HANDLE       method
            ) CORINFO_PURE;

    // Returns the global cookie for the /GS unsafe buffer checks
    // The cookie might be a constant value (JIT), or a handle to memory location (Ngen)
    CORINFO_VIRTUAL void getGSCookie(
            GSCookie *  pCookieVal,                    // OUT
            GSCookie ** ppCookieVal                    // OUT
            ) CORINFO_PURE;

    // Provide patchpoint info for the method currently being jitted.
    CORINFO_VIRTUAL void setPatchpointInfo(
            PatchpointInfo* patchpointInfo
            ) CORINFO_PURE;

    // Get patchpoint info and il offset for the method currently being jitted.
    CORINFO_VIRTUAL PatchpointInfo* getOSRInfo(
            unsigned                       *ilOffset        // [OUT] il offset of OSR entry point
            ) CORINFO_PURE;

    /**********************************************************************************/
    //
    // ICorModuleInfo
    //
    /**********************************************************************************/

    // Resolve metadata token into runtime method handles. This function may not
    // return normally (e.g. it may throw) if it encounters invalid metadata or other
    // failures during token resolution.
    CORINFO_VIRTUAL void resolveToken(/* IN, OUT */ CORINFO_RESOLVED_TOKEN * pResolvedToken) CORINFO_PURE;

    // Signature information about the call sig
    CORINFO_VIRTUAL void findSig (
            CORINFO_MODULE_HANDLE       module,     /* IN */
            unsigned                    sigTOK,     /* IN */
            CORINFO_CONTEXT_HANDLE      context,    /* IN */
            CORINFO_SIG_INFO           *sig         /* OUT */
            ) CORINFO_PURE;

    // for Varargs, the signature at the call site may differ from
    // the signature at the definition.  Thus we need a way of
    // fetching the call site information
    CORINFO_VIRTUAL void findCallSiteSig (
            CORINFO_MODULE_HANDLE       module,     /* IN */
            unsigned                    methTOK,    /* IN */
            CORINFO_CONTEXT_HANDLE      context,    /* IN */
            CORINFO_SIG_INFO           *sig         /* OUT */
            ) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getTokenTypeAsHandle (
            CORINFO_RESOLVED_TOKEN *    pResolvedToken /* IN  */) CORINFO_PURE;

    // Returns (sub)string length and content (can be null for dynamic context)
    // for given metaTOK and module, length `-1` means input is incorrect.
    //
    // Return value: The actual length of the (sub)string. Note that this may be larger
    // than bufferSize, in which case only bufferSize characters are copied to buffer.
    CORINFO_VIRTUAL int getStringLiteral (
            CORINFO_MODULE_HANDLE       module,     /* IN  */
            unsigned                    metaTOK,    /* IN  */
            char16_t*                   buffer,     /* OUT */
            int                         bufferSize, /* IN  */
            int                         startIndex = 0 /* IN  */
            ) CORINFO_PURE;


    //------------------------------------------------------------------------------
    // printObjectDescription: Prints a (possibly truncated) textual UTF8 representation of the given
    //    object to a preallocated buffer. It's intended to be used only for debug/diagnostic
    //    purposes such as JitDisasm. The buffer is null-terminated (even if truncated).
    //
    // Arguments:
    //    handle     -          Direct object handle
    //    buffer     -          Pointer to buffer. Can be nullptr.
    //    bufferSize -          Buffer size (in bytes).
    //    pRequiredBufferSize - Full length of the textual UTF8 representation, in bytes.
    //                          Includes the null terminator, so the value is always at least 1,
    //                          where 1 indicates an empty string.
    //                          Can be used to call this API again with a bigger buffer to get the full
    //                          string.
    //
    // Return Value:
    //    Bytes written to the buffer, excluding the null terminator. The range is [0..bufferSize).
    //    If bufferSize is 0, returns 0.
    //
    // Remarks:
    //    buffer and bufferSize can be respectively nullptr and 0 to query just the required buffer size.
    //
    //    If the return value is less than bufferSize - 1 then the full string was written. In this case
    //    it is guaranteed that return value == *pRequiredBufferSize - 1.
    //
    CORINFO_VIRTUAL size_t printObjectDescription (
            CORINFO_OBJECT_HANDLE       handle,                       /* IN  */
            char*                       buffer,                       /* OUT */
            size_t                      bufferSize,                   /* IN  */
            size_t*                     pRequiredBufferSize = nullptr /* OUT */
            ) CORINFO_PURE;

    /**********************************************************************************/
    //
    // ICorClassInfo
    //
    /**********************************************************************************/

    // If the value class 'cls' is isomorphic to a primitive type it will
    // return that type, otherwise it will return CORINFO_TYPE_VALUECLASS
    CORINFO_VIRTUAL CorInfoType asCorInfoType (
            CORINFO_CLASS_HANDLE    cls
            ) CORINFO_PURE;

    // Return class name as in metadata, or nullptr if there is none.
    // Suitable for non-debugging use.
    CORINFO_VIRTUAL const char* getClassNameFromMetadata (
            CORINFO_CLASS_HANDLE    cls,
            const char            **namespaceName   /* OUT */
            ) CORINFO_PURE;

    // Return the type argument of the instantiated generic class,
    // which is specified by the index
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getTypeInstantiationArgument(
            CORINFO_CLASS_HANDLE cls,
            unsigned             index
            ) CORINFO_PURE;

    // Return the type argument of the instantiated generic method,
    // which is specified by the index
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getMethodInstantiationArgument(
            CORINFO_METHOD_HANDLE ftn,
            unsigned              index
            ) CORINFO_PURE;

    // Prints the name for a specified class including namespaces and enclosing
    // classes.
    // See printObjectDescription for documentation for the parameters.
    CORINFO_VIRTUAL size_t printClassName(
            CORINFO_CLASS_HANDLE cls,                          /* IN  */
            char*                buffer,                       /* OUT */
            size_t               bufferSize,                   /* IN  */
            size_t*              pRequiredBufferSize = nullptr /* OUT */
            ) CORINFO_PURE;

    // Quick check whether the type is a value class. Returns the same value as getClassAttribs(cls) & CORINFO_FLG_VALUECLASS, except faster.
    CORINFO_VIRTUAL bool isValueClass(CORINFO_CLASS_HANDLE cls) CORINFO_PURE;

    // Quick check whether the type is byref-like. Returns the same value as getClassAttribs(cls) & CORINFO_FLG_BYREF_LIKE, except faster.
    CORINFO_VIRTUAL bool isByRefLike(CORINFO_CLASS_HANDLE cls) CORINFO_PURE;

    // Quick check whether the type is shared by generic instantiations. Returns the same value as getClassAttribs(cls) & CORINFO_FLG_SHAREDINST, except faster.
    CORINFO_VIRTUAL bool isSharedInst(CORINFO_CLASS_HANDLE cls) CORINFO_PURE;

    // return flags (a bitfield of CorInfoFlags values)
    CORINFO_VIRTUAL uint32_t getClassAttribs (
            CORINFO_CLASS_HANDLE    cls
            ) CORINFO_PURE;

    // Returns the assembly name of the class "cls", or nullptr if there is none.
    CORINFO_VIRTUAL const char* getClassAssemblyName (
            CORINFO_CLASS_HANDLE cls
            ) CORINFO_PURE;

    // Allocate and delete process-lifetime objects.  Should only be
    // referred to from static fields, lest a leak occur.
    // Note that "LongLifetimeFree" does not execute destructors, if "obj"
    // is an array of a struct type with a destructor.
    CORINFO_VIRTUAL void* LongLifetimeMalloc(size_t sz) CORINFO_PURE;
    CORINFO_VIRTUAL void LongLifetimeFree(void* obj) CORINFO_PURE;

    CORINFO_VIRTUAL bool getIsClassInitedFlagAddress(
            CORINFO_CLASS_HANDLE  cls,
            CORINFO_CONST_LOOKUP* addr,
            int*                  offset
            ) CORINFO_PURE;

    CORINFO_VIRTUAL void* getClassStaticDynamicInfo (
            CORINFO_CLASS_HANDLE    cls
            ) CORINFO_PURE;

    CORINFO_VIRTUAL void* getClassThreadStaticDynamicInfo (
            CORINFO_CLASS_HANDLE    cls
            ) CORINFO_PURE;

    CORINFO_VIRTUAL bool getStaticBaseAddress(
            CORINFO_CLASS_HANDLE  cls,
            bool                  isGc,
            CORINFO_CONST_LOOKUP* addr
            ) CORINFO_PURE;

    // return the number of bytes needed by an instance of the class
    CORINFO_VIRTUAL unsigned getClassSize (
            CORINFO_CLASS_HANDLE    cls
            ) CORINFO_PURE;

    // return the number of bytes needed by an instance of the class allocated on the heap
    CORINFO_VIRTUAL unsigned getHeapClassSize(
            CORINFO_CLASS_HANDLE     cls
            ) CORINFO_PURE;

    CORINFO_VIRTUAL bool canAllocateOnStack(
            CORINFO_CLASS_HANDLE cls
            ) CORINFO_PURE;

    CORINFO_VIRTUAL unsigned getClassAlignmentRequirement (
            CORINFO_CLASS_HANDLE        cls,
            bool                        fDoubleAlignHint = false
            ) CORINFO_PURE;

    // Returns a boolean array representing 'cls' from a GC perspective.
    // The class is assumed to be an array of machine words
    // (of length getClassSize(cls) / TARGET_POINTER_SIZE for value classes
    // and getHeapClassSize(cls) / TARGET_POINTER_SIZE for reference types),
    // 'gcPtrs' is a pointer to an array of uint8_ts of this length.
    // getClassGClayout fills in this array so that gcPtrs[i] is set
    // to one of the CorInfoGCType values which is the GC type of
    // the i-th machine word of an object of type 'cls'
    // returns the number of GC pointers in the array
    CORINFO_VIRTUAL unsigned getClassGClayout (
            CORINFO_CLASS_HANDLE        cls,        /* IN */
            uint8_t                    *gcPtrs      /* OUT */
            ) CORINFO_PURE;

    // returns the number of instance fields in a class
    CORINFO_VIRTUAL unsigned getClassNumInstanceFields (
            CORINFO_CLASS_HANDLE        cls        /* IN */
            ) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_FIELD_HANDLE getFieldInClass(
            CORINFO_CLASS_HANDLE        clsHnd,
            int32_t                     num
            ) CORINFO_PURE;

    //------------------------------------------------------------------------------
    // getTypeLayout: Obtain a tree describing the layout of a type.
    //
    // Parameters:
    //   typeHnd            - Handle of the type.
    //   treeNodes          - [in, out] Pointer to tree node entries to write.
    //   numTreeNodes       - [in, out] Size of 'treeNodes' on entry. Updated to contain
    //                         the number of entries written in 'treeNodes'.
    //
    // Returns:
    //   A result indicating whether the type layout was successfully
    //   retrieved and whether the result is partial or not.
    //
    // Remarks:
    //   The type layout should be stored in preorder in 'treeNodes': the root
    //   node is always at index 0, and the first child of any node is at its
    //   own index + 1. The fields returned are NOT guaranteed to be ordered
    //   by offset.
    //
    //   SIMD and HW SIMD types are returned as a single entry without any
    //   children. For those, CORINFO_TYPE_LAYOUT_NODE::simdTypeHnd is set, but
    //   can only be used in a very restricted capacity, see
    //   CORINFO_TYPE_LAYOUT_NODE. Note that this special treatment is only for
    //   fields; if typeHnd itself is a SIMD type this function will treat it
    //   like a normal struct type and expand its fields.
    //
    //   IMPORTANT: except for GC pointers the fields returned to the JIT by
    //   this function should be considered as a hint only. The JIT CANNOT make
    //   assumptions in its codegen that the specified fields are actually part
    //   of the type when the code finally runs. This means the JIT should not
    //   make optimizations based on the field information returned by this
    //   function that would break if those fields were removed or shifted
    //   around.
    //
    CORINFO_VIRTUAL GetTypeLayoutResult getTypeLayout(
            CORINFO_CLASS_HANDLE typeHnd,
            CORINFO_TYPE_LAYOUT_NODE* treeNodes,
            size_t* numTreeNodes) CORINFO_PURE;

    CORINFO_VIRTUAL bool checkMethodModifier(
            CORINFO_METHOD_HANDLE       hMethod,
            const char *                modifier,
            bool                        fOptional
            ) CORINFO_PURE;

    //------------------------------------------------------------------------------
    // getNewHelper: Returns the allocation helper optimized for a specific class.
    //
    // Parameters:
    //   classHandle     - Handle of the type.
    //   pHasSideEffects - [out] Whether or not the allocation of the specified
    //                     type can have user-visible side effects; for example,
    //                     because a finalizer may run as a result.
    //
    // Returns:
    //   Helper to call to allocate the specified type.
    //
    CORINFO_VIRTUAL CorInfoHelpFunc getNewHelper(
            CORINFO_CLASS_HANDLE  classHandle,
            bool*                 pHasSideEffects
            ) CORINFO_PURE;

    // returns the newArr (1-Dim array) helper optimized for "arrayCls."
    CORINFO_VIRTUAL CorInfoHelpFunc getNewArrHelper(
            CORINFO_CLASS_HANDLE        arrayCls
            ) CORINFO_PURE;

    // returns the optimized "IsInstanceOf" or "ChkCast" helper
    CORINFO_VIRTUAL CorInfoHelpFunc getCastingHelper(
            CORINFO_RESOLVED_TOKEN *    pResolvedToken,
            bool                        fThrowing
            ) CORINFO_PURE;

    // returns helper to trigger static constructor
    CORINFO_VIRTUAL CorInfoHelpFunc getSharedCCtorHelper(
            CORINFO_CLASS_HANDLE        clsHnd
            ) CORINFO_PURE;

    // Boxing nullable<T> actually returns a boxed<T> not a boxed Nullable<T>.
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getTypeForBox(
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    // returns the correct box helper for a particular class.  Note
    // that if this returns CORINFO_HELP_BOX, the JIT can assume
    // 'standard' boxing (allocate object and copy), and optimize
    CORINFO_VIRTUAL CorInfoHelpFunc getBoxHelper(
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    // returns the unbox helper.  If 'helperCopies' points to a true
    // value it means the JIT is requesting a helper that unboxes the
    // value into a particular location and thus has the signature
    //     void unboxHelper(void* dest, CORINFO_CLASS_HANDLE cls, Object* obj)
    // Otherwise (it is null or points at a FALSE value) it is requesting
    // a helper that returns a pointer to the unboxed data
    //     void* unboxHelper(CORINFO_CLASS_HANDLE cls, Object* obj)
    // The EE has the option of NOT returning the copy style helper
    // (But must be able to always honor the non-copy style helper)
    // The EE set 'helperCopies' on return to indicate what kind of
    // helper has been created.

    CORINFO_VIRTUAL CorInfoHelpFunc getUnBoxHelper(
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_OBJECT_HANDLE getRuntimeTypePointer(
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    //------------------------------------------------------------------------------
    // isObjectImmutable: checks whether given object is known to be immutable or not
    //
    // Arguments:
    //    objPtr - Direct object handle
    //
    // Return Value:
    //    Returns true if object is known to be immutable
    //
    CORINFO_VIRTUAL bool isObjectImmutable(
            CORINFO_OBJECT_HANDLE       objPtr
            ) CORINFO_PURE;

    //------------------------------------------------------------------------------
    // getStringChar: returns char at the given index if the given object handle
    //    represents String and index is not out of bounds.
    //
    // Arguments:
    //    strObj - object handle
    //    index  - index of the char to return
    //    value  - output char
    //
    // Return Value:
    //    Returns true if value was successfully obtained
    //
    CORINFO_VIRTUAL bool getStringChar(
            CORINFO_OBJECT_HANDLE strObj,
            int                   index,
            uint16_t*             value
            ) CORINFO_PURE;

    //------------------------------------------------------------------------------
    // getObjectType: obtains type handle for given object
    //
    // Arguments:
    //    objPtr - Direct object handle
    //
    // Return Value:
    //    Returns CORINFO_CLASS_HANDLE handle that represents given object's type
    //
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getObjectType(
            CORINFO_OBJECT_HANDLE       objPtr
            ) CORINFO_PURE;

    CORINFO_VIRTUAL bool getReadyToRunHelper(
            CORINFO_RESOLVED_TOKEN *        pResolvedToken,
            CorInfoHelpFunc                 id,
            CORINFO_METHOD_HANDLE           callerHandle,
            CORINFO_CONST_LOOKUP *          pLookup
            ) CORINFO_PURE;

    CORINFO_VIRTUAL void getReadyToRunDelegateCtorHelper(
            CORINFO_RESOLVED_TOKEN *    pTargetMethod,
            mdToken                     targetConstraint,
            CORINFO_CLASS_HANDLE        delegateType,
            CORINFO_METHOD_HANDLE       callerHandle,
            CORINFO_LOOKUP *            pLookup
            ) CORINFO_PURE;

    // This function tries to initialize the class (run the class constructor).
    // this function returns whether the JIT must insert helper calls before
    // accessing static field or method.
    //
    // See code:ICorClassInfo#ClassConstruction.
    CORINFO_VIRTUAL CorInfoInitClassResult initClass(
            CORINFO_FIELD_HANDLE    field,          // Non-NULL - inquire about cctor trigger before static field access
                                                    // NULL - inquire about cctor trigger in method prolog
            CORINFO_METHOD_HANDLE   method,         // Method referencing the field or prolog
                                                    // NULL - method being compiled
            CORINFO_CONTEXT_HANDLE  context         // Exact context of method
            ) CORINFO_PURE;

    // returns the class handle for the special builtin classes
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getBuiltinClass (
            CorInfoClassId              classId
            ) CORINFO_PURE;

    // "System.Int32" ==> CORINFO_TYPE_INT..
    CORINFO_VIRTUAL CorInfoType getTypeForPrimitiveValueClass(
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    // "System.Int32" ==> CORINFO_TYPE_INT..
    // "System.UInt32" ==> CORINFO_TYPE_UINT..
    CORINFO_VIRTUAL CorInfoType getTypeForPrimitiveNumericClass(
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    // `true` if child is a subtype of parent
    // if parent is an interface, then does child implement / extend parent
    CORINFO_VIRTUAL bool canCast(
            CORINFO_CLASS_HANDLE        child,  // subtype (extends parent)
            CORINFO_CLASS_HANDLE        parent  // base type
            ) CORINFO_PURE;

    // See if a cast from fromClass to toClass will succeed, fail, or needs
    // to be resolved at runtime.
    CORINFO_VIRTUAL TypeCompareState compareTypesForCast(
            CORINFO_CLASS_HANDLE        fromClass,
            CORINFO_CLASS_HANDLE        toClass
            ) CORINFO_PURE;

    // See if types represented by cls1 and cls2 compare equal, not
    // equal, or the comparison needs to be resolved at runtime.
    CORINFO_VIRTUAL TypeCompareState compareTypesForEquality(
            CORINFO_CLASS_HANDLE        cls1,
            CORINFO_CLASS_HANDLE        cls2
            ) CORINFO_PURE;

    // Returns true if cls2 is known to be a more specific type
    // than cls1 (a subtype or more restrictive shared type)
    // for purposes of jit type tracking. This is a hint to the
    // jit for optimization; it does not have correctness
    // implications.
    CORINFO_VIRTUAL bool isMoreSpecificType(
            CORINFO_CLASS_HANDLE        cls1,
            CORINFO_CLASS_HANDLE        cls2
            ) CORINFO_PURE;

    // Returns true if a class handle can only describe values of exactly one type.
    CORINFO_VIRTUAL bool isExactType(
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    // Returns whether a class handle represents a generic type, if that can be statically determined.
    CORINFO_VIRTUAL TypeCompareState isGenericType(
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    // Returns whether a class handle represents a Nullable type, if that can be statically determined.
    CORINFO_VIRTUAL TypeCompareState isNullableType(
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    // Returns TypeCompareState::Must if cls is known to be an enum.
    // For enums with known exact type returns the underlying
    // type in underlyingType when the provided pointer is
    // non-NULL.
    // Returns TypeCompareState::May when a runtime check is required.
    CORINFO_VIRTUAL TypeCompareState isEnum(
            CORINFO_CLASS_HANDLE        cls,
            CORINFO_CLASS_HANDLE*       underlyingType
            ) CORINFO_PURE;

    // Given a class handle, returns the Parent type.
    // For COMObjectType, it returns Class Handle of System.Object.
    // Returns 0 if System.Object is passed in.
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getParentType (
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    // Returns the CorInfoType of the "child type". If the child type is
    // not a primitive type, *clsRet will be set.
    // Given an Array of Type Foo, returns Foo.
    // Given BYREF Foo, returns Foo
    CORINFO_VIRTUAL CorInfoType getChildType (
            CORINFO_CLASS_HANDLE        clsHnd,
            CORINFO_CLASS_HANDLE*       clsRet
            ) CORINFO_PURE;

    // Check if this is a single dimensional array type
    CORINFO_VIRTUAL bool isSDArray(
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    // Get the number of dimensions in an array
    CORINFO_VIRTUAL unsigned getArrayRank(
            CORINFO_CLASS_HANDLE        cls
            ) CORINFO_PURE;

    // Get the index of runtime provided array method
    CORINFO_VIRTUAL CorInfoArrayIntrinsic getArrayIntrinsicID(
            CORINFO_METHOD_HANDLE       ftn
            ) CORINFO_PURE;

    // Get static field data for an array
    CORINFO_VIRTUAL void * getArrayInitializationData(
            CORINFO_FIELD_HANDLE        field,
            uint32_t                    size
            ) CORINFO_PURE;

    // Check Visibility rules.
    CORINFO_VIRTUAL CorInfoIsAccessAllowedResult canAccessClass(
            CORINFO_RESOLVED_TOKEN * pResolvedToken,
            CORINFO_METHOD_HANDLE    callerHandle,
            CORINFO_HELPER_DESC *    pAccessHelper /* If canAccessMethod returns something other
                                                      than ALLOWED, then this is filled in. */
            ) CORINFO_PURE;

    /**********************************************************************************/
    //
    // ICorFieldInfo
    //
    /**********************************************************************************/

    // Prints the name of a field into a buffer. See printObjectDescription for more documentation.
    CORINFO_VIRTUAL size_t printFieldName(
                        CORINFO_FIELD_HANDLE field,
                        char* buffer,
                        size_t bufferSize,
                        size_t* pRequiredBufferSize = nullptr
                        ) CORINFO_PURE;

    // return class it belongs to
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getFieldClass (
                        CORINFO_FIELD_HANDLE    field
                        ) CORINFO_PURE;

    // Return the field's type, if it is CORINFO_TYPE_VALUECLASS 'structType' is set
    // the field's value class (if 'structType' == 0, then don't bother
    // the structure info).
    //
    // 'fieldOwnerHint' is, potentially, a more exact owner of the field.
    // it's fine for it to be non-precise, it's just a hint.
    CORINFO_VIRTUAL CorInfoType getFieldType(
            CORINFO_FIELD_HANDLE        field,
            CORINFO_CLASS_HANDLE *      structType = NULL,
            CORINFO_CLASS_HANDLE        fieldOwnerHint = NULL /* IN */
            ) CORINFO_PURE;

    // return the data member's instance offset
    CORINFO_VIRTUAL unsigned getFieldOffset(
            CORINFO_FIELD_HANDLE        field
            ) CORINFO_PURE;

    CORINFO_VIRTUAL void getFieldInfo(
            CORINFO_RESOLVED_TOKEN *    pResolvedToken,
            CORINFO_METHOD_HANDLE       callerHandle,
            CORINFO_ACCESS_FLAGS        flags,
            CORINFO_FIELD_INFO *        pResult
            ) CORINFO_PURE;

    // Returns the index against which the field's thread static block in stored in TLS.
    CORINFO_VIRTUAL uint32_t getThreadLocalFieldInfo (
            CORINFO_FIELD_HANDLE        field,
            bool                        isGCType
            ) CORINFO_PURE;

    // Returns the thread static block information like offsets, etc. from current TLS.
    CORINFO_VIRTUAL void getThreadLocalStaticBlocksInfo (
            CORINFO_THREAD_STATIC_BLOCKS_INFO*  pInfo
            ) CORINFO_PURE;

    CORINFO_VIRTUAL void getThreadLocalStaticInfo_NativeAOT(
            CORINFO_THREAD_STATIC_INFO_NATIVEAOT* pInfo
            ) CORINFO_PURE;

    // Returns true iff "fldHnd" represents a static field.
    CORINFO_VIRTUAL bool isFieldStatic(CORINFO_FIELD_HANDLE fldHnd) CORINFO_PURE;

    // Returns Length of an Array or of a String object, otherwise -1.
    // objHnd must not be null.
    CORINFO_VIRTUAL int getArrayOrStringLength(CORINFO_OBJECT_HANDLE objHnd) CORINFO_PURE;

    /*********************************************************************************/
    //
    // ICorDebugInfo
    //
    /*********************************************************************************/

    // Query the EE to find out where interesting break points
    // in the code are.  The native compiler will ensure that these places
    // have a corresponding break point in native code.
    //
    // Note that unless CORJIT_FLAG_DEBUG_CODE is specified, this function will
    // be used only as a hint and the native compiler should not change its
    // code generation.
    CORINFO_VIRTUAL void getBoundaries(
            CORINFO_METHOD_HANDLE   ftn,                // [IN] method of interest
            unsigned int           *cILOffsets,         // [OUT] size of pILOffsets
            uint32_t              **pILOffsets,         // [OUT] IL offsets of interest
                                                        //       jit MUST free with freeArray!
            ICorDebugInfo::BoundaryTypes *implicitBoundaries // [OUT] tell jit, all boundaries of this type
            ) CORINFO_PURE;

    // Report back the mapping from IL to native code,
    // this map should include all boundaries that 'getBoundaries'
    // reported as interesting to the debugger.

    // Note that debugger (and profiler) is assuming that all of the
    // offsets form a contiguous block of memory, and that the
    // OffsetMapping is sorted in order of increasing native offset.
    CORINFO_VIRTUAL void setBoundaries(
            CORINFO_METHOD_HANDLE         ftn,      // [IN] method of interest
            uint32_t                      cMap,     // [IN] size of pMap
            ICorDebugInfo::OffsetMapping *pMap      // [IN] map including all points of interest.
                                                    //      jit allocated with allocateArray, EE frees
            ) CORINFO_PURE;

    // Query the EE to find out the scope of local variables.
    // normally the JIT would trash variables after last use, but
    // under debugging, the JIT needs to keep them live over their
    // entire scope so that they can be inspected.
    //
    // Note that unless CORJIT_FLAG_DEBUG_CODE is specified, this function will
    // be used only as a hint and the native compiler should not change its
    // code generation.
    CORINFO_VIRTUAL void getVars(
            CORINFO_METHOD_HANDLE           ftn,            // [IN]  method of interest
            uint32_t                       *cVars,          // [OUT] size of 'vars'
            ICorDebugInfo::ILVarInfo      **vars,           // [OUT] scopes of variables of interest
                                                            //       jit MUST free with freeArray!
            bool                           *extendOthers    // [OUT] if `true`, then assume the scope
                                                            //       of unmentioned vars is entire method
            ) CORINFO_PURE;

    // Report back to the EE the location of every variable.
    // note that the JIT might split lifetimes into different
    // locations etc.
    CORINFO_VIRTUAL void setVars(
            CORINFO_METHOD_HANDLE           ftn,            // [IN] method of interest
            uint32_t                        cVars,          // [IN] size of 'vars'
            ICorDebugInfo::NativeVarInfo   *vars            // [IN] map telling where local vars are stored at what points
                                                            //      jit allocated with allocateArray, EE frees
            ) CORINFO_PURE;

    // Report inline tree and rich offset mappings to EE.
    // The arrays are expected to be allocated with allocateArray
    // and ownership is transferred to the EE with this call.
    CORINFO_VIRTUAL void reportRichMappings(
            ICorDebugInfo::InlineTreeNode*    inlineTreeNodes,    // [IN] Nodes of the inline tree
            uint32_t                          numInlineTreeNodes, // [IN] Number of nodes in the inline tree
            ICorDebugInfo::RichOffsetMapping* mappings,           // [IN] Rich mappings
            uint32_t                          numMappings         // [IN] Number of rich mappings
            ) CORINFO_PURE;

    // Report async debug information to EE.
    // The arrays are expected to be allocated with allocateArray
    // and ownership is transferred to the EE with this call.
    CORINFO_VIRTUAL void reportAsyncDebugInfo(
            ICorDebugInfo::AsyncInfo*             asyncInfo,         // [IN] Async method information
            ICorDebugInfo::AsyncSuspensionPoint*  suspensionPoints,  // [IN] Array of async suspension points, indexed by state number
            ICorDebugInfo::AsyncContinuationVarInfo* vars,           // [IN] Array of async continuation variable info
            uint32_t                              numVars            // [IN] Number of entries in the async vars array
            ) CORINFO_PURE;

    // Report back some metadata about the compilation to the EE -- for
    // example, metrics about the compilation.
    CORINFO_VIRTUAL void reportMetadata(
        const char* key,
        const void* value,
        size_t length) CORINFO_PURE;

    /*-------------------------- Misc ---------------------------------------*/

    // Used to allocate memory that needs to handed to the EE.
    // For eg, use this to allocated memory for reporting debug info,
    // which will be handed to the EE by setVars() and setBoundaries()
    CORINFO_VIRTUAL void * allocateArray(
            size_t              cBytes
            ) CORINFO_PURE;

    // JitCompiler will free arrays passed by the EE using this
    // For eg, The EE returns memory in getVars() and getBoundaries()
    // to the JitCompiler, which the JitCompiler should release using
    // freeArray()
    CORINFO_VIRTUAL void freeArray(
            void *              array
            ) CORINFO_PURE;

    /*********************************************************************************/
    //
    // ICorArgInfo
    //
    /*********************************************************************************/

    // advance the pointer to the argument list.
    // a ptr of 0, is special and always means the first argument
    CORINFO_VIRTUAL CORINFO_ARG_LIST_HANDLE getArgNext (
            CORINFO_ARG_LIST_HANDLE     args            /* IN */
            ) CORINFO_PURE;

    // Get the type of a particular argument
    // CORINFO_TYPE_UNDEF is returned when there are no more arguments
    // If the type returned is a primitive type (or an enum) *vcTypeRet set to NULL
    // otherwise it is set to the TypeHandle associted with the type
    // Enumerations will always look their underlying type (probably should fix this)
    // Otherwise vcTypeRet is the type as would be seen by the IL,
    // The return value is the type that is used for calling convention purposes
    // (Thus if the EE wants a value class to be passed like an int, then it will
    // return CORINFO_TYPE_INT
    CORINFO_VIRTUAL CorInfoTypeWithMod getArgType (
            CORINFO_SIG_INFO*           sig,            /* IN */
            CORINFO_ARG_LIST_HANDLE     args,           /* IN */
            CORINFO_CLASS_HANDLE*       vcTypeRet       /* OUT */
            ) CORINFO_PURE;

    // Obtains a list of exact classes for a given base type. Returns -1 if the number of
    // the exact classes is greater than maxExactClasses or if more types might be loaded
    // in future.
    CORINFO_VIRTUAL int getExactClasses(
            CORINFO_CLASS_HANDLE        baseType,            /* IN */
            int                         maxExactClasses,     /* IN */
            CORINFO_CLASS_HANDLE*       exactClsRet          /* OUT */
            ) CORINFO_PURE;

    // If the Arg is a CORINFO_TYPE_CLASS fetch the class handle associated with it
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getArgClass (
            CORINFO_SIG_INFO*           sig,            /* IN */
            CORINFO_ARG_LIST_HANDLE     args            /* IN */
            ) CORINFO_PURE;

    // Returns type of HFA for valuetype
    CORINFO_VIRTUAL CorInfoHFAElemType getHFAType (
            CORINFO_CLASS_HANDLE        hClass
            ) CORINFO_PURE;

    // Runs the given function under an error trap. This allows the JIT to make calls
    // to interface functions that may throw exceptions without needing to be aware of
    // the EH ABI, exception types, etc. Returns true if the given function completed
    // successfully and false otherwise.
    typedef void (*errorTrapFunction)(void*);
    CORINFO_VIRTUAL bool runWithErrorTrap(
            errorTrapFunction           function, // The function to run
            void*                       parameter // The context parameter that will be passed to the function and the handler
            ) CORINFO_PURE;

    // Runs the given function under an error trap. This allows the JIT to make calls
    // to interface functions that may throw exceptions without needing to be aware of
    // the EH ABI, exception types, etc. Returns true if the given function completed
    // successfully and false otherwise. This error trap checks for SuperPMI exceptions
    CORINFO_VIRTUAL bool runWithSPMIErrorTrap(
            errorTrapFunction           function, // The function to run
            void*                       parameter // The context parameter that will be passed to the function and the handler
            ) CORINFO_PURE;

/*****************************************************************************
 * ICorStaticInfo contains EE interface methods which return values that are
 * constant from invocation to invocation.  Thus they may be embedded in
 * persisted information like statically generated code. (This is of course
 * assuming that all code versions are identical each time.)
 *****************************************************************************/

    // Return details about EE internal data structures
    CORINFO_VIRTUAL void getEEInfo(
            CORINFO_EE_INFO            *pEEInfoOut
            ) CORINFO_PURE;

    CORINFO_VIRTUAL void getAsyncInfo(
        CORINFO_ASYNC_INFO* pAsyncInfoOut
    ) CORINFO_PURE;

    // Get information about which await call to use to await the return type
    // of the non-async version of an async call.
    //
    // Returns the method handle of the await call to insert. 'contextHandle' is
    // set to the context to use when inlining the await call, exactly as
    // getCallInfo would report it for a direct call to it (it may be an
    // approximate/shared instantiation when 'instArg' requires a runtime
    // lookup). 'instArg' is filled with the (potentially runtime-looked-up)
    // instantiation argument that must be passed to the await call.
    CORINFO_VIRTUAL CORINFO_METHOD_HANDLE getAwaitReturnCall(CORINFO_METHOD_HANDLE callerHandle, CORINFO_CONTEXT_HANDLE* contextHandle, CORINFO_LOOKUP* instArg) CORINFO_PURE;

    // Get the method to use to await a struct awaiter that is stored inside the
    // continuation instead of being boxed. 'pResolvedToken' is the resolved
    // token of the AsyncHelpers.AwaitAwaiter/UnsafeAwaitAwaiter call site that
    // is being replaced, and 'isUnsafe' indicates whether the unsafe variant is
    // being replaced.
    //
    // Returns the method handle of the call to insert, or NULL if the
    // transformation cannot be performed. 'contextHandle' is set to the context
    // to use when inlining the call, exactly as getCallInfo would report it for
    // a direct call to it (it may be an approximate/shared instantiation when
    // 'instArg' requires a runtime lookup). 'instArg' is filled with the
    // (potentially runtime-looked-up) instantiation argument that must be
    // passed to the call.
    CORINFO_VIRTUAL CORINFO_METHOD_HANDLE getAwaitAwaiterInContinuationCall(
        CORINFO_METHOD_HANDLE callerHandle,
        CORINFO_RESOLVED_TOKEN* pResolvedToken,
        bool isUnsafe,
        CORINFO_CONTEXT_HANDLE* contextHandle,
        CORINFO_LOOKUP* instArg
    ) CORINFO_PURE;

    /*********************************************************************************/
    //
    // Diagnostic methods
    //
    /*********************************************************************************/

    // this function is for debugging only. Returns method token.
    // Returns mdMethodDefNil for dynamic methods.
    CORINFO_VIRTUAL mdMethodDef getMethodDefFromMethod(
            CORINFO_METHOD_HANDLE hMethod
            ) CORINFO_PURE;

    // This is similar to getMethodNameFromMetadata except that it also returns
    // reasonable names for functions without metadata.
    // See printObjectDescription for documentation of parameters.
    CORINFO_VIRTUAL size_t printMethodName(
            CORINFO_METHOD_HANDLE ftn,
            char*                 buffer,
            size_t                bufferSize,
            size_t*               pRequiredBufferSize = nullptr
            ) CORINFO_PURE;

    // Return method name as in metadata, or nullptr if there is none, and
    // optionally return the class, enclosing classes, and namespace name as
    // in metadata. Enclosing classes are returned from inner-most enclosed class
    // to outer-most, with nullptr in the array indicating that no more
    // enclosing classes were left. The namespace returned corresponds to the
    // outer most (potentially enclosing) class that was returned.
    // Suitable for non-debugging use.
    CORINFO_VIRTUAL const char* getMethodNameFromMetadata(
            CORINFO_METHOD_HANDLE       ftn,                   /* IN */
            const char**                className,             /* OUT */
            const char**                namespaceName,         /* OUT */
            const char**                enclosingClassNames,   /* OUT */
            size_t                      maxEnclosingClassNames /* IN */
            ) CORINFO_PURE;

    // this function is for debugging only.  It returns a value that
    // is will always be the same for a given method.  It is used
    // to implement the 'jitRange' functionality
    CORINFO_VIRTUAL unsigned getMethodHash (
            CORINFO_METHOD_HANDLE       ftn         /* IN */
            ) CORINFO_PURE;

    // returns whether the struct is enregisterable. Only valid on a System V VM. Returns true on success, false on failure.
    CORINFO_VIRTUAL bool getSystemVAmd64PassStructInRegisterDescriptor(
            CORINFO_CLASS_HANDLE                                    structHnd,              /* IN */
            SYSTEMV_AMD64_CORINFO_STRUCT_REG_PASSING_DESCRIPTOR*    structPassInRegDescPtr  /* OUT */
            ) CORINFO_PURE;

    // Classifies a swift structure into primitives or an implicit byref for ABI purposes.
    CORINFO_VIRTUAL void getSwiftLowering(CORINFO_CLASS_HANDLE structHnd, CORINFO_SWIFT_LOWERING* pLowering) CORINFO_PURE;

    // Returns lowering info for fields of a RISC-V/LoongArch struct passed in registers according to
    // hardware floating-point calling convention.
    CORINFO_VIRTUAL void getFpStructLowering(CORINFO_CLASS_HANDLE structHnd, CORINFO_FPSTRUCT_LOWERING* pLowering) CORINFO_PURE;

    // Returns the primitive type for passing/returning a Wasm struct by value,
    // or CORINFO_WASM_TYPE_VOID if passing/returning must be by reference.
    CORINFO_VIRTUAL CorInfoWasmType getWasmLowering(CORINFO_CLASS_HANDLE structHnd) CORINFO_PURE;

    // Returns the guaranteed alignment, in bytes, of the data referenced by 'address'.
    // 'address' is a relocation target such as a static, RVA, or frozen-data blob. The JIT
    // uses this to decide whether it can emit an alignment-sensitive relocation against the
    // target (e.g. the Arm64 LDST64 ':lo12:' page-offset fold, which requires the target to
    // be 8-byte aligned).
    CORINFO_VIRTUAL uint32_t getAddressAlignment(
            void* address
            ) CORINFO_PURE;

    // Get the well-known wasm global symbols (shadow stack pointer, image base, table base,
    // async continuation) that JIT-generated wasm code references via WASM_GLOBAL_INDEX_LEB relocations.
    CORINFO_VIRTUAL void getWasmWellKnownGlobals(
        CORINFO_WASM_WELLKNOWN_GLOBALS* pWellKnownGlobalsOut
    ) CORINFO_PURE;
};

/*****************************************************************************
 * ICorDynamicInfo contains EE interface methods which return values that may
 * change from invocation to invocation.  They cannot be embedded in persisted
 * data; they must be requeried each time the EE is run.
 *****************************************************************************/

class ICorDynamicInfo : public ICorStaticInfo
{
public:

    //
    // These methods return values to the JIT which are not constant
    // from session to session.
    //
    // These methods take an extra parameter : void **ppIndirection.
    // If a JIT supports generation of prejit code (install-o-jit), it
    // must pass a non-null value for this parameter, and check the
    // resulting value.  If *ppIndirection is NULL, code should be
    // generated normally.  If non-null, then the value of
    // *ppIndirection is an address in the cookie table, and the code
    // generator needs to generate an indirection through the table to
    // get the resulting value.  In this case, the return result of the
    // function must NOT be directly embedded in the generated code.
    //
    // Note that if a JIT does not support prejit code generation, it
    // may ignore the extra parameter & pass the default of NULL - the
    // prejit ICorDynamicInfo implementation will see this & generate
    // an error if the jitter is used in a prejit scenario.
    //

    // Return details about EE internal data structures

    CORINFO_VIRTUAL uint32_t getThreadTLSIndex(
            void                  **ppIndirection = NULL
            ) CORINFO_PURE;

    CORINFO_VIRTUAL int32_t * getAddrOfCaptureThreadGlobal(
            void                  **ppIndirection = NULL
            ) CORINFO_PURE;

    // return the native entry point and/or managed method of an EE helper (see CorInfoHelpFunc)
    CORINFO_VIRTUAL void getHelperFtn (
            CorInfoHelpFunc         ftnNum,
            CORINFO_CONST_LOOKUP *  pNativeEntrypoint,
            CORINFO_METHOD_HANDLE * pMethodHandle = NULL /* OUT */
            ) CORINFO_PURE;

    // return a callable address of the function (native code). This function
    // may return a different value (depending on whether the method has
    // been JITed or not.
    CORINFO_VIRTUAL void getFunctionEntryPoint(
            CORINFO_METHOD_HANDLE   ftn,                 /* IN  */
            CORINFO_CONST_LOOKUP *  pResult,             /* OUT */
            CORINFO_ACCESS_FLAGS    accessFlags = CORINFO_ACCESS_ANY
            ) CORINFO_PURE;

    // return a directly callable address. This can be used similarly to the
    // value returned by getFunctionEntryPoint() except that it is
    // guaranteed to be multi callable entrypoint.
    CORINFO_VIRTUAL void getFunctionFixedEntryPoint(
            CORINFO_METHOD_HANDLE   ftn,
            bool                    isUnsafeFunctionPointer,
            CORINFO_CONST_LOOKUP *  pResult
            ) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_MODULE_HANDLE embedModuleHandle(
            CORINFO_MODULE_HANDLE   handle,
            void                  **ppIndirection = NULL
            ) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE embedClassHandle(
            CORINFO_CLASS_HANDLE    handle,
            void                  **ppIndirection = NULL
            ) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_METHOD_HANDLE embedMethodHandle(
            CORINFO_METHOD_HANDLE   handle,
            void                  **ppIndirection = NULL
            ) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_FIELD_HANDLE embedFieldHandle(
            CORINFO_FIELD_HANDLE    handle,
            void                  **ppIndirection = NULL
            ) CORINFO_PURE;

    // Given a module scope (module), a method handle (context) and
    // a metadata token (metaTOK), fetch the handle
    // (type, field or method) associated with the token.
    // If this is not possible at compile-time (because the current method's
    // code is shared and the token contains generic parameters)
    // then indicate how the handle should be looked up at run-time.
    //
    // A TypeExpression supplies pTypeSpec/cbTypeSpec in the caller's scope
    // without a metadata token. Metadata tokens are relative to tokenScope. A named type from
    // another scope may instead be encoded using INTERNAL and the opaque class handle
    // returned by resolveToken(TypeExpressionDefinition).
    // A MethodExpression additionally supplies pMethodSpec in that same context and the
    // resolved hMethod/hClass of a call for which getCallInfo set canForwardMethodContext.
    // MethodEntryExpression uses the same inputs to obtain the callable entry for ldftn.
    // DispatchStubExpression requests the dispatch cell for a non-generic interface method
    // using its resolved template and the composed interface TypeSpec.
    CORINFO_VIRTUAL void embedGenericHandle(
            CORINFO_RESOLVED_TOKEN *        pResolvedToken,
            bool                            fEmbedParent, // `true` - embeds parent type handle of the field/method handle
            CORINFO_METHOD_HANDLE           callerHandle,
            CORINFO_GENERICHANDLE_RESULT *  pResult
            ) CORINFO_PURE;

    // Return information used to locate the exact enclosing type of the current method.
    // Used only to invoke .cctor method from code shared across generic instantiations
    //   !needsRuntimeLookup       statically known (enclosing type of method itself)
    //   needsRuntimeLookup:
    //      CORINFO_LOOKUP_THISOBJ     use vtable pointer of 'this' param
    //      CORINFO_LOOKUP_CLASSPARAM  use vtable hidden param
    //      CORINFO_LOOKUP_METHODPARAM use enclosing type of method-desc hidden param
    CORINFO_VIRTUAL void getLocationOfThisType(
            CORINFO_METHOD_HANDLE   context,
            CORINFO_LOOKUP_KIND*    pLookupKind
            ) CORINFO_PURE;

    // return the address of the PInvoke target. May be a fixup area in the
    // case of late-bound PInvoke calls.
    CORINFO_VIRTUAL void getAddressOfPInvokeTarget(
            CORINFO_METHOD_HANDLE   method,
            CORINFO_CONST_LOOKUP *  pLookup
            ) CORINFO_PURE;

    // Generate a cookie based on the signature to pass to INTOP_CALLI in the interpreter.
    CORINFO_VIRTUAL void* GetCookieForInterpreterCalliSig(
            CORINFO_SIG_INFO*   szMetaSig) CORINFO_PURE;

    // Gets a handle that is checked to see if the current method is
    // included in "JustMyCode"
    CORINFO_VIRTUAL CORINFO_JUST_MY_CODE_HANDLE getJustMyCodeHandle(
            CORINFO_METHOD_HANDLE           method,
            CORINFO_JUST_MY_CODE_HANDLE**   ppIndirection = NULL
            ) CORINFO_PURE;

    // Gets a method handle that can be used to correlate profiling data.
    // This is the IP of a native method, or the address of the descriptor struct
    // for IL.  Always guaranteed to be unique per process, and not to move. */
    CORINFO_VIRTUAL void GetProfilingHandle(
            bool                      *pbHookFunction,
            void                     **pProfilerHandle,
            bool                      *pbIndirectedHandles
            ) CORINFO_PURE;

    // Returns instructions on how to make the call. See code:CORINFO_CALL_INFO for possible return values.
    // Resolves the target and its signature. Call prepareCallLookup if a deferred
    // lookup survives optimization and needs to be materialized.
    CORINFO_VIRTUAL void getCallInfo(
            // Token info (in)
            CORINFO_RESOLVED_TOKEN * pResolvedToken,

            // Generics info (in)
            CORINFO_RESOLVED_TOKEN * pConstrainedResolvedToken,

            // Security info (in)
            CORINFO_METHOD_HANDLE   callerHandle,

            // Jit info (in)
            CORINFO_CALLINFO_FLAGS  flags,

            // out params
            CORINFO_CALL_INFO       *pResult
            ) CORINFO_PURE;

    // Complete a deferred lookup in place using the tokens and caller from getCallInfo.
    // On return the lookup is ready to materialize.
    CORINFO_VIRTUAL void prepareCallLookup(
            CORINFO_RESOLVED_TOKEN*       pResolvedToken,
            CORINFO_RESOLVED_TOKEN*       pConstrainedResolvedToken,
            CORINFO_METHOD_HANDLE         callerHandle,
            CORINFO_LOOKUP*               pLookup
            ) CORINFO_PURE;

    //------------------------------------------------------------------------------
    // getStaticFieldContent: returns true and the actual field's value if the given
    //    field represents a statically initialized readonly field of any type.
    //
    // Arguments:
    //    field                - field handle
    //    buffer               - buffer field's value will be stored to
    //    bufferSize           - size of buffer
    //    ignoreMovableObjects - ignore movable reference types or not
    //
    // Return Value:
    //    Returns true if field's constant value was available and successfully copied to buffer
    //
    CORINFO_VIRTUAL bool getStaticFieldContent(
            CORINFO_FIELD_HANDLE    field,
            uint8_t                *buffer,
            int                     bufferSize,
            int                     valueOffset = 0,
            bool                    ignoreMovableObjects = true
            ) CORINFO_PURE;

    CORINFO_VIRTUAL bool getObjectContent(
            CORINFO_OBJECT_HANDLE   obj,
            uint8_t*                buffer,
            int                     bufferSize,
            int                     valueOffset
            ) CORINFO_PURE;

    // If pIsSpeculative is NULL, return the class handle for the value of ref-class typed
    // static readonly fields, if there is a unique location for the static and the class
    // is already initialized.
    //
    // If pIsSpeculative is not NULL, fetch the class handle for the value of all ref-class
    // typed static fields, if there is a unique location for the static and the field is
    // not null.
    //
    // Set *pIsSpeculative true if this type may change over time (field is not readonly or
    // is readonly but class has not yet finished initialization). Set *pIsSpeculative false
    // if this type will not change.
    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getStaticFieldCurrentClass(
            CORINFO_FIELD_HANDLE    field,
            bool                   *pIsSpeculative = NULL
            ) CORINFO_PURE;

    // registers a vararg sig & returns a VM cookie for it (which can contain other stuff)
    CORINFO_VIRTUAL CORINFO_VARARGS_HANDLE getVarArgsHandle(
            CORINFO_SIG_INFO       *pSig,
            CORINFO_METHOD_HANDLE   methHnd,
            void                  **ppIndirection = NULL
            ) CORINFO_PURE;

    // Allocate a string literal on the heap and return a handle to it
    CORINFO_VIRTUAL InfoAccessType constructStringLiteral(
            CORINFO_MODULE_HANDLE   module,
            mdToken                 metaTok,
            void                  **ppValue
            ) CORINFO_PURE;

    CORINFO_VIRTUAL InfoAccessType emptyStringLiteral(
            void                  **ppValue
            ) CORINFO_PURE;

    // (static fields only) given that 'field' refers to thread local store,
    // return the ID (TLS index), which is used to find the beginning of the
    // TLS data area for the particular DLL 'field' is associated with.
    CORINFO_VIRTUAL uint32_t getFieldThreadLocalStoreID (
            CORINFO_FIELD_HANDLE    field,
            void                  **ppIndirection = NULL
            ) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_METHOD_HANDLE GetDelegateCtor(
            CORINFO_METHOD_HANDLE  methHnd,
            CORINFO_CLASS_HANDLE   clsHnd,
            CORINFO_METHOD_HANDLE  targetMethodHnd,
            DelegateCtorArgs *     pCtorData
            ) CORINFO_PURE;

    CORINFO_VIRTUAL void MethodCompileComplete(
            CORINFO_METHOD_HANDLE methHnd
            ) CORINFO_PURE;

    // Obtain tailcall help for the specified call site.
    CORINFO_VIRTUAL bool getTailCallHelpers(
            // The resolved token for the call. Can be null for calli.
            CORINFO_RESOLVED_TOKEN* callToken,

            // The signature at the callsite.
            CORINFO_SIG_INFO* sig,

            // Flags for the tailcall site.
            CORINFO_GET_TAILCALL_HELPERS_FLAGS flags,

            // The resulting help.
            CORINFO_TAILCALL_HELPERS* pResult
            ) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_METHOD_HANDLE getAsyncResumptionStub(void** entryPoint) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_CLASS_HANDLE getContinuationType(
        size_t dataSize,
        bool* objRefs,
        size_t objRefsSize
        ) CORINFO_PURE;

    // Optionally, convert calli to regular method call. This is for PInvoke argument marshalling.
    // On success, pResolvedToken->hMethod and pResolvedToken->hClass are set to the method
    // and class that should be called instead.
    CORINFO_VIRTUAL bool convertPInvokeCalliToCall(
            CORINFO_RESOLVED_TOKEN *    pResolvedToken,
            bool                        fMustConvert
            ) CORINFO_PURE;

    // Notify EE about intent to use or not to use instruction set in the method. Returns true if the instruction set is supported unconditionally.
    // preserveNegativeDependency requests that the absence of the instruction set be preserved as a prerequisite.
    CORINFO_VIRTUAL bool notifyInstructionSetUsage(
            CORINFO_InstructionSet      instructionSet,
            bool                        supportEnabled,
            bool                        preserveNegativeDependency
            ) CORINFO_PURE;

    // Notify EE that JIT needs an entry-point that is tail-callable.
    // This is used for AOT on x64 to support delay loaded fast tailcalls.
    // Normally the indirection cell is retrieved from the return address,
    // but for tailcalls, the contract is that JIT leaves the indirection cell in
    // a register during tailcall.
    CORINFO_VIRTUAL void updateEntryPointForTailCall(CORINFO_CONST_LOOKUP* entryPoint) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_WASM_TYPE_SYMBOL_HANDLE getWasmTypeSymbol(
        CorInfoWasmType*          types,
        size_t                    typesSize
        ) CORINFO_PURE;

    CORINFO_VIRTUAL CORINFO_METHOD_HANDLE getSpecialCopyHelper(CORINFO_CLASS_HANDLE type) CORINFO_PURE;
};

/**********************************************************************************/
#ifdef TARGET_64BIT
#define USE_PER_FRAME_PINVOKE_INIT
#endif

#endif // _COR_INFO_H_
