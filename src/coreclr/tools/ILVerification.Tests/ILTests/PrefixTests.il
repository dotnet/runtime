// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

.assembly extern System.Runtime
{
}

.assembly PrefixTests
{
}

.class interface public auto ansi abstract IStaticInterface
{
    .method public hidebysig newslot abstract virtual static void StaticAbstractMethod() cil managed
    {
    }

    .method public hidebysig newslot virtual static void StaticVirtualMethod() cil managed
    {
        ret
    }
}

.class public sequential ansi sealed beforefieldinit ImplStruct
       extends [System.Runtime]System.ValueType
       implements IStaticInterface
{
    .pack 0
    .size 1

    .method public hidebysig static void StaticAbstractMethod() cil managed
    {
        .override method void IStaticInterface::StaticAbstractMethod()
        ret
    }
}

.class public sequential ansi sealed beforefieldinit NonImplStruct
       extends [System.Runtime]System.ValueType
{
    .pack 0
    .size 1
}

.class public auto ansi sealed Int32Enum
       extends [System.Runtime]System.Enum
{
    .field public specialname rtspecialname int32 value__
}

.class public auto ansi beforefieldinit PrefixTestsType
       extends [System.Runtime]System.Object
{
    .class nested public auto ansi sealed NestedInt32Enum
           extends [System.Runtime]System.Enum
    {
        .field public specialname rtspecialname int32 value__
    }

    .method static public hidebysig void StaticMethod() cil managed
    {
        ret
    }

    .method static public hidebysig void ConstrainedCall.StaticAbstractOnConstrainedTypeParam_Valid<(IStaticInterface) T>() cil managed
    {
        constrained. !!T
        call    void IStaticInterface::StaticAbstractMethod()
        ret
    }

    .method static public hidebysig void ConstrainedCall.StaticAbstractOnImplStruct_Valid() cil managed
    {
        constrained. ImplStruct
        call    void IStaticInterface::StaticAbstractMethod()
        ret
    }

    .method static public hidebysig void ConstrainedCall.UnconstrainedTypeParam_Invalid_ConstrainedTypeNoInterfaceImpl<T>() cil managed
    {
        constrained. !!T
        call    void IStaticInterface::StaticAbstractMethod()
        ret
    }

    .method static public hidebysig void ConstrainedCall.NonImplStruct_Invalid_ConstrainedTypeNoInterfaceImpl() cil managed
    {
        constrained. NonImplStruct
        call    void IStaticInterface::StaticAbstractMethod()
        ret
    }

    .method static public hidebysig void ConstrainedCall.NonVirtualStaticMethod_Invalid_Constrained<(IStaticInterface) T>() cil managed
    {
        constrained. !!T
        call    void PrefixTestsType::StaticMethod()
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.UInt32OnInt32Pointer_Valid(int32& p) cil managed
    {
        ldarg.0
        constrained. [System.Runtime]System.UInt32
        callvirt instance string [System.Runtime]System.Object::ToString()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.EnumOnInt32Pointer_Valid(int32& p) cil managed
    {
        ldarg.0
        constrained. Int32Enum
        callvirt instance string [System.Runtime]System.Object::ToString()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.Int32OnEnumPointer_Valid(valuetype Int32Enum& p) cil managed
    {
        ldarg.0
        constrained. [System.Runtime]System.Int32
        callvirt instance string [System.Runtime]System.Object::ToString()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.ByteOnBoolPointer_Valid(bool& p) cil managed
    {
        ldarg.0
        constrained. [System.Runtime]System.Byte
        callvirt instance string [System.Runtime]System.Object::ToString()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.BoolOnBytePointer_Valid(uint8& p) cil managed
    {
        ldarg.0
        constrained. [System.Runtime]System.Boolean
        callvirt instance string [System.Runtime]System.Object::ToString()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.CharOnInt16Pointer_Valid(int16& p) cil managed
    {
        ldarg.0
        constrained. [System.Runtime]System.Char
        callvirt instance string [System.Runtime]System.Object::ToString()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.Int32OnInt16Pointer_Invalid_ConstrainedCallThisMismatch(int16& p) cil managed
    {
        ldarg.0
        constrained. [System.Runtime]System.Int32
        callvirt instance string [System.Runtime]System.Object::ToString()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.SingleOnInt32Pointer_Invalid_ConstrainedCallThisMismatch(int32& p) cil managed
    {
        ldarg.0
        constrained. [System.Runtime]System.Single
        callvirt instance string [System.Runtime]System.Object::ToString()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.NonImplStructOnImplStructPointer_Invalid_ConstrainedCallThisMismatch(valuetype ImplStruct& p) cil managed
    {
        ldarg.0
        constrained. NonImplStruct
        callvirt instance string [System.Runtime]System.Object::ToString()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.EnumMethodOnInt32Pointer_Valid(int32& p) cil managed
    {
        ldarg.0
        ldnull
        constrained. Int32Enum
        callvirt instance bool [System.Runtime]System.Enum::HasFlag(class [System.Runtime]System.Enum)
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.FamilyMethodNestedEnumOnInt32Pointer_Valid(int32& p) cil managed
    {
        ldarg.0
        constrained. PrefixTestsType/NestedInt32Enum
        callvirt instance object [System.Runtime]System.Object::MemberwiseClone()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.EnumMethodInt32OnEnumPointer_Invalid_StackUnexpected(valuetype Int32Enum& p) cil managed
    {
        ldarg.0
        ldnull
        constrained. [System.Runtime]System.Int32
        callvirt instance bool [System.Runtime]System.Enum::HasFlag(class [System.Runtime]System.Enum)
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.FamilyMethodInt32OnNestedEnumPointer_Invalid_MethodAccess(valuetype PrefixTestsType/NestedInt32Enum& p) cil managed
    {
        ldarg.0
        constrained. [System.Runtime]System.Int32
        callvirt instance object [System.Runtime]System.Object::MemberwiseClone()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.ObjectOnStringPointer_Invalid_ConstrainedCallThisMismatch(string& p) cil managed
    {
        ldarg.0
        constrained. [System.Runtime]System.Object
        callvirt instance string [System.Runtime]System.Object::ToString()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.FamilyMethodArrayOnArrayPointer_Invalid_MethodAccess(int32[]& p) cil managed
    {
        ldarg.0
        constrained. int32[]
        callvirt instance object [System.Runtime]System.Object::MemberwiseClone()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.FamilyMethodArrayOnInt32Pointer_Invalid_ConstrainedCallThisMismatch.MethodAccess(int32& p) cil managed
    {
        ldarg.0
        constrained. int32[]
        callvirt instance object [System.Runtime]System.Object::MemberwiseClone()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedCallvirt.Int32OnInt32Value_Invalid_ConstrainedCallWithNonByRefThis(int32 i) cil managed
    {
        ldarg.0
        constrained. [System.Runtime]System.Int32
        callvirt instance string [System.Runtime]System.Object::ToString()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedLdftn.StaticAbstractOnConstrainedTypeParam_Valid<(IStaticInterface) T>() cil managed
    {
        constrained. !!T
        ldftn  void IStaticInterface::StaticAbstractMethod()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedLdftn.StaticAbstractOnImplStruct_Valid() cil managed
    {
        constrained. ImplStruct
        ldftn  void IStaticInterface::StaticAbstractMethod()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedLdftn.UnconstrainedTypeParam_Invalid_ConstrainedTypeNoInterfaceImpl<T>() cil managed
    {
        constrained. !!T
        ldftn  void IStaticInterface::StaticAbstractMethod()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedLdftn.NonImplStruct_Invalid_ConstrainedTypeNoInterfaceImpl() cil managed
    {
        constrained. NonImplStruct
        ldftn  void IStaticInterface::StaticAbstractMethod()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedLdftn.NonVirtualStaticMethod_Invalid_Constrained<(IStaticInterface) T>() cil managed
    {
        constrained. !!T
        ldftn  void PrefixTestsType::StaticMethod()
        pop
        ret
    }

    .method static public hidebysig void ConstrainedLdftn.StaticAbstractDelegateOnTypeParam_Valid<(IStaticInterface) T>() cil managed
    {
        ldnull
        constrained. !!T
        ldftn   void IStaticInterface::StaticAbstractMethod()
        newobj  instance void [System.Runtime]System.Action::.ctor(object, native int)
        pop
        ret
    }

    .method static public hidebysig void ConstrainedLdftn.StaticVirtualDelegateOnTypeParam_Valid<(IStaticInterface) T>() cil managed
    {
        ldnull
        constrained. !!T
        ldftn   void IStaticInterface::StaticVirtualMethod()
        newobj  instance void [System.Runtime]System.Action::.ctor(object, native int)
        pop
        ret
    }

    .method static public hidebysig void Ldftn.StaticVirtualDelegateWithoutConstrained_Valid() cil managed
    {
        ldnull
        ldftn   void IStaticInterface::StaticVirtualMethod()
        newobj  instance void [System.Runtime]System.Action::.ctor(object, native int)
        pop
        ret
    }

    .method static public hidebysig void Ldftn.StaticAbstractWithoutConstrained_Invalid_CallAbstract() cil managed
    {
        ldftn   void IStaticInterface::StaticAbstractMethod()
        pop
        ret
    }

    .method static public hidebysig void Readonly.Ldelema_Valid() cil managed 
    {
        .locals init (int32[] V_0)

        //int[] array = new int[2];
        ldc.i4.2
        newarr [System.Runtime]System.Int32
        stloc.0
        ldloc.0
        // array[1].ToString();
        ldc.i4.1
        readonly. 
        ldelema    [System.Runtime]System.Int32
        call       instance string [System.Runtime]System.Int32::ToString()
        pop
        ret
    }

    .method static public hidebysig void Readonly.Ldelem_Invalid_ReadOnly() cil managed 
    {
        .locals init (int32[] V_0)

        //int[] array = new int[2];
        ldc.i4.2
        newarr [System.Runtime]System.Int32
        stloc.0
        ldloc.0
        ldc.i4.1
        
        readonly. 
        ldelem    [System.Runtime]System.Int32
        pop
        ret
    }

    .method static public hidebysig void Readonly.ArrayAddress_Valid() cil managed 
    {
        //int[,] array = new int[1, 1];
        ldc.i4.1
        ldc.i4.1
        newobj  instance void int32[0..., 0...]::.ctor(int32, int32)
        ldc.i4.0
        ldc.i4.0
        readonly. 
        call    instance int32& int32[0..., 0...]::Address(int32, int32)
        pop
        ret
    }

    .method static public hidebysig void Readonly.ArrayGet_Invalid_ReadonlyUnexpectedCallee() cil managed 
    {
        //int[,] array = new int[1, 1];
        ldc.i4.1
        ldc.i4.1
        newobj  instance void int32[0..., 0...]::.ctor(int32, int32)
        ldc.i4.0
        ldc.i4.0
        readonly. 
        call    instance int32 int32[0..., 0...]::Get(int32, int32)
        pop
        ret
    }

    .method static public hidebysig void Prefix.UnalignedAndVolatile_Valid() cil managed 
    {
        .locals init (int32& V_0, int32 V_1)
        // ref int x;
        // int y;
        // y = *x;
        ldloc.0
        volatile.
        unaligned. 4
        ldind.i4
        stloc.1
        ldloc.0
        unaligned. 1
        ldind.i4
        stloc.1
        ldloc.0
        unaligned. 2
        ldind.i4
        stloc.1
        ret
    }

    .method static public hidebysig void Prefix.InvalidUnalignedAlignment_Invalid_UnalignedAlignment() cil managed
    {
        .locals init (int32& V_0, int32 V_1)
        ldloc.0
        unaligned. 3
        ldind.i4
        stloc.1
        ret
    }

    .method static public hidebysig void Tail.FromTry_Invalid_TailCallInsideER.TailRet() cil managed 
    {
        .try
        {
            tail.
            call    void PrefixTestsType::StaticMethod()

            leave   MethodEnd
        }
        finally
        {
            endfinally
        }

    MethodEnd:
        ret
    }

    .method static public hidebysig void Tail.FollowedByRet_Valid() cil managed 
    {
        tail.
        call        void PrefixTestsType::StaticMethod()
        ret
    }

    .method static public hidebysig void Tail.NoRet_Invalid_TailRet.MethodFallthrough() cil managed 
    {
        tail.
        call        void PrefixTestsType::StaticMethod()
    }

    .method static public hidebysig void Tail.DoubleCall_Invalid_TailRet() cil managed 
    {
        tail.
        call        void PrefixTestsType::StaticMethod()
        call        void PrefixTestsType::StaticMethod()
        ret
    }

    .method static public hidebysig void Tail.BranchToRet_Valid() cil managed 
    {
        ldc.i4.0
        brfalse     MethodEnd

        tail.
        call        void PrefixTestsType::StaticMethod()

    MethodEnd:
        ret
    }

    .method static public hidebysig void Tail.ComplexBranchToRet_Valid() cil managed 
    {
        br          AfterTail

    TailCall:
        tail.
        call        void PrefixTestsType::StaticMethod()

    MethodEnd:
        ret

    AfterTail:
        ldc.i4.0
        brfalse     TailCall

        br          MethodEnd
    }

    .method static public hidebysig void Tail.BranchToNopRet_Invalid_TailRet() cil managed 
    {
        ldc.i4.0
        brfalse     MethodEnd

        tail.
        call        void PrefixTestsType::StaticMethod()

    MethodEnd:
        nop
        ret
    }

    .method static public hidebysig void Tail.Ret_Invalid_TailCall() cil managed 
    {
        tail.
        ret
    }
}
