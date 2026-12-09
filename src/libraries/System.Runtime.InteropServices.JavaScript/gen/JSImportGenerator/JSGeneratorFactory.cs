// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.Data;

namespace Microsoft.Interop.JavaScript
{
    internal sealed class JSGeneratorResolver : IMarshallingGeneratorResolver
    {
        public ResolvedGenerator Create(TypePositionInfo info, StubCodeContext context)
        {
            Debug.Assert(context != null);
            if (!info.IsErrorHandlingPosition && !info.IsManagedReturnPosition && (info.IsByRef || info.ByValueContentsMarshalKind != ByValueContentsMarshalKind.Default))
            {
                // out of scope for Net7.0
                return ResolvedGenerator.NotSupported(info, context, new(info)
                {
                    NotSupportedDetails = SR.InOutRefNotSupported
                });
            }

            if (MarshallerHelpers.GetMarshalDirection(info, context) != MarshalDirection.UnmanagedToManaged && info.ManagedIndex == TypePositionInfo.UnsetIndex)
            {
                // Use the InitOnlyJSGenerator for native-only parameters.
                return ResolvedGenerator.Resolved(new ImplicitArgumentGenerator(info, context));
            }

            return Create(info, info.MarshallingAttributeInfo as JSMarshallingInfo, context).Generator;
        }

        public static JSBindingType GetMarshallerTypeForBinding(TypePositionInfo info, StubCodeContext context)
        {
            return Create(info, info.MarshallingAttributeInfo as JSMarshallingInfo, context).GetBindingType();
        }

        // Binding is set for a nested type; for the others, Kind and SubKinds make a binding type that is one level deep.
        private record struct ResolvedGeneratorAndType(ResolvedGenerator Generator, MarshalerKind Kind, IEnumerable<MarshalerKind>? SubKinds = null, JSBindingType? Binding = null)
        {
            public readonly JSBindingType GetBindingType() => Binding ?? new JSBindingType(Kind, SubKinds?.Select(static subKind => new JSBindingType(subKind)).ToArray());
        }

        private static ResolvedGeneratorAndType Create(TypePositionInfo info, JSMarshallingInfo jsMarshalingInfo, StubCodeContext context)
        {
            bool isToJs = MarshallerHelpers.GetMarshalDirection(info, context) == MarshalDirection.ManagedToUnmanaged;

            switch (jsMarshalingInfo)
            {
                // invalid
                case { TypeInfo: JSInvalidTypeInfo }:
                    return new(ResolvedGenerator.NotSupported(info, context, new(info)), MarshalerKind.None);

                // task of an array or a delegate, or a delegate with a task argument or result
                case { TypeInfo: JSTypeInfo nested } when IsNested(nested):
                    return CreateNested(info, context, isToJs, nested, jsMarshalingInfo.JSType, jsMarshalingInfo.NestedJSTypeArguments?.Array ?? ImmutableArray<JSTypeArgument>.Empty);

                // primitive
                case { TypeInfo: JSSimpleTypeInfo simple }:
                    return Create(info, context, isToJs, simple.KnownType, [], jsMarshalingInfo.JSType, new(ImmutableArray<JSTypeFlags>.Empty));

                // nullable
                case { TypeInfo: JSNullableTypeInfo nullable }:
                    return Create(info, context, isToJs, nullable.KnownType, [nullable.ResultTypeInfo.KnownType], jsMarshalingInfo.JSType, null);

                // array
                case { TypeInfo: JSArrayTypeInfo array }:
                    return Create(info, context, isToJs, array.KnownType, [array.ElementTypeInfo.KnownType], jsMarshalingInfo.JSType, jsMarshalingInfo.JSTypeArguments);

                // array segment
                case { TypeInfo: JSArraySegmentTypeInfo segment }:
                    return Create(info, context, isToJs, segment.KnownType, [segment.ElementTypeInfo.KnownType], jsMarshalingInfo.JSType, jsMarshalingInfo.JSTypeArguments);

                // span
                case { TypeInfo: JSSpanTypeInfo span }:
                    return Create(info, context, isToJs, span.KnownType, [span.ElementTypeInfo.KnownType], jsMarshalingInfo.JSType, jsMarshalingInfo.JSTypeArguments);

                // task
                case { TypeInfo: JSTaskTypeInfo { ResultTypeInfo.KnownType: KnownManagedType.Void } task }:
                    return Create(info, context, isToJs, task.KnownType, [], jsMarshalingInfo.JSType, jsMarshalingInfo.JSTypeArguments);
                case { TypeInfo: JSTaskTypeInfo task }:
                    return Create(info, context, isToJs, task.KnownType, [task.ResultTypeInfo.KnownType], jsMarshalingInfo.JSType, jsMarshalingInfo.JSTypeArguments);

                // action + function
                case { TypeInfo: JSFunctionTypeInfo function }:
                    return Create(info, context, isToJs, function.KnownType, function.ArgsTypeInfo.Select(a => a.KnownType).ToArray(), jsMarshalingInfo.JSType, jsMarshalingInfo.JSTypeArguments);

                default:
                    return new(ResolvedGenerator.NotSupported(info, context, new(info)), MarshalerKind.None);
            }
        }

        // A Task of an array or a delegate, or a delegate with a Task argument or result.
        private static bool IsNested(JSTypeInfo typeInfo) => typeInfo switch
        {
            JSTaskTypeInfo { ResultTypeInfo: not JSSimpleTypeInfo } => true,
            JSFunctionTypeInfo function => function.ArgsTypeInfo.Any(static argument => argument is not JSSimpleTypeInfo),
            _ => false,
        };

        // Resolves a nested type, at the top level or as a child. The annotation has to name the JS type at every level.
        // A child that nests again comes back here, so the nested shapes compose: Task<Func<Task<int>>> is a Task of a delegate with a Task result.
        private static ResolvedGeneratorAndType CreateNested(TypePositionInfo info, StubCodeContext context, bool isToJs, JSTypeInfo typeInfo, JSTypeFlags jsType, ImmutableArray<JSTypeArgument> jsTypeArguments)
        {
            if (jsType == JSTypeFlags.Missing)
            {
                return Fail(info, context, SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName));
            }

            switch (typeInfo)
            {
                case JSTaskTypeInfo task when jsType == JSTypeFlags.Promise && jsTypeArguments.Length == 1:
                {
                    ResolvedGeneratorAndType result = CreateChild(info, context, isToJs, task.ResultTypeInfo, jsTypeArguments[0]);
                    if (result.Binding is not JSBindingType resultBinding)
                    {
                        return result;
                    }
                    return new(
                        ResolvedGenerator.Resolved(new TaskJSGenerator(info, context, resultBinding.Kind, resultBinding)),
                        MarshalerKind.Task,
                        Binding: new JSBindingType(MarshalerKind.Task, [resultBinding]));
                }
                case JSFunctionTypeInfo function when jsType == JSTypeFlags.Function && jsTypeArguments.Length == function.ArgsTypeInfo.Length:
                {
                    if (function.ArgsTypeInfo.Length > (function.IsAction ? 3 : 4))
                    {
                        return Fail(info, context, SR.FuncTooManyArgs);
                    }
                    var arguments = new JSBindingType[function.ArgsTypeInfo.Length];
                    for (int i = 0; i < arguments.Length; i++)
                    {
                        bool isReturn = !function.IsAction && i == arguments.Length - 1;
                        ResolvedGeneratorAndType argument = CreateChild(info, context, isToJs ^ (!isReturn), function.ArgsTypeInfo[i], jsTypeArguments[i]);
                        if (argument.Binding is not JSBindingType argumentBinding)
                        {
                            return argument;
                        }
                        arguments[i] = argumentBinding;
                    }
                    MarshalerKind kind = function.IsAction ? MarshalerKind.Action : MarshalerKind.Function;
                    return new(
                        ResolvedGenerator.Resolved(new FuncJSGenerator(info, context, function.IsAction, Array.ConvertAll(arguments, static argument => argument.Kind), arguments)),
                        kind,
                        Binding: new JSBindingType(kind, arguments));
                }
                default:
                    return Fail(info, context, SR.Format(SR.TypeNotSupportedName, info.ManagedType.FullTypeName));
            }
        }

        // Resolves a Task result or a delegate argument: a nested child with the rules above, any other with the rules for a top-level type.
        // Only its binding type is kept: the generator of the parent writes the marshalling code for its children.
        private static ResolvedGeneratorAndType CreateChild(TypePositionInfo info, StubCodeContext context, bool isToJs, JSTypeInfo typeInfo, JSTypeArgument jsTypeArgument)
        {
            if (IsNested(typeInfo))
            {
                return CreateNested(info, context, isToJs, typeInfo, jsTypeArgument.Type, jsTypeArgument.Arguments.Array);
            }

            KnownManagedType[] argumentTypes = typeInfo switch
            {
                JSTaskTypeInfo { ResultTypeInfo.KnownType: KnownManagedType.Void } => [],
                JSTaskTypeInfo task => [task.ResultTypeInfo.KnownType],
                JSArrayTypeInfo array => [array.ElementTypeInfo.KnownType],
                JSFunctionTypeInfo function => function.ArgsTypeInfo.Select(static argument => argument.KnownType).ToArray(),
                _ => [],
            };
            ResolvedGeneratorAndType child = Create(info, context, isToJs, typeInfo.KnownType, argumentTypes, jsTypeArgument.Type, jsTypeArgument.ArgumentTypes);
            if (!child.Generator.IsResolvedWithoutErrors)
            {
                return child;
            }

            // the rules for a delegate let an argument that does not match its annotation through as None
            JSBindingType binding = child.GetBindingType();
            if (binding.Kind == MarshalerKind.None || binding.Arguments?.Any(static argument => argument.Kind == MarshalerKind.None) == true)
            {
                return Fail(info, context, SR.Format(SR.TypeNotSupportedName, info.ManagedType.FullTypeName));
            }
            return child with { Binding = binding };
        }

        private static ResolvedGeneratorAndType Fail(TypePositionInfo info, StubCodeContext context, string failReason)
        {
            return new(
                ResolvedGenerator.NotSupported(info, context, new(info)
                {
                    NotSupportedDetails = failReason
                }),
                MarshalerKind.None);
        }

        private static ResolvedGeneratorAndType Create(TypePositionInfo info, StubCodeContext context, bool isToJs, KnownManagedType marshaledType, KnownManagedType[] argumentTypes, JSTypeFlags jsType, SequenceEqualImmutableArray<JSTypeFlags>? jsTypeArguments)
        {
            return (marshaledType, jsType, argumentTypes, jsTypeArguments) switch
            {
                // void
                (KnownManagedType.Void, JSTypeFlags.Void, _, _) => resolved(new Forwarder().Bind(info, context), MarshalerKind.Void),
                (KnownManagedType.Void, JSTypeFlags.None or JSTypeFlags.Discard, _, _) => resolved(new Forwarder().Bind(info, context), MarshalerKind.Discard),
                (KnownManagedType.Void, JSTypeFlags.DiscardNoWait, _, _) => resolved(new Forwarder().Bind(info, context), MarshalerKind.DiscardNoWait),

                // void missing
                (KnownManagedType.Void, JSTypeFlags.Missing, _, _) => resolved(new Forwarder().Bind(info, context), MarshalerKind.Discard),

                // primitive
                (KnownManagedType.Boolean, JSTypeFlags.Boolean, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Boolean), MarshalerKind.Boolean),
                (KnownManagedType.Byte, JSTypeFlags.Number, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Byte), MarshalerKind.Byte),
                (KnownManagedType.Char, JSTypeFlags.String, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Char), MarshalerKind.Char),
                (KnownManagedType.Int16, JSTypeFlags.Number, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Int16), MarshalerKind.Int16),
                (KnownManagedType.Int32, JSTypeFlags.Number, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Int32), MarshalerKind.Int32),
                (KnownManagedType.Int64, JSTypeFlags.Number, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Int52), MarshalerKind.Int52),
                (KnownManagedType.Int64, JSTypeFlags.BigInt, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.BigInt64), MarshalerKind.BigInt64),
                (KnownManagedType.Single, JSTypeFlags.Number, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Single), MarshalerKind.Single),
                (KnownManagedType.Double, JSTypeFlags.Number, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Double), MarshalerKind.Double),
                (KnownManagedType.IntPtr, JSTypeFlags.Number, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.IntPtr), MarshalerKind.IntPtr),
                (KnownManagedType.DateTime, JSTypeFlags.Date, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.DateTime), MarshalerKind.DateTime),
                (KnownManagedType.DateTimeOffset, JSTypeFlags.Date, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.DateTimeOffset), MarshalerKind.DateTimeOffset),
                (KnownManagedType.Exception, JSTypeFlags.Error, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Exception), MarshalerKind.Exception),
                (KnownManagedType.JSObject, JSTypeFlags.Object, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.JSObject), MarshalerKind.JSObject),
                (KnownManagedType.String, JSTypeFlags.String, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.String), MarshalerKind.String),
                (KnownManagedType.Object, JSTypeFlags.Any, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Object), MarshalerKind.Object),

                // primitive missing
                (KnownManagedType.Boolean, JSTypeFlags.Missing, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Boolean), MarshalerKind.Boolean),
                (KnownManagedType.Byte, JSTypeFlags.Missing, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Byte), MarshalerKind.Byte),
                (KnownManagedType.Char, JSTypeFlags.Missing, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Char), MarshalerKind.Char),
                (KnownManagedType.Int16, JSTypeFlags.Missing, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Int16), MarshalerKind.Int16),
                (KnownManagedType.Int32, JSTypeFlags.Missing, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Int32), MarshalerKind.Int32),
                (KnownManagedType.Single, JSTypeFlags.Missing, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Single), MarshalerKind.Single),
                (KnownManagedType.Double, JSTypeFlags.Missing, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Double), MarshalerKind.Double),
                (KnownManagedType.IntPtr, JSTypeFlags.Missing, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.IntPtr), MarshalerKind.IntPtr),
                (KnownManagedType.Exception, JSTypeFlags.Missing, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Exception), MarshalerKind.Exception),
                (KnownManagedType.JSObject, JSTypeFlags.Missing, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.JSObject), MarshalerKind.JSObject),
                (KnownManagedType.String, JSTypeFlags.Missing, _, _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.String), MarshalerKind.String),

                // primitive forced
                (KnownManagedType.Int64, JSTypeFlags.Missing, _, _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.DateTime, JSTypeFlags.Missing, _, _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.DateTimeOffset, JSTypeFlags.Missing, _, _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.Object, JSTypeFlags.Missing, _, _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),

                // nullable
                (KnownManagedType.Nullable, JSTypeFlags.Boolean, [KnownManagedType.Boolean], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Boolean), MarshalerKind.Nullable, [MarshalerKind.Boolean]),
                (KnownManagedType.Nullable, JSTypeFlags.Number, [KnownManagedType.Byte], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Byte), MarshalerKind.Nullable, [MarshalerKind.Byte]),
                (KnownManagedType.Nullable, JSTypeFlags.String, [KnownManagedType.Char], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Char), MarshalerKind.Nullable, [MarshalerKind.Char]),
                (KnownManagedType.Nullable, JSTypeFlags.Number, [KnownManagedType.Int16], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Int16), MarshalerKind.Nullable, [MarshalerKind.Int16]),
                (KnownManagedType.Nullable, JSTypeFlags.Number, [KnownManagedType.Int32], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Int32), MarshalerKind.Nullable, [MarshalerKind.Int32]),
                (KnownManagedType.Nullable, JSTypeFlags.Number, [KnownManagedType.Int64], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Int52), MarshalerKind.Nullable, [MarshalerKind.Int52]),
                (KnownManagedType.Nullable, JSTypeFlags.BigInt, [KnownManagedType.Int64], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.BigInt64), MarshalerKind.Nullable, [MarshalerKind.BigInt64]),
                (KnownManagedType.Nullable, JSTypeFlags.Number, [KnownManagedType.Single], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Single), MarshalerKind.Nullable, [MarshalerKind.Single]),
                (KnownManagedType.Nullable, JSTypeFlags.Number, [KnownManagedType.Double], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Double), MarshalerKind.Nullable, [MarshalerKind.Double]),
                (KnownManagedType.Nullable, JSTypeFlags.Number, [KnownManagedType.IntPtr], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.IntPtr), MarshalerKind.Nullable, [MarshalerKind.IntPtr]),
                (KnownManagedType.Nullable, JSTypeFlags.Date, [KnownManagedType.DateTime], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.DateTime), MarshalerKind.Nullable, [MarshalerKind.DateTime]),
                (KnownManagedType.Nullable, JSTypeFlags.Date, [KnownManagedType.DateTimeOffset], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.DateTimeOffset), MarshalerKind.Nullable, [MarshalerKind.DateTimeOffset]),

                // nullable missing
                (KnownManagedType.Nullable, JSTypeFlags.Missing, [KnownManagedType.Boolean], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Boolean), MarshalerKind.Nullable, [MarshalerKind.Boolean]),
                (KnownManagedType.Nullable, JSTypeFlags.Missing, [KnownManagedType.Byte], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Byte), MarshalerKind.Nullable, [MarshalerKind.Byte]),
                (KnownManagedType.Nullable, JSTypeFlags.Missing, [KnownManagedType.Char], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Char), MarshalerKind.Nullable, [MarshalerKind.Char]),
                (KnownManagedType.Nullable, JSTypeFlags.Missing, [KnownManagedType.Int16], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Int16), MarshalerKind.Nullable, [MarshalerKind.Int16]),
                (KnownManagedType.Nullable, JSTypeFlags.Missing, [KnownManagedType.Int32], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Int32), MarshalerKind.Nullable, [MarshalerKind.Int32]),
                (KnownManagedType.Nullable, JSTypeFlags.Missing, [KnownManagedType.Single], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Single), MarshalerKind.Nullable, [MarshalerKind.Single]),
                (KnownManagedType.Nullable, JSTypeFlags.Missing, [KnownManagedType.Double], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Double), MarshalerKind.Nullable, [MarshalerKind.Double]),
                (KnownManagedType.Nullable, JSTypeFlags.Missing, [KnownManagedType.IntPtr], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.IntPtr), MarshalerKind.Nullable, [MarshalerKind.IntPtr]),

                // nullable forced
                (KnownManagedType.Nullable, JSTypeFlags.Missing, [KnownManagedType.Int64], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.Nullable, JSTypeFlags.Missing, [KnownManagedType.DateTime], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.Nullable, JSTypeFlags.Missing, [KnownManagedType.DateTimeOffset], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),

                (KnownManagedType.Nullable, _, _, _) => failWithReason(SR.Format(SR.TypeNotSupportedName, info.ManagedType.FullTypeName)),


                // task
                (KnownManagedType.Task, JSTypeFlags.Promise, [], [JSTypeFlags.Void]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Void), MarshalerKind.Task, []),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.Boolean], [JSTypeFlags.Boolean]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Boolean), MarshalerKind.Task, [MarshalerKind.Boolean]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.Byte], [JSTypeFlags.Number]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Byte), MarshalerKind.Task, [MarshalerKind.Byte]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.Char], [JSTypeFlags.String]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Char), MarshalerKind.Task, [MarshalerKind.Char]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.Int16], [JSTypeFlags.Number]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Int16), MarshalerKind.Task, [MarshalerKind.Int16]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.Int32], [JSTypeFlags.Number]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Int32), MarshalerKind.Task, [MarshalerKind.Int32]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.Int64], [JSTypeFlags.Number]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Int52), MarshalerKind.Task, [MarshalerKind.Int52]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.Int64], [JSTypeFlags.BigInt]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.BigInt64), MarshalerKind.Task, [MarshalerKind.BigInt64]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.Single], [JSTypeFlags.Number]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Single), MarshalerKind.Task, [MarshalerKind.Single]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.Double], [JSTypeFlags.Number]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Double), MarshalerKind.Task, [MarshalerKind.Double]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.IntPtr], [JSTypeFlags.Number]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.IntPtr), MarshalerKind.Task, [MarshalerKind.IntPtr]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.DateTime], [JSTypeFlags.Date]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.DateTime), MarshalerKind.Task, [MarshalerKind.DateTime]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.DateTimeOffset], [JSTypeFlags.Date]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.DateTimeOffset), MarshalerKind.Task, [MarshalerKind.DateTimeOffset]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.Exception], [JSTypeFlags.Error]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Exception), MarshalerKind.Task, [MarshalerKind.Exception]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.JSObject], [JSTypeFlags.Object]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.JSObject), MarshalerKind.Task, [MarshalerKind.JSObject]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.String], [JSTypeFlags.String]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.String), MarshalerKind.Task, [MarshalerKind.String]),
                (KnownManagedType.Task, JSTypeFlags.Promise, [KnownManagedType.Object], [JSTypeFlags.Any]) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Object), MarshalerKind.Task, [MarshalerKind.Object]),

                // task missing
                (KnownManagedType.Task, JSTypeFlags.Missing, [], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Void), MarshalerKind.Task, []),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.Boolean], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Boolean), MarshalerKind.Task, [MarshalerKind.Boolean]),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.Byte], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Byte), MarshalerKind.Task, [MarshalerKind.Byte]),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.Char], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Char), MarshalerKind.Task, [MarshalerKind.Char]),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.Int16], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Int16), MarshalerKind.Task, [MarshalerKind.Int16]),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.Int32], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Int32), MarshalerKind.Task, [MarshalerKind.Int32]),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.Single], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Single), MarshalerKind.Task, [MarshalerKind.Single]),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.Double], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Double), MarshalerKind.Task, [MarshalerKind.Double]),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.IntPtr], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.IntPtr), MarshalerKind.Task, [MarshalerKind.IntPtr]),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.Exception], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.Exception), MarshalerKind.Task, [MarshalerKind.Exception]),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.JSObject], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.JSObject), MarshalerKind.Task, [MarshalerKind.JSObject]),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.String], _) => resolved(new TaskJSGenerator(info, context, MarshalerKind.String), MarshalerKind.Task, [MarshalerKind.String]),

                // task forced
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.Int64], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.DateTime], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.DateTimeOffset], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.Task, JSTypeFlags.Missing, [KnownManagedType.Object], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),

                (KnownManagedType.Task, JSTypeFlags.Promise, _, [_]) => failWithReason(SR.Format(SR.TypeNotSupportedName, info.ManagedType.FullTypeName)),

                // array
                (KnownManagedType.Array, JSTypeFlags.Array, [KnownManagedType.Byte], [JSTypeFlags.Number]) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.Byte]),
                (KnownManagedType.Array, JSTypeFlags.Array, [KnownManagedType.String], [JSTypeFlags.String]) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.String]),
                (KnownManagedType.Array, JSTypeFlags.Array, [KnownManagedType.Double], [JSTypeFlags.Number]) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.Double]),
                (KnownManagedType.Array, JSTypeFlags.Array, [KnownManagedType.Single], [JSTypeFlags.Number]) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.Single]),
                (KnownManagedType.Array, JSTypeFlags.Array, [KnownManagedType.Int32], [JSTypeFlags.Number]) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.Int32]),
                (KnownManagedType.Array, JSTypeFlags.Array, [KnownManagedType.JSObject], [JSTypeFlags.Object]) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.JSObject]),
                (KnownManagedType.Array, JSTypeFlags.Array, [KnownManagedType.Object], [JSTypeFlags.Any]) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.Object]),

                // array missing
                (KnownManagedType.Array, JSTypeFlags.Missing, [KnownManagedType.Byte], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.Byte]),
                (KnownManagedType.Array, JSTypeFlags.Missing, [KnownManagedType.String], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.String]),
                (KnownManagedType.Array, JSTypeFlags.Missing, [KnownManagedType.Double], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.Double]),
                (KnownManagedType.Array, JSTypeFlags.Missing, [KnownManagedType.Single], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.Single]),
                (KnownManagedType.Array, JSTypeFlags.Missing, [KnownManagedType.Int32], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.Int32]),
                (KnownManagedType.Array, JSTypeFlags.Missing, [KnownManagedType.JSObject], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Array), MarshalerKind.Array, [MarshalerKind.JSObject]),

                (KnownManagedType.Array, JSTypeFlags.Array, _, [_]) => failWithReason(SR.Format(SR.TypeNotSupportedName, info.ManagedType.FullTypeName)),

                // array forced
                (KnownManagedType.Array, JSTypeFlags.Missing, [KnownManagedType.Object], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),

                // span view
                (KnownManagedType.Span, JSTypeFlags.MemoryView, _, [_]) => failWithReason(null!),
                (KnownManagedType.Span, JSTypeFlags.MemoryView, [KnownManagedType.Byte], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Span), MarshalerKind.Span, [MarshalerKind.Byte]),
                (KnownManagedType.Span, JSTypeFlags.MemoryView, [KnownManagedType.Int32], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Span), MarshalerKind.Span, [MarshalerKind.Int32]),
                (KnownManagedType.Span, JSTypeFlags.MemoryView, [KnownManagedType.Double], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Span), MarshalerKind.Span, [MarshalerKind.Double]),
                (KnownManagedType.Span, JSTypeFlags.MemoryView, [KnownManagedType.Single], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.Span), MarshalerKind.Span, [MarshalerKind.Single]),

                (KnownManagedType.Span, JSTypeFlags.MemoryView, _, _) => failWithReason(SR.Format(SR.TypeNotSupportedName, info.ManagedType.FullTypeName)),

                // span forced
                (KnownManagedType.Span, JSTypeFlags.Missing, [KnownManagedType.Byte], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.Span, JSTypeFlags.Missing, [KnownManagedType.Int32], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.Span, JSTypeFlags.Missing, [KnownManagedType.Double], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.Span, JSTypeFlags.Missing, [KnownManagedType.Single], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),

                // segment view
                (KnownManagedType.ArraySegment, JSTypeFlags.MemoryView, _, [_]) => failWithReason(null!),
                (KnownManagedType.ArraySegment, JSTypeFlags.MemoryView, [KnownManagedType.Byte], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.ArraySegment), MarshalerKind.ArraySegment, [MarshalerKind.Byte]),
                (KnownManagedType.ArraySegment, JSTypeFlags.MemoryView, [KnownManagedType.Int32], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.ArraySegment), MarshalerKind.ArraySegment, [MarshalerKind.Int32]),
                (KnownManagedType.ArraySegment, JSTypeFlags.MemoryView, [KnownManagedType.Double], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.ArraySegment), MarshalerKind.ArraySegment, [MarshalerKind.Double]),
                (KnownManagedType.ArraySegment, JSTypeFlags.MemoryView, [KnownManagedType.Single], _) => resolved(new PrimitiveJSGenerator(info, context, MarshalerKind.ArraySegment), MarshalerKind.ArraySegment, [MarshalerKind.Single]),

                (KnownManagedType.ArraySegment, JSTypeFlags.MemoryView, _, _) => failWithReason(SR.Format(SR.TypeNotSupportedName, info.ManagedType.FullTypeName)),

                // segment forced
                (KnownManagedType.ArraySegment, JSTypeFlags.Missing, [KnownManagedType.Byte], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.ArraySegment, JSTypeFlags.Missing, [KnownManagedType.Int32], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.ArraySegment, JSTypeFlags.Missing, [KnownManagedType.Double], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),
                (KnownManagedType.ArraySegment, JSTypeFlags.Missing, [KnownManagedType.Single], _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),

                // function + action
                (KnownManagedType.Function or KnownManagedType.Action, JSTypeFlags.Function, var argTypes, { } argJSTypes) when argTypes.Length != argJSTypes.Length
                    => failWithReason(SR.Format(SR.TypeNotSupportedName, info.ManagedType.FullTypeName)),

                (KnownManagedType.Function or KnownManagedType.Action, JSTypeFlags.Function or JSTypeFlags.Missing, var argTypes, _) when FindFirstInvalidArgType(argTypes) is KnownManagedType invalidArgType
                    => failWithReason(SR.Format(SR.FuncArgumentNotSupported, invalidArgType)),

                (KnownManagedType.Function or KnownManagedType.Action, JSTypeFlags.Function, var argTypes, { } argJSTypes) => ResolveCallback(marshaledType, argTypes, argJSTypes),

                // function + action forced
                (KnownManagedType.Function or KnownManagedType.Action, JSTypeFlags.Missing, _, _) => failWithReason(SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName)),

                // void only JSType on non-void
                (not KnownManagedType.Void, JSTypeFlags.Discard, _, _) => failWithReason(SR.DiscardOnlyVoid),
                (not KnownManagedType.Void, JSTypeFlags.DiscardNoWait, _, _) => failWithReason(SR.DiscardNoWaitOnlyVoid),


                _ => failWithReason(SR.Format(SR.TypeNotSupportedName, info.ManagedType.FullTypeName)),
            };

            KnownManagedType? FindFirstInvalidArgType(KnownManagedType[] argumentTypes)
            {
                foreach (KnownManagedType type in argumentTypes)
                {
                    if (type is KnownManagedType.Array
                        or KnownManagedType.Span
                        or KnownManagedType.ArraySegment
                        or KnownManagedType.Task
                        or KnownManagedType.Function
                        or KnownManagedType.Action
                        or KnownManagedType.Unknown
                        )
                    {
                        return type;
                    }
                }
                return null;
            }

            ResolvedGeneratorAndType ResolveCallback(KnownManagedType managedType, KnownManagedType[] argTypes, SequenceEqualImmutableArray<JSTypeFlags> argJSTypes)
            {
                var argsMarshalers = new List<MarshalerKind>();
                for (int i = 0; i < argTypes.Length; i++)
                {
                    var isReturn = managedType == KnownManagedType.Function && i == argJSTypes.Length - 1;

                    var gen = Create(info, context, isToJs ^ (!isReturn), argTypes[i], Array.Empty<KnownManagedType>(), argJSTypes[i], new(ImmutableArray<JSTypeFlags>.Empty));
                    argsMarshalers.Add(gen.Kind);
                }
                var maxArgs = managedType == KnownManagedType.Action ? 3 : 4;
                MarshalerKind[] argsMarshallerKinds = [.. argsMarshalers];
                if (argsMarshallerKinds.Length > maxArgs)
                {
                    return failWithReason(SR.FuncTooManyArgs);
                }
                return resolved(
                    new FuncJSGenerator(info, context, managedType == KnownManagedType.Action, argsMarshallerKinds),
                    managedType == KnownManagedType.Action ? MarshalerKind.Action : MarshalerKind.Function,
                    argsMarshallerKinds);
            }

            ResolvedGeneratorAndType failWithReason(string failReason)
            {
                return new(
                    ResolvedGenerator.NotSupported(info, context, new(info)
                    {
                        NotSupportedDetails = failReason
                    }),
                    MarshalerKind.None);
            }

            ResolvedGeneratorAndType resolved(IBoundMarshallingGenerator generator, MarshalerKind baseKind, IEnumerable<MarshalerKind>? subKinds = null)
            {
                return new(ResolvedGenerator.Resolved(generator), baseKind, subKinds);
            }
        }
    }
}
