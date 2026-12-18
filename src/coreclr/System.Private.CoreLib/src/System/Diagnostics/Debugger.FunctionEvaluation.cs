// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.Diagnostics
{
    public static partial class Debugger
    {
        [StackTraceHidden]
        internal sealed partial class FunctionEvaluation
        {
            internal struct Context
            {
                internal IntPtr Evaluation;
                internal unsafe NativeArgument* Arguments;
                // Native array of possibly-interior pointers (conceptually a native array of elements of type 'object' or 'ref byte').
                // SAFETY: Must be GC protected.
                internal unsafe IntPtr* Interiors;
                // Native array of possibly-refs-to-possibly-interior pointers (conceptually a native array of elements of type 'ref object' or 'ref ref byte').
                // SAFETY: Must be GC protected.
                internal unsafe byte** Homes;
                // Native array of captured argument values.
                // Contains register value-type snapshots and GC handles.
                internal unsafe NativeCapturedArgument* CapturedArguments;
                internal unsafe void* TemporaryResultHandle;
                internal unsafe void** ResultByRefs;
                // Unboxed result data.
                // SAFETY: GC-containing data is rooted by debugger-owned storage or TemporaryResultHandle.
                internal unsafe void* ResultData;
                // GC Handle to result (if boxed).
                internal IntPtr ResultHandle;
                internal unsafe void* Assembly;
                internal unsafe byte* TypeArguments;
                internal unsafe void* EvaluationData;
                internal nuint StringSize;
                internal nuint ArrayRank;
                internal uint ArgumentCount;
                internal uint ParameterCount;
                internal EvaluationFlags Flags;
                internal uint MemberToken;
                internal uint GenericArgsCount;
                internal uint GenericArgsNodeCount;
                internal EvaluationKind Kind;
            }

            // Values must match DebuggerIPCE_FuncEvalType (DB_IPCE_FET_*) and native DebuggerFuncEvalKind.
            internal enum EvaluationKind : uint
            {
                Normal,
                NewObject,
                NewObjectNoConstructor,
                NewString,
                NewArray,
            }

            [Flags]
            internal enum EvaluationFlags : uint
            {
                NewObject = 1,
                ExternalResult = 2,
                ValueTypeResult = 4,
            }

            [Flags]
            internal enum ArgumentFlags : uint
            {
                Literal = 1,
                Handle = 2,
                Memory = 4,
                Register = 8,
            }

            internal struct NativeArgument
            {
                internal unsafe byte* Literal;
                internal unsafe byte* TypeData;
                internal uint ElementType;
                internal ArgumentFlags Flags;
                internal uint TypeNodeCount;

                internal readonly bool IsLiteral => (Flags & ArgumentFlags.Literal) != 0;
                internal readonly bool IsHandle => (Flags & ArgumentFlags.Handle) != 0;
                internal readonly bool HasMemory => (Flags & ArgumentFlags.Memory) != 0;
                internal readonly bool IsInRegister => !HasMemory && !IsLiteral;
                internal readonly CorElementType Type => (CorElementType)ElementType;
            }

            internal struct NativeCapturedArgument
            {
#if BIGENDIAN
                internal nuint High;
                internal nuint Low;
#else
                internal nuint Low;
                internal nuint High;
#endif
            }

            private struct Argument
            {
                internal NativeArgument Input;
                internal RuntimeType Type;
                // A ref return can keep this argument temporary alive after the managed entry returns.
                internal ulong Primitive;
                internal CorElementType SignatureType;
                internal bool IsByRef;
                internal bool IsTypedLocal;
                internal bool IsBoxedTemporary;
                internal bool UsesInterior;
                // The by-ref argument aliases its debugger-provided memory home, so mutations need no copy-back.
                internal bool UsesDirectHome;
            }

            private readonly unsafe Context* _context;
            private readonly unsafe void** _storage;
            private readonly MethodBase _method;
            private readonly RuntimeType _returnType;
            private readonly bool _hasThis;
            private readonly Argument[] _arguments;
            private readonly object?[] _objects;
            private readonly Dictionary<GCHandle, int> _handleAliasMap = [];
            private readonly InvokerEmitUtil.InvokeFunc_Debugger _invoke;
            internal bool IsNewObject()
            {
                // SAFETY: To be audited
                unsafe
                {
                    return (_context->Flags & EvaluationFlags.NewObject) != 0;
                }
            }

            private bool UsesExternalResult
            {
                get
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return (_context->Flags & EvaluationFlags.ExternalResult) != 0;
                    }
                }
            }

            private bool UsesValueTypeResult
            {
                get
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return (_context->Flags & EvaluationFlags.ValueTypeResult) != 0;
                    }
                }
            }

            [DebuggerHidden]
            internal static unsafe void Run(Context* context)
            {
                // SAFETY: To be audited
                unsafe
                {
                    switch (context->Kind)
                    {
                        case EvaluationKind.NewObjectNoConstructor:
                        case EvaluationKind.NewString:
                        case EvaluationKind.NewArray:
                            RunSimple(context);
                            return;
                        case EvaluationKind.Normal:
                        case EvaluationKind.NewObject:
                            break;
                        default:
                            throw new UnreachableException();
                    }
                }

                const int MaxStackArguments = 14;
                int argumentCount;
                // SAFETY: To be audited
                unsafe
                {
                    argumentCount = checked((int)context->ArgumentCount);
                }
                int storageCount = checked(argumentCount + 2);
                InlineArray16<IntPtr> inlineStorage = default;
                Span<IntPtr> storage = argumentCount <= MaxStackArguments
                    ? ((Span<IntPtr>)inlineStorage).Slice(0, storageCount)
                    : new IntPtr[storageCount];
                storage.Clear();

                fixed (IntPtr* address = storage)
                {
                    GCFrameRegistration registration;
                    // SAFETY: To be audited
                    unsafe
                    {
                        registration = new((void**)address, (uint)storageCount, areByRefs: true);
                    }
                    try
                    {
                        FunctionEvaluation funcEval;
                        // SAFETY: To be audited
                        unsafe
                        {
                            GCFrameRegistration.RegisterForGCReporting(&registration);
                            funcEval = new(context, (void**)address);
                        }
                        try
                        {
                            funcEval.Invoke();
                        }
                        finally
                        {
                            funcEval.CopyBackHandles();
                        }
                    }
                    finally
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            GCFrameRegistration.UnregisterForGCReporting(&registration);
                        }
                    }
                }
            }

            [DebuggerHidden]
            [UnconditionalSuppressMessage("AotAnalysis", "IL3050:RequiresDynamicCode",
                Justification = "Debugger function evaluation constructs arrays from the target's actual runtime types.")]
            private static unsafe void RunSimple(Context* context)
            {
                RuntimeType[] typeArguments;
                // SAFETY: To be audited
                unsafe
                {
                    typeArguments = ReadTypeArguments(
                        GetTypeData(context->TypeArguments, context->GenericArgsNodeCount),
                        checked((int)context->GenericArgsCount));
                }
                object? result;
                RuntimeType resultType;
                // SAFETY: To be audited
                unsafe
                {
                    switch (context->Kind)
                    {
                        case EvaluationKind.NewObjectNoConstructor:
                            resultType = ReadInstantiation(GetModule((nint)context->Assembly),
                                (int)context->MemberToken, typeArguments, allowUninstantiated: true);
                            if (resultType.ContainsGenericParameters)
                            {
                                throw new ArgumentException(SR.Argument_InvalidGenericArg);
                            }

                            ValidateConstructorType(resultType);
                            InitializeType(resultType);
                            PrepareResult(context, new QCallTypeHandle(ref resultType));
                            if (resultType.IsByRefLike)
                            {
                                return;
                            }

                            // Initialization is explicit: raw allocation must not initialize additional base types
                            // or substitute Nullable<T>'s underlying type.
                            result = resultType.IsAbstract ? null :
                                RuntimeTypeHandle.AllocNoChecks(resultType.GetNativeTypeHandle().AsMethodTable());
                            GC.KeepAlive(resultType);
                            break;

                        case EvaluationKind.NewString:
                            result = context->EvaluationData is null || context->StringSize == 0
                                ? string.Empty
                                : new string((char*)context->EvaluationData, 0,
                                    checked((int)(context->StringSize / sizeof(char))));
                            resultType = (RuntimeType)typeof(string);
                            PrepareResult(context, new QCallTypeHandle(ref resultType));
                            break;

                        case EvaluationKind.NewArray:
                            if (context->ArrayRank > 1)
                            {
                                throw new RankException(SR.Rank_MultiDimNotSupported);
                            }
                            if (typeArguments.Length != 1)
                            {
                                throw new ArgumentException(SR.Argument_InvalidGenericArg);
                            }

                            RuntimeType elementType = typeArguments[0];
                            CorElementType element = elementType.GetCorElementType();
                            if ((element < CorElementType.ELEMENT_TYPE_BOOLEAN || element > CorElementType.ELEMENT_TYPE_R8) &&
                                !IsObject(element))
                            {
                                throw new ArgumentOutOfRangeException(null, SR.ArgumentOutOfRange_Enum);
                            }

                            // The debugger allocation protocol narrows the native-sized dimension to DWORD.
                            int length = unchecked((int)(uint)*(nuint*)context->EvaluationData);
                            if (length < 0)
                            {
                                throw new OverflowException();
                            }

                            result = Array.CreateInstance(elementType, length);
                            resultType = (RuntimeType)result.GetType();
                            PrepareResult(context, new QCallTypeHandle(ref resultType));
                            break;

                        default:
                            throw new UnreachableException();
                    }
                }

                // SAFETY: To be audited
                unsafe
                {
                    context->ResultHandle = GCHandle.ToIntPtr(GCHandle.Alloc(result));
                }
            }

            private static void ValidateConstructorType(RuntimeType type)
            {
                if (type.IsInterface)
                {
                    throw new MemberAccessException(SR.Acc_CreateInterface);
                }
                if (type == typeof(string))
                {
                    throw new ArgumentException(SR.Argument_NoUninitializedStrings);
                }
            }

            [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2059:UnrecognizedReflectionPattern",
                Justification = "The debugger explicitly requests initialization of a runtime type from the target.")]
            private static void InitializeType(RuntimeType type) =>
                RuntimeHelpers.RunClassConstructor(type.TypeHandle);

            [DebuggerHidden]
            [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
                Justification = "The debugger supplies the MethodDef token and runtime generic arguments from the target's loaded metadata.")]
            [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2055:UnrecognizedReflectionPattern",
                Justification = "The debugger supplies the target's actual runtime generic arguments.")]
            private static unsafe MethodBase GetMethod(Context* context, RuntimeType[] typeArguments, out RuntimeType declaringType)
            {
                MethodBase? method;
                // SAFETY: To be audited
                unsafe
                {
                    RuntimeModule module = GetModule((nint)context->Assembly);
                    method = module.ResolveMethod((int)context->MemberToken);
                }
                Debug.Assert(method is RuntimeMethodInfo or RuntimeConstructorInfo);
                declaringType = RuntimeMethodHandle.GetDeclaringType((IRuntimeMethodInfo)method);
                int classArgumentCount = declaringType.IsGenericType ? declaringType.GetGenericArguments().Length : 0;
                int methodArgumentCount = method.IsGenericMethod ? method.GetGenericArguments().Length : 0;
                if (classArgumentCount + methodArgumentCount != typeArguments.Length)
                {
                    throw new TargetParameterCountException();
                }

                if (classArgumentCount != 0)
                {
                    declaringType = (RuntimeType)declaringType.MakeGenericType(typeArguments[..classArgumentCount]);
                }
                if (methodArgumentCount != 0)
                {
                    IRuntimeMethodInfo owner = (IRuntimeMethodInfo)method;
                    RuntimeType[] methodArguments = typeArguments[classArgumentCount..];
                    RuntimeMethodHandleInternal handle = RuntimeMethodHandle.GetStubIfNeeded(
                        IRuntimeMethodInfo.GetValue(owner), declaringType, methodArguments);
                    method = RuntimeType.GetMethodBase(declaringType, handle);
                    Debug.Assert(method is not null);
                    GC.KeepAlive(owner);
                    GC.KeepAlive(methodArguments);
                }
                else if (classArgumentCount != 0)
                {
                    method = (MethodBase)declaringType.GetMemberWithSameMetadataDefinitionAs(method);
                }
                if (method.ContainsGenericParameters)
                {
                    throw new ArgumentException(SR.Argument_InvalidGenericArg);
                }

                // SAFETY: To be audited
                unsafe
                {
                    if (context->Kind == EvaluationKind.NewObject)
                    {
                        ValidateConstructorType(declaringType);
                        if (!method.IsConstructor)
                        {
                            throw new ArgumentException(SR.Arg_TargetMethodNotConstructor);
                        }
                    }
                }

                InitializeType(declaringType);
                // SAFETY: To be audited
                unsafe
                {
                    context->ParameterCount = (uint)method.GetParametersAsSpan().Length;
                }
                return method;
            }

            [DebuggerHidden]
            private unsafe FunctionEvaluation(Context* context, void** storage)
            {
                int argumentCount;
                RuntimeType declaringType;
                MethodBase method;
                // SAFETY: To be audited
                unsafe
                {
                    _context = context;
                    _storage = storage;
                    argumentCount = checked((int)context->ArgumentCount);
                    _arguments = new Argument[argumentCount];

                    // Resolve the target only after capturing values; resolution can run its class initializer.
                    CapturePrimitiveArguments();
                    RuntimeType[] typeArguments = ReadTypeArguments(
                        GetTypeData(context->TypeArguments, context->GenericArgsNodeCount),
                        checked((int)context->GenericArgsCount));
                    method = GetMethod(context, typeArguments, out declaringType);
                    Debug.Assert(!IsNewObject() || method is RuntimeConstructorInfo);

                    Debug.Assert((ulong)context->ArgumentCount + (IsNewObject() ? 1UL : 0UL) ==
                        (ulong)context->ParameterCount + (method.IsStatic ? 0UL : 1UL));
                }

                _method = method;
                _hasThis = !method.IsStatic && !IsNewObject();
                _objects = new object?[argumentCount];

                if (_hasThis)
                {
                    NativeArgument input = _arguments[0].Input;
                    if (!IsObject(input.Type) && input.Type != CorElementType.ELEMENT_TYPE_VALUETYPE)
                    {
                        throw new ArgumentOutOfRangeException(null, SR.ArgumentOutOfRange_Enum);
                    }

                    PrepareArgument(0, declaringType, isByRef: false);
                    ValidateThis(declaringType, method);
                }
                RuntimeType returnType = method is RuntimeMethodInfo methodInfo
                    ? (RuntimeType)methodInfo.ReturnType
                    : IsNewObject() ? (RuntimeType)method.DeclaringType! : (RuntimeType)typeof(void);
                // SAFETY: To be audited
                unsafe
                {
                    PrepareResult(context, new QCallTypeHandle(ref returnType));
                }

                ReadOnlySpan<ParameterInfo> parameters = method.GetParametersAsSpan();
                for (int i = 0; i < parameters.Length; i++)
                {
                    RuntimeType parameterType = (RuntimeType)parameters[i].ParameterType;
                    bool isByRef = parameterType.IsByRef;
                    PrepareArgument(i + (_hasThis ? 1 : 0),
                        isByRef ? (RuntimeType)parameterType.GetElementType()! : parameterType, isByRef);
                }

                _returnType = returnType;

                _invoke = method is RuntimeMethodInfo runtimeMethodInfo
                    ? runtimeMethodInfo.Invoker.GetDebuggerInvokeDelegate()
                    : ((RuntimeConstructorInfo)method).GetDebuggerInvokeDelegate();
            }

            [DebuggerHidden]
            internal void Invoke()
            {
                int resultSlot;
                // SAFETY: To be audited
                unsafe
                {
                    resultSlot = checked((int)_context->ParameterCount + 1);
                }
                bool returnsObject = IsObject(_returnType.GetCorElementType());
                object? resultObject = null;
                if (UsesExternalResult || UsesValueTypeResult)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        SetStorage(resultSlot, ref *(byte*)_context->ResultData);
                    }
                }
                else if (returnsObject)
                {
                    SetStorage(resultSlot, ref resultObject);
                }
                else if (_returnType.IsByRef)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        SetStorage(resultSlot, ref *(byte*)_context->ResultByRefs);
                    }
                }
                else if (_returnType != typeof(void))
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        SetStorage(resultSlot, ref *(byte*)_context->ResultData);
                    }
                }
                bool abstractNewObject = IsNewObject() && _returnType.IsAbstract;
                object? newObject;
                // SAFETY: To be audited
                unsafe
                {
                    newObject = abstractNewObject ? null : _invoke(this, _storage);
                }
                if (UsesValueTypeResult)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        ref byte source = ref *(byte*)_context->ResultData;
                        resultObject = CastHelpers.Box(_returnType.GetNativeTypeHandle().AsMethodTable(), ref source);
                    }
                }
                else if (IsNewObject() && !UsesExternalResult)
                {
                    resultObject = newObject;
                    Debug.Assert(resultObject is not null || abstractNewObject);
                }

                // Matches native's boxing-policy computation (DebuggerEval::m_retValueBoxing) so the
                // completion step in funceval.cpp can tell what, if anything, it should publish.
                bool boxed = !UsesExternalResult &&
                    (IsNewObject() || UsesValueTypeResult);
                if (boxed || returnsObject)
                {
                    // Allocate a GC handle for the boxed result object.
                    // SAFETY: To be audited
                    unsafe
                    {
                        _context->ResultHandle = GCHandle.ToIntPtr(GCHandle.Alloc(resultObject));
                    }
                }

                GC.KeepAlive(_method);
            }

            private void PrepareArgument(int index, RuntimeType type, bool isByRef)
            {
                ref Argument argument = ref _arguments[index];
                NativeArgument input = argument.Input;
                argument.Type = type;
                argument.IsByRef = isByRef;
                argument.SignatureType = type.IsEnum
                    ? ((RuntimeType)type.GetEnumUnderlyingType()).GetCorElementType()
                    : type.GetCorElementType();
                int slot = index + (_hasThis ? 0 : 1);
                bool isThis = index == 0 && _hasThis;

                // input.Type describes the debugger's transport representation, not the signature type.
                // Boxed value types arrive as objects; Nullable<T> specifically arrives as null or boxed T,
                // so materialize a true nullable box when mutable Nullable<T> storage is required.
                // A debugger handle is not a writable nullable home: mutations remain in this temporary
                // and are not copied back to the handle's target.
                if (IsObject(input.Type))
                {
                    object? value = ReadObject(index);
                    if (type.IsValueType)
                    {
                        if (type.IsNullableOfT)
                        {
                            if (!isThis || value is null || value.GetType() != type)
                            {
                                if (value is not null)
                                {
                                    Type valueType = value.GetType();
                                    if (valueType != type && !valueType.IsEquivalentTo(Nullable.GetUnderlyingType(type)))
                                    {
                                        throw new ArgumentException(SR.Argument_BadObjRef);
                                    }
                                }

                                value = RuntimeMethodHandle.ReboxToNullable(value, type);
                            }
                        }
                        else if (value is null)
                        {
                            throw new ArgumentNullException();
                        }
                        else if (!value.GetType().IsValueType)
                        {
                            throw new ArgumentException(SR.Argument_BadObjRef);
                        }

                        Debug.Assert(value is not null);
                        _objects[index] = value;
                        SetStorage(slot, ref value.GetRawData());
                    }
                    else
                    {
                        _objects[index] = value;
                        if (input.IsHandle && isByRef)
                        {
                            // Ensure that we are correctly preserving aliasing for by-ref object handle arguments
                            // where the same handle is passed as different arguments.
                            // COMPAT: This is only for reference-type object handles, not value type object handles.
                            // Value-type object handles mutate the underlying box directly.
                            nuint handleValue;
                            // SAFETY: To be audited
                            unsafe
                            {
                                handleValue = _context->CapturedArguments[index].Low;
                            }
                            GCHandle handle = GCHandle.FromIntPtr((nint)handleValue);
                            if (!_handleAliasMap.TryGetValue(handle, out int aliasIndex))
                            {
                                aliasIndex = index;
                                _handleAliasMap[handle] = aliasIndex;
                            }
                            Debug.Assert(ReferenceEquals(_objects[aliasIndex], value), "The same GC handle passed in two parameters should point to the same object when read from both parameters.");
                            SetStorage(slot, ref _objects[aliasIndex]);
                        }
                        else
                        {
                            SetStorage(slot, ref _objects[index]);
                        }
                    }

                    return;
                }

                if (input.Type == CorElementType.ELEMENT_TYPE_VALUETYPE)
                {
                    if (!type.IsValueType && (isThis || !isByRef))
                    {
                        RuntimeType actualType;
                        // SAFETY: To be audited
                        unsafe
                        {
                            actualType = ReadTypeArguments(GetTypeData(input.TypeData, input.TypeNodeCount), 1)[0];
                        }
                        if (!actualType.IsValueType)
                        {
                            throw new ArgumentException(SR.Argument_BadObjRef);
                        }

                        object? value;
                        if (input.HasMemory)
                        {
                            value = actualType.Box(ref (ReadByteRef(index)));
                        }
                        else
                        {
                            if (actualType.IsByRefLike)
                            {
                                throw new NotSupportedException(SR.NotSupported_ByRefLike);
                            }

                            // SAFETY: To be audited
                            unsafe
                            {
                                value = actualType.Box(ref ReadCapturedArgument(index,
                                    actualType.GetNativeTypeHandle().AsMethodTable()->GetNumInstanceFieldBytes()));
                            }
                        }

                        if (isThis && value is null)
                        {
                            throw new ArgumentNullException();
                        }

                        _objects[index] = value;
                        SetStorage(slot, ref _objects[index]);
                    }
                    else if (input.HasMemory)
                    {
                        if (type.IsByRefLike && !isByRef && !isThis)
                        {
                            // Copy by-value ref structs into an exact managed local so their byrefs
                            // are reported by normal JIT GC info throughout the evaluated call.
                            argument.IsTypedLocal = true;
                        }
                        else
                        {
                            SetStorage(slot, ref ReadByteRef(index));
                        }
                    }
                    else
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            if (!type.IsValueType || type.GetNativeTypeHandle().AsMethodTable()->GetNumInstanceFieldBytes() > sizeof(NativeCapturedArgument))
                            {
                                throw new ArgumentException(SR.Argument_BadObjRef);
                            }
                        }

                        if (type.IsByRefLike)
                        {
                            // The emitted local, not a native byte copy or a heap box, owns its ref fields.
                            argument.IsTypedLocal = true;
                        }
                        else
                        {
                            object temporary;
                            // SAFETY: To be audited
                            unsafe
                            {
                                ref byte source = ref ReadCapturedArgument(index,
                                    type.GetNativeTypeHandle().AsMethodTable()->GetNumInstanceFieldBytes());
                                if (type.IsNullableOfT)
                                {
                                    temporary = RuntimeMethodHandle.BoxToNullable(ref source, type);
                                }
                                else
                                {
                                    temporary = type.Box(ref source)!;
                                }
                            }

                            _objects[index] = temporary;
                            argument.IsBoxedTemporary = true;
                            SetStorage(slot, ref temporary.GetRawData());
                        }
                    }

                    return;
                }

                bool pointerSizedInteger = IntPtr.Size == sizeof(long)
                    ? input.Type is CorElementType.ELEMENT_TYPE_I8 or CorElementType.ELEMENT_TYPE_U8
                    : input.Type is CorElementType.ELEMENT_TYPE_I4 or CorElementType.ELEMENT_TYPE_U4;
                if (isByRef && input.HasMemory && !input.IsLiteral && !input.IsHandle &&
                    input.Type == argument.SignatureType)
                {
                    argument.UsesDirectHome = true;
                    // SAFETY: To be audited
                    unsafe
                    {
                        SetStorage(slot, ref *_context->Homes[index]);
                    }
                }
                else if (pointerSizedInteger && IsObject(argument.SignatureType))
                {
                    _objects[index] = ReadObject(index);
                    argument.UsesInterior = true;
                    SetStorage(slot, ref _objects[index]);
                }
                else
                {
                    ulong value = argument.Primitive;
                    if (!input.IsInRegister && !input.IsHandle &&
                        argument.SignatureType == CorElementType.ELEMENT_TYPE_BOOLEAN)
                    {
                        value = NormalizeBoolValue(value);
                    }

                    argument.Primitive = 0;
                    Span<byte> primitive = MemoryMarshal.AsBytes(
                        MemoryMarshal.CreateSpan(ref argument.Primitive, 1));
                    WritePrimitive(primitive[..GetPrimitiveSize(argument.SignatureType)], value);
                    SetStorage(slot, ref argument.Primitive);
                }
            }

            private void ValidateThis(RuntimeType declaringType, MethodBase method)
            {
                if (declaringType.IsValueType)
                {
                    return;
                }

                object? thisArg = _objects[0];

                if (thisArg is null)
                {
                    throw new NullReferenceException(SR.NullReference_This);
                }

                if (declaringType.IsInstanceOfType(thisArg))
                {
                    // If the receiver is assignable to the declaring type, the call is valid.
                    return;
                }

                if (declaringType == typeof(SZArrayHelper) && thisArg.GetType().IsSZArray)
                {
                    // SZArrayHelper methods are invoked with array "this" parameters by design.
                    return;
                }

                if (!method.IsVirtual
                    && declaringType.IsInterface
                    && declaringType.IsDefined(typeof(DynamicInterfaceCastableImplementationAttribute)))
                {
                    // When calling a non-virtual method on a DynamicInterfaceCastableImplementation-attributed interface type,
                    // the receiver may not be assignable to the interface type
                    // (as it's only assignable to the type this interface is an implementation of).
                    return;
                }

                throw new ArgumentException(SR.Argument_CORDBBadMethod);
            }

            [DebuggerHidden]
            internal bool UsesTypedArgument(int slot)
            {
                int index = slot + (_hasThis ? 0 : -1);
                return _arguments[index].IsTypedLocal;
            }

            [DebuggerHidden]
            internal void InitializeTypedArgument<T>(int slot, [UnscopedRef] ref T storage)
                where T : allows ref struct
            {
                int index = slot + (_hasThis ? 0 : -1);
                ref Argument argument = ref _arguments[index];
                Debug.Assert(argument.IsTypedLocal);
                Debug.Assert(argument.Input.HasMemory || sizeof(T) <= sizeof(NativeCapturedArgument));
                ref byte source = ref (argument.Input.HasMemory
                    ? ref ReadByteRef(index)
                    : ref ReadCapturedArgument(index, (uint)sizeof(T)));
                storage = Unsafe.As<byte, T>(ref source);
                SetStorage(slot, ref storage);
            }

            [DebuggerHidden]
            internal void CopyBackTypedArgument<T>(int slot, ref T storage)
                where T : allows ref struct
            {
                int index = slot + (_hasThis ? 0 : -1);
                Debug.Assert(_arguments[index].IsTypedLocal);
                WriteArgument(index, ref Unsafe.As<T, byte>(ref storage), (uint)sizeof(T));
            }

            [DebuggerHidden]
            internal bool NeedsCopyBack(int slot)
            {
                Debug.Assert(slot > 0);
                int index = slot + (_hasThis ? 0 : -1);
                ref Argument argument = ref _arguments[index];
                NativeArgument input = argument.Input;
                Debug.Assert(argument.IsByRef);
                if (argument.UsesDirectHome)
                {
                    return false;
                }

                if (input.IsHandle)
                {
                    // COMPAT: We copy handle-backed reference types in a finally in case the invoke throws
                    // an exception during the func-eval.
                    return false;
                }

                return argument.IsBoxedTemporary || IsObject(input.Type) ||
                    input.Type != CorElementType.ELEMENT_TYPE_VALUETYPE;
            }

            [DebuggerHidden]
            internal void CopyBackArgument(int slot)
            {
                Debug.Assert(NeedsCopyBack(slot));
                int index = slot + (_hasThis ? 0 : -1);
                ref Argument argument = ref _arguments[index];
                NativeArgument input = argument.Input;
                if (argument.IsBoxedTemporary)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        WriteArgument(index, ref _objects[index]!.GetRawData(),
                            argument.Type.GetNativeTypeHandle().AsMethodTable()->GetNumInstanceFieldBytes());
                    }
                }
                // Convert mutable value-type storage back to the debugger's object representation.
                // This path is an object-reference home, not a debugger handle. Nullable<T> is
                // normalized to null or boxed T before replacing that home.
                else if (IsObject(input.Type))
                {
                    Debug.Assert(!input.IsHandle);
                    _objects[index] = RuntimeMethodHandle.ReboxFromNullable(_objects[index]);
                    WriteObjectArgument(index, ref _objects[index]);
                }
                else
                {
                    Debug.Assert(input.Type != CorElementType.ELEMENT_TYPE_VALUETYPE);
                    if (argument.UsesInterior)
                    {
                        WriteObjectArgument(index, ref _objects[index]);
                    }
                    else
                    {
                        Span<byte> primitive = MemoryMarshal.AsBytes(
                            MemoryMarshal.CreateSpan(ref argument.Primitive, 1));
                        primitive = primitive[..GetPrimitiveSize(argument.SignatureType)];
                        WriteArgument(index, ref MemoryMarshal.GetReference(primitive), (uint)primitive.Length);
                    }
                }
            }

            private void CopyBackHandles()
            {
                foreach (KeyValuePair<GCHandle, int> entry in _handleAliasMap)
                {
                    GCHandle handle = entry.Key;
                    handle.Target = _objects[entry.Value];
                }
            }

            private void SetStorage<T>(int slot, [UnscopedRef] ref T value)
                where T : allows ref struct
            {
                // SAFETY: To be audited
                unsafe
                {
                    *(ByReference*)(_storage + slot) = new(ref Unsafe.As<T, byte>(ref value));
                }
            }

            private ref byte ReadByteRef(int index)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ref *(byte*)_context->Interiors[index];
                }
            }

            private object? ReadObject(int index)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.As<IntPtr, object>(ref _context->Interiors[index]);
                }
            }

            private ref byte ReadCapturedArgument(int index, uint size)
            {
                Debug.Assert(size <= sizeof(NativeCapturedArgument));
                // SAFETY: To be audited
                unsafe
                {
                    byte* address = (byte*)(_context->CapturedArguments + index);
#if BIGENDIAN
                    address += sizeof(NativeCapturedArgument) - size;
#endif
                    return ref *address;
                }
            }

            private void CapturePrimitiveArguments()
            {
                for (int i = 0; i < _arguments.Length; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        _arguments[i].Input = _context->Arguments[i];
                    }
                    NativeArgument input = _arguments[i].Input;
                    if (!IsObject(input.Type) && input.Type != CorElementType.ELEMENT_TYPE_VALUETYPE)
                    {
                        _arguments[i].Primitive = ReadPrimitive((uint)i, input);
                    }
                }
            }

            private ulong ReadPrimitive(uint index, NativeArgument input)
            {
                int size = GetPrimitiveSize(input.Type);
                if (size == 0)
                {
                    throw new ArgumentException(SR.Argument_BadObjRef);
                }

                if (input.IsHandle)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return _context->CapturedArguments[index].Low;
                    }
                }

                if (input.IsInRegister)
                {
                    ulong value;
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (ReadPrimitiveRegister(_context, index, out value) == 0)
                        {
                            throw new ArgumentNullException();
                        }
                    }

                    return value;
                }

                // SAFETY: To be audited
                unsafe
                {
                    ref byte source = ref (input.IsLiteral
                        ? ref *input.Literal
                        : ref *_context->Homes[index]);
                    return ReadPrimitive(ref source, size);
                }
            }

            private static ulong ReadPrimitive(ref byte source, int size)
            {
                ReadOnlySpan<byte> bytes = MemoryMarshal.CreateReadOnlySpan(ref source, size);
                return size switch
                {
                    1 => source,
                    2 => BitConverter.ToUInt16(bytes),
                    4 => BitConverter.ToUInt32(bytes),
                    8 => BitConverter.ToUInt64(bytes),
                    _ => throw new ArgumentException(SR.Argument_BadObjRef),
                };
            }

            private static void WritePrimitive(Span<byte> destination, ulong value)
            {
                bool written;
                switch (destination.Length)
                {
                    case 1:
                        destination[0] = (byte)value;
                        return;
                    case 2:
                        written = BitConverter.TryWriteBytes(destination, (ushort)value);
                        break;
                    case 4:
                        written = BitConverter.TryWriteBytes(destination, (uint)value);
                        break;
                    case 8:
                        written = BitConverter.TryWriteBytes(destination, value);
                        break;
                    default:
                        throw new ArgumentException(SR.Argument_BadObjRef);
                }
                Debug.Assert(written);
            }

            private static ulong NormalizeBoolValue(ulong value) => value == 0 ? 0UL : 1UL;

            private static int GetPrimitiveSize(CorElementType type) => type switch
            {
                CorElementType.ELEMENT_TYPE_BOOLEAN or CorElementType.ELEMENT_TYPE_I1 or CorElementType.ELEMENT_TYPE_U1 => 1,
                CorElementType.ELEMENT_TYPE_CHAR or CorElementType.ELEMENT_TYPE_I2 or CorElementType.ELEMENT_TYPE_U2 => 2,
                CorElementType.ELEMENT_TYPE_I4 or CorElementType.ELEMENT_TYPE_U4 or CorElementType.ELEMENT_TYPE_R4 => 4,
                CorElementType.ELEMENT_TYPE_I8 or CorElementType.ELEMENT_TYPE_U8 or CorElementType.ELEMENT_TYPE_R8 => 8,
                CorElementType.ELEMENT_TYPE_I or CorElementType.ELEMENT_TYPE_U or
                CorElementType.ELEMENT_TYPE_PTR or CorElementType.ELEMENT_TYPE_FNPTR => IntPtr.Size,
                _ => 0,
            };

            private static bool IsObject(CorElementType type) => type is
                CorElementType.ELEMENT_TYPE_CLASS or CorElementType.ELEMENT_TYPE_OBJECT or
                CorElementType.ELEMENT_TYPE_STRING or CorElementType.ELEMENT_TYPE_ARRAY or CorElementType.ELEMENT_TYPE_SZARRAY;

            private void WriteArgument(int index, ref byte value, uint size)
            {
                Debug.Assert(size <= sizeof(NativeCapturedArgument));
                ref Argument argument = ref _arguments[index];
                NativeArgument input = argument.Input;
                if (input.IsInRegister)
                {
                    fixed (byte* address = &value)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            WriteRegister(_context, (uint)index, address, size);
                        }
                    }
                    return;
                }

                if (input.IsHandle || input.Type == CorElementType.ELEMENT_TYPE_VALUETYPE)
                {
                    // These arguments were passed using their original storage.
                    return;
                }

                Debug.Assert(!IsObject(input.Type) && !argument.UsesInterior);
                ulong bits = ReadPrimitive(ref value, checked((int)size));

                if (input.IsLiteral)
                {
                    // Update the eval's private buffer, not the debugger's detached value.
                    // SAFETY: To be audited
                    unsafe
                    {
                        Span<byte> literal = new(input.Literal, sizeof(ulong));
                        literal.Clear();
                        WritePrimitive(literal[..GetPrimitiveSize(input.Type)], bits);
                    }
                    return;
                }

                if (input.Type == CorElementType.ELEMENT_TYPE_BOOLEAN)
                {
                    bits = NormalizeBoolValue(bits);
                }
                // SAFETY: To be audited
                unsafe
                {
                    ref byte destination = ref *_context->Homes[index];
                    WritePrimitive(MemoryMarshal.CreateSpan(ref destination, GetPrimitiveSize(input.Type)), bits);
                }
            }

            private void WriteObjectArgument(int index, ref object? value)
            {
                ref Argument argument = ref _arguments[index];
                NativeArgument input = argument.Input;
                Debug.Assert(IsObject(input.Type) || argument.UsesInterior);
                if (input.IsInRegister)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        WriteObjectRegister(_context, (uint)index, ObjectHandleOnStack.Create(ref value));
                    }
                    return;
                }

                if (input.IsHandle)
                {
                    // The argument used the handle's object-reference slot directly.
                    return;
                }

                if (input.IsLiteral)
                {
                    // Update the eval's private buffer, not the debugger's detached value.
                    // SAFETY: To be audited
                    unsafe
                    {
                        Span<byte> literal = new(input.Literal, sizeof(ulong));
                        literal.Clear();
#pragma warning disable CS8500
                        *(object?*)input.Literal = value;
                    }
#pragma warning restore CS8500
                    return;
                }

                // SAFETY: To be audited
                unsafe
                {
                    ref byte destination = ref *_context->Homes[index];
                    Unsafe.As<byte, object?>(ref destination) = value;
                }
            }

            [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
            [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "DebugDebugger_PrepareFuncEvalResult")]
            private static unsafe partial void PrepareResult(Context* context, QCallTypeHandle resultType);

            [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "DebugDebugger_ReadFuncEvalPrimitiveRegister")]
            [SuppressGCTransition]
            private static unsafe partial int ReadPrimitiveRegister(Context* context, uint index, out ulong value);

            [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
            [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "DebugDebugger_WriteFuncEvalObjectRegister")]
            private static unsafe partial void WriteObjectRegister(Context* context, uint index, ObjectHandleOnStack value);

            [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
            [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "DebugDebugger_WriteFuncEvalRegister")]
            private static unsafe partial void WriteRegister(Context* context, uint index, void* value, uint size);
        }
    }
}
