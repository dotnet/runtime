;; Licensed to the .NET Foundation under one or more agreements.
;; The .NET Foundation licenses this file to you under the MIT license.

        .586
        .model  flat
        option  casemap:none
        .code

include AsmMacros.inc

EXTERN RhpCidResolve_Worker : PROC
EXTERN RhpCidResolve : PROC

EXTERN _g_pDispatchCache : DWORD

;; Dispatching version of RhpResolveInterfaceMethod
FASTCALL_FUNC RhpInterfaceDispatch, 0
ALTERNATE_ENTRY _RhpInterfaceDispatch

        ;; Trigger an AV if we're dispatching on a null this.
        ;; The exception handling infrastructure is aware of the fact that this is the first
        ;; instruction of RhpInterfaceDispatch and uses it to translate an AV here
        ;; to a NullReferenceException at the callsite.
        cmp     dword ptr [ecx], ecx

        ;; eax currently contains the indirection cell address.
        ;; Save ebx so we can use it as scratch for the MethodTable pointer.
        push    ebx
        mov     ebx, [ecx]              ;; load object's MethodTable
        cmp     dword ptr [eax], ebx    ;; is this the monomorphic MethodTable?
        jne     Hashtable

        pop     ebx
        mov     eax, [eax + 4]          ;; load the cached monomorphic resolved code address
        jmp     eax

      Hashtable:

        ;; ebx = MethodTable, eax = cell, ecx = this, edx = arg2
        ;; [esp] = saved ebx (from push before monomorphic check)
        ;; Look up the target in the dispatch cache hashtable (GenericCache<Key, nint>).
        push    esi
        push    edi
        push    ecx
        push    edx
        push    eax
        push    ebx

        ;; Stack layout from esp:
        ;; [esp+0]  = MethodTable
        ;; [esp+4]  = cell
        ;; [esp+8]  = arg2
        ;; [esp+12] = this
        ;; [esp+16] = saved edi
        ;; [esp+20] = saved esi
        ;; [esp+24] = saved ebx (from push before monomorphic check)

        ;; Load the _table field (Entry[]) from the cache struct.
        mov     edi, dword ptr [_g_pDispatchCache]
        mov     edi, dword ptr [edi]

        ;; Compute 32-bit hash from Key.GetHashCode():
        ;; hash = RotateLeft(dispatchCell, 16) ^ objectType
        ;; On 32-bit, IntPtr.GetHashCode() is identity.
        mov     ecx, eax
        rol     ecx, 10h
        xor     ecx, ebx

        ;; HashToBucket: bucket = ((uint)hash * 0x9E3779B9) >> hashShift
        imul    ebx, ecx, -1640531527
        movzx   ecx, byte ptr [edi + 8]
        shr     ebx, cl
        xor     ecx, ecx

      ProbeLoop:
        ;; Compute entry address: table + 8 + (index + 1) * 16
        lea     eax, [ebx + 1]
        shl     eax, 4
        lea     eax, [edi + eax + 8]

        ;; Read version snapshot before key comparison (seqlock protocol).
        mov     edx, dword ptr [eax]
        test    edx, 1
        jne     ProbeMiss

        ;; Compare key (dispatchCell, objectType)
        mov     esi, dword ptr [esp + 4]
        cmp     esi, dword ptr [eax + 4]
        jne     ProbeMiss
        mov     esi, dword ptr [esp]
        cmp     esi, dword ptr [eax + 8]
        jne     ProbeMiss

        ;; Read the cached code pointer, then re-verify the version has not changed.
        mov     esi, dword ptr [eax + 0Ch]
        cmp     edx, dword ptr [eax]
        jne     CacheMiss

        ;; Dispatch to cached target.
        mov     eax, esi
        add     esp, 8
        pop     edx
        pop     ecx
        pop     edi
        pop     esi
        pop     ebx
        jmp     eax

      ProbeMiss:
        ;; If version is zero the rest of the bucket is unclaimed - stop probing.
        test    edx, edx
        je      CacheMiss

        ;; Quadratic reprobe: i++; index = (index + i) & tableMask
        inc     ecx
        add     ebx, ecx
        mov     eax, dword ptr [edi + 4]
        add     eax, -2
        and     ebx, eax
        cmp     ecx, 8
        jl      ProbeLoop

      CacheMiss:
        add     esp, 4
        pop     eax
        pop     edx
        pop     ecx
        pop     edi
        pop     esi
        pop     ebx

        ;; Setup call to RhpInterfaceDispatchSlow
        push    ebp
        mov     ebp, esp
        push    eax                     ;; interface dispatch cell

        jmp     _RhpInterfaceDispatchSlow@0

FASTCALL_ENDFUNC

;; Resolve helper for the standard managed calling convention.
;; ecx = object instance, edx = dispatch cell, result returned in eax.
RhpDispatchResolve PROC public
ALTERNATE_ENTRY _RhpDispatchResolve

        ;; Load the MethodTable from the object instance in ecx.
        ;; Trigger an AV if we're dispatching on a null this.
        ;; The exception handling infrastructure is aware of the fact that this is the first
        ;; instruction of the dispatch stub and uses it to translate an AV here
        ;; to a NullReferenceException at the callsite.
        mov     eax, dword ptr [ecx]     ;; eax = MethodTable

        cmp     dword ptr [edx], eax     ;; is this the monomorphic MethodTable?
        jne     DispatchResolveHashtable

        mov     eax, dword ptr [edx + 4] ;; return cached monomorphic resolved code address
        ret

      DispatchResolveHashtable:

        ;; eax = MethodTable, ecx = this, edx = cell
        ;; Look up the target in the dispatch cache hashtable (GenericCache<Key, nint>).
        push    ebx
        push    esi
        push    edi
        push    ecx                      ;; save this
        push    edx                      ;; save cell
        push    eax                      ;; save MethodTable

        ;; Stack layout from esp:
        ;; [esp+0]  = MethodTable
        ;; [esp+4]  = cell
        ;; [esp+8]  = this
        ;; [esp+12] = saved edi
        ;; [esp+16] = saved esi
        ;; [esp+20] = saved ebx
        ;; [esp+24] = return address

        ;; Load the _table field (Entry[]) from the cache struct.
        mov     edi, dword ptr [_g_pDispatchCache]
        mov     edi, dword ptr [edi]

        ;; Compute 32-bit hash from Key.GetHashCode():
        ;; hash = RotateLeft(dispatchCell, 16) ^ objectType
        ;; On 32-bit, IntPtr.GetHashCode() is identity.
        mov     ecx, edx
        rol     ecx, 10h
        xor     ecx, eax

        ;; HashToBucket: bucket = ((uint)hash * 0x9E3779B9) >> hashShift
        imul    ebx, ecx, -1640531527
        movzx   ecx, byte ptr [edi + 8]
        shr     ebx, cl
        xor     ecx, ecx

      DispatchResolveProbeLoop:
        ;; Compute entry address: table + 8 + (index + 1) * 16
        lea     eax, [ebx + 1]
        shl     eax, 4
        lea     eax, [edi + eax + 8]

        ;; Read version snapshot before key comparison (seqlock protocol).
        mov     edx, dword ptr [eax]
        test    edx, 1
        jne     DispatchResolveProbeMiss

        ;; Compare key (dispatchCell, objectType)
        mov     esi, dword ptr [esp + 4]
        cmp     esi, dword ptr [eax + 4]
        jne     DispatchResolveProbeMiss
        mov     esi, dword ptr [esp]
        cmp     esi, dword ptr [eax + 8]
        jne     DispatchResolveProbeMiss

        ;; Read the cached code pointer, then re-verify the version has not changed.
        mov     esi, dword ptr [eax + 0Ch]
        cmp     edx, dword ptr [eax]
        jne     DispatchResolveCacheMiss

        ;; Return cached target.
        mov     eax, esi
        add     esp, 12                  ;; discard MethodTable, cell, this
        pop     edi
        pop     esi
        pop     ebx
        ret

      DispatchResolveProbeMiss:
        ;; If version is zero the rest of the bucket is unclaimed - stop probing.
        test    edx, edx
        je      DispatchResolveCacheMiss

        ;; Quadratic reprobe: i++; index = (index + i) & tableMask
        inc     ecx
        add     ebx, ecx
        mov     eax, dword ptr [edi + 4]
        add     eax, -2
        and     ebx, eax
        cmp     ecx, 8
        jl      DispatchResolveProbeLoop

      DispatchResolveCacheMiss:
        add     esp, 4                   ;; discard MethodTable
        pop     edx                      ;; cell
        pop     ecx                      ;; this
        pop     edi
        pop     esi
        pop     ebx
        jmp     RhpCidResolve_Worker

RhpDispatchResolve ENDP

;;
;; RhpInterfaceDispatchSlow
;;
;; Saves the argument registers, calls RhpCidResolve with the location of the 'this' argument to resolve the
;; interface dispatch cell and then jumps to the resolved target with the original arguments.
;;
;; INPUT:  ecx, edx, stack space two pops down: arguments as normal
;;         first register sized field on the stack is the interface dispatch cell, followed by the caller's EBP and
;;         the return address of the whole method. (This method cannot be called via a call instruction, it must be
;;         jumped to.) The fake entrypoint is in place to convince the stack walker this is a normal framed function.
;;
;;  NOTE! FOR CORRECTNESS THIS FUNCTION REQUIRES THAT ALL NON-LEAF MANAGED FUNCTIONS HAVE
;;        FRAME POINTERS, OR THE STACK WALKER CAN'T STACKWALK OUT OF HERE
;;
;; Frame layout is:
;;
;;   {StackPassedArgs}                           ChildSP+014     CallerSP+000
;;   {CallerRetaddr}                             ChildSP+010     CallerSP-004
;;   {CallerEBP}                                 ChildSP+00C     CallerSP-008
;;   {DispatchCell}                              ChildSP+008     CallerSP-00C
;;   {IntArgRegs (edx,ecx) (0x8 bytes)}          ChildSP+000     CallerSP-014
;;   {CalleeRetaddr}                             ChildSP-004     CallerSP-018
;;
;; NOTE: If the frame layout ever changes, the C++ InterfaceDispatchSlowStackFrame structure
;; must be updated as well.
;;
;; NOTE: The stack walker guarantees that conservative GC reporting will be applied to
;; everything between the base of the IntArgRegs and the top of the StackPassedArgs.
;;
FASTCALL_FUNC RhpInterfaceDispatchSlow_FAKE_ENTRY, 0
        ; Set up an ebp frame
        push        ebp
        mov         ebp, esp
        push eax
ALTERNATE_ENTRY _RhpInterfaceDispatchSlow@0
        push ecx
        push edx

        ;
        ; Call out to RhpCidResolve, while storing and reporting arguments to the GC.
        ;
        mov  edx, [ebp-4]    ; Get the interface dispatch cell
        lea  ecx, [ebp-8]    ; Get the location of the ecx ('this') value pushed above
        call RhpCidResolve

ALTERNATE_ENTRY _ReturnFromInterfaceDispatchSlow

        pop edx
        pop ecx
        add esp, 4
        pop ebp
        jmp eax

FASTCALL_ENDFUNC


end
