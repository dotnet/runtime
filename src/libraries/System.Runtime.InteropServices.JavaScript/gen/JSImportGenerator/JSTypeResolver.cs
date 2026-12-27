// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;

namespace Microsoft.Interop.JavaScript
{
    // Resolves a type and its JSMarshalAs annotation to the node that describes how it is marshaled, or to the failure when it cannot be.
    internal sealed class JSTypeResolver
    {
        private readonly JSTypeInfo _typeInfo;
        private readonly JSTypeAnnotation _annotation;

        private JSTypeResolver(JSTypeInfo typeInfo, JSTypeAnnotation annotation)
        {
            _typeInfo = typeInfo;
            _annotation = annotation;
        }

        public static JSTypeResolver Create(JSTypeInfo typeInfo, JSTypeAnnotation annotation) => new(typeInfo, annotation);

        public JSTypeResolution Resolve() => Resolve(_typeInfo, _annotation);

        private JSTypeResolution Resolve(JSTypeInfo typeInfo, JSTypeAnnotation annotation)
        {
            return typeInfo switch
            {
                JSSimpleTypeInfo simpleTypeInfo => ResolveSimple(simpleTypeInfo, annotation.Type),
                JSInvalidTypeInfo invalidTypeInfo => FailWithReason(SR.Format(SR.TypeNotSupportedName, invalidTypeInfo.FullTypeName)),
                JSNullableTypeInfo nullableTypeInfo => ResolveNullable(nullableTypeInfo, annotation),
                JSArrayTypeInfo arrayTypeInfo => ResolveArray(arrayTypeInfo, annotation),
                JSArraySegmentTypeInfo segmentTypeInfo => ResolveMemoryView(MarshalerKind.ArraySegment, segmentTypeInfo.ElementTypeInfo, segmentTypeInfo.FullTypeName, annotation),
                JSSpanTypeInfo spanTypeInfo => ResolveMemoryView(MarshalerKind.Span, spanTypeInfo.ElementTypeInfo, spanTypeInfo.FullTypeName, annotation),
                JSTaskTypeInfo taskTypeInfo => ResolveTask(taskTypeInfo, annotation),
                JSFunctionTypeInfo functionTypeInfo => ResolveFunction(functionTypeInfo, annotation),
                _ => throw new UnreachableException(),
            };
        }

        private JSTypeResolution ResolveNullable(JSNullableTypeInfo nullableTypeInfo, JSTypeAnnotation annotation)
        {
            // the rules for T would say that Discard is only for void; a nullable has always been unsupported with it
            if (annotation.Type is JSTypeFlags.Discard or JSTypeFlags.DiscardNoWait)
            {
                return FailUnsupported();
            }

            if (nullableTypeInfo.ResultTypeInfo is not JSSimpleTypeInfo)
            {
                return FailUnsupported();
            }

            JSTypeResolution underlying = Resolve(nullableTypeInfo.ResultTypeInfo, annotation);
            if (underlying.Node is not JSSimpleNode underlyingNode)
            {
                return underlying;
            }
            return new JSNullableNode(underlyingNode, nullableTypeInfo.FullTypeName);
        }

        private JSTypeResolution ResolveArray(JSArrayTypeInfo arrayTypeInfo, JSTypeAnnotation annotation)
        {
            JSTypeAnnotation elementAnnotation;
            if (annotation is JSArrayAnnotation arrayAnnotation)
            {
                elementAnnotation = arrayAnnotation.Element;
            }
            else if (annotation.Type == JSTypeFlags.Missing)
            {
                elementAnnotation = annotation;
            }
            else
            {
                return FailBadAnnotation(annotation.Type);
            }

            if (arrayTypeInfo.ElementTypeInfo is not (JSSimpleTypeInfo { KnownType: KnownManagedType.Byte or KnownManagedType.String or KnownManagedType.Double or KnownManagedType.Single or KnownManagedType.Int32 or KnownManagedType.JSObject or KnownManagedType.Object }))
            {
                return FailUnsupported();
            }

            JSTypeResolution element = Resolve(arrayTypeInfo.ElementTypeInfo, elementAnnotation);
            if (element.Node is not JSSimpleNode elementNode)
            {
                return element;
            }
            return new JSArrayNode(elementNode, arrayTypeInfo.FullTypeName);
        }

        private JSTypeResolution ResolveMemoryView(MarshalerKind viewKind, JSTypeInfo elementTypeInfo, string managedTypeName, JSTypeAnnotation annotation)
        {
            if (annotation.Type is not (JSTypeFlags.MemoryView or JSTypeFlags.Missing))
            {
                return FailBadAnnotation(annotation.Type);
            }

            MarshalerKind? elementKind = (elementTypeInfo as JSSimpleTypeInfo)?.KnownType switch
            {
                KnownManagedType.Byte => MarshalerKind.Byte,
                KnownManagedType.Int32 => MarshalerKind.Int32,
                KnownManagedType.Double => MarshalerKind.Double,
                KnownManagedType.Single => MarshalerKind.Single,
                _ => null,
            };
            if (elementKind is not MarshalerKind element)
            {
                return FailUnsupported();
            }

            if (annotation.Type == JSTypeFlags.Missing)
            {
                return FailNeedsAnnotation();
            }
            return new JSViewNode(viewKind, new JSSimpleNode(element, elementTypeInfo.FullTypeName), managedTypeName);
        }

        private JSTypeResolution ResolveTask(JSTaskTypeInfo taskTypeInfo, JSTypeAnnotation annotation)
        {
            JSTypeInfo resultTypeInfo = taskTypeInfo.ResultTypeInfo;
            if (resultTypeInfo is JSTaskTypeInfo or JSSpanTypeInfo)
            {
                return FailUnsupported();
            }

            JSTypeAnnotation resultAnnotation;
            if (annotation is JSPromiseAnnotation promiseAnnotation)
            {
                resultAnnotation = promiseAnnotation.Result;
            }
            else if (annotation.Type == JSTypeFlags.Missing)
            {
                resultAnnotation = annotation;
            }
            else
            {
                return FailBadAnnotation(annotation.Type);
            }

            if (resultTypeInfo.KnownType == KnownManagedType.Void)
            {
                if (resultAnnotation.Type is not (JSTypeFlags.Void or JSTypeFlags.Missing))
                {
                    return FailAnnotationMismatch();
                }
                return new JSTaskNode(null, taskTypeInfo.FullTypeName);
            }

            JSTypeResolution result = Resolve(resultTypeInfo, resultAnnotation);
            if (result.Node is not { } resultNode)
            {
                return result;
            }
            if (annotation.Type == JSTypeFlags.Missing && resultTypeInfo is not JSSimpleTypeInfo)
            {
                return FailNeedsAnnotation();
            }
            return new JSTaskNode(resultNode, taskTypeInfo.FullTypeName);
        }

        private JSTypeResolution ResolveFunction(JSFunctionTypeInfo functionTypeInfo, JSTypeAnnotation annotation)
        {
            if (functionTypeInfo.ArgsTypeInfo.Array.Any(argument => argument is JSSpanTypeInfo))
            {
                return FailUnsupported();
            }

            var functionAnnotation = annotation as JSFunctionAnnotation;
            if (functionAnnotation is not null)
            {
                if (functionAnnotation.Arguments.Length != functionTypeInfo.ArgsTypeInfo.Length)
                {
                    return FailBadAnnotation(annotation.Type);
                }
                if (functionTypeInfo.ArgsTypeInfo.Length > (functionTypeInfo.IsAction ? 3 : 4))
                {
                    return FailWithReason(SR.FuncTooManyArgs);
                }
            }
            else if (annotation.Type != JSTypeFlags.Missing)
            {
                return FailBadAnnotation(annotation.Type);
            }

            var arguments = new JSMarshalerTypeNode[functionTypeInfo.ArgsTypeInfo.Length];
            for (int i = 0; i < arguments.Length; i++)
            {
                // without an annotation, the arguments are resolved without one to tell what is wrong with them
                JSTypeAnnotation argumentAnnotation = functionAnnotation is null ? annotation : functionAnnotation.Arguments[i];
                JSTypeResolution argument = Resolve(functionTypeInfo.ArgsTypeInfo[i], argumentAnnotation);
                if (argument.Node is not { } argumentNode)
                {
                    return argument;
                }
                arguments[i] = argumentNode;
            }

            if (functionAnnotation is null)
            {
                return FailNeedsAnnotation();
            }
            return new JSDelegateNode(functionTypeInfo.IsAction, arguments.ToSequenceEqualImmutableArray(), functionTypeInfo.FullTypeName);
        }

        private JSTypeResolution ResolveSimple(JSSimpleTypeInfo simpleTypeInfo, JSTypeFlags jsType)
        {
            string name = simpleTypeInfo.FullTypeName;
            return (simpleTypeInfo.KnownType, jsType) switch
            {
                (KnownManagedType.Void, JSTypeFlags.Void) => new JSSimpleNode(MarshalerKind.Void, name),
                (KnownManagedType.Void, JSTypeFlags.Discard or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.Discard, name),
                (KnownManagedType.Void, JSTypeFlags.DiscardNoWait) => new JSSimpleNode(MarshalerKind.DiscardNoWait, name),

                (KnownManagedType.Boolean, JSTypeFlags.Boolean or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.Boolean, name),
                (KnownManagedType.Byte, JSTypeFlags.Number or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.Byte, name),
                (KnownManagedType.Char, JSTypeFlags.String or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.Char, name),
                (KnownManagedType.Int16, JSTypeFlags.Number or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.Int16, name),
                (KnownManagedType.Int32, JSTypeFlags.Number or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.Int32, name),
                (KnownManagedType.Single, JSTypeFlags.Number or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.Single, name),
                (KnownManagedType.Double, JSTypeFlags.Number or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.Double, name),
                (KnownManagedType.IntPtr, JSTypeFlags.Number or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.IntPtr, name),
                (KnownManagedType.Exception, JSTypeFlags.Error or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.Exception, name),
                (KnownManagedType.JSObject, JSTypeFlags.Object or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.JSObject, name),
                (KnownManagedType.String, JSTypeFlags.String or JSTypeFlags.Missing) => new JSSimpleNode(MarshalerKind.String, name),

                (KnownManagedType.Int64, JSTypeFlags.Number) => new JSSimpleNode(MarshalerKind.Int52, name),
                (KnownManagedType.Int64, JSTypeFlags.BigInt) => new JSSimpleNode(MarshalerKind.BigInt64, name),
                (KnownManagedType.DateTime, JSTypeFlags.Date) => new JSSimpleNode(MarshalerKind.DateTime, name),
                (KnownManagedType.DateTimeOffset, JSTypeFlags.Date) => new JSSimpleNode(MarshalerKind.DateTimeOffset, name),
                (KnownManagedType.Object, JSTypeFlags.Any) => new JSSimpleNode(MarshalerKind.Object, name),
                (KnownManagedType.Int64 or KnownManagedType.DateTime or KnownManagedType.DateTimeOffset or KnownManagedType.Object, JSTypeFlags.Missing) => FailNeedsAnnotation(),

                _ => FailBadAnnotation(jsType),
            };
        }

        private JSTypeResolutionFailure FailBadAnnotation(JSTypeFlags jsType)
        {
            return jsType switch
            {
                JSTypeFlags.Discard => FailWithReason(SR.DiscardOnlyVoid),
                JSTypeFlags.DiscardNoWait => FailWithReason(SR.DiscardNoWaitOnlyVoid),
                _ => FailAnnotationMismatch(),
            };
        }

        private JSTypeResolutionFailure FailAnnotationMismatch() => FailWithReason(SR.Format(SR.TypeNotSupportedWithAnnotation, _typeInfo.FullTypeName, _annotation.DisplayString));

        private static JSTypeResolutionFailure FailUnsupported() => new(JSTypeResolutionFailureKind.Unsupported);

        private static JSTypeResolutionFailure FailNeedsAnnotation() => new(JSTypeResolutionFailureKind.NeedsAnnotation);

        private static JSTypeResolutionFailure FailWithReason(string reason) => new(JSTypeResolutionFailureKind.Reason, reason);
    }
}
