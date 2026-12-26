// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;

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

            JSTypeResolution resolution = Resolve(info);
            if (resolution.Node is not { } node)
            {
                return ResolvedGenerator.NotSupported(info, context, new(info)
                {
                    NotSupportedDetails = FailureMessage(info, resolution.Failure)
                });
            }
            return ResolvedGenerator.Resolved(CreateGenerator(info, context, node));
        }

        // The marshaler type that the signature names for a parameter or a return value; None for one that cannot be marshaled, which is reported where the generator is created.
        public static JSMarshalerTypeNode GetMarshallerTypeForBinding(TypePositionInfo info)
        {
            return Resolve(info).Node ?? new JSSimpleNode(MarshalerKind.None, "");
        }

        private static JSTypeResolution Resolve(TypePositionInfo info)
        {
            return info.MarshallingAttributeInfo is JSMarshallingInfo jsMarshalingInfo
                ? jsMarshalingInfo.Resolution
                : new JSTypeResolutionFailure(JSTypeResolutionFailureKind.Unsupported);
        }

        private static string? FailureMessage(TypePositionInfo info, JSTypeResolutionFailure failure)
        {
            return failure.Kind switch
            {
                JSTypeResolutionFailureKind.Unsupported => SR.Format(SR.TypeNotSupportedName, info.ManagedType.FullTypeName),
                JSTypeResolutionFailureKind.NeedsAnnotation => SR.Format(SR.UseJSMarshalAsAttribute, info.ManagedType.FullTypeName),
                JSTypeResolutionFailureKind.Reason => failure.Reason,
                _ => throw new UnreachableException(),
            };
        }

        // The generator for a node. Nullable, array and view are written by the generator of their kind, which has overloads for them; Task and delegate write the lambdas of their children.
        private static IBoundMarshallingGenerator CreateGenerator(TypePositionInfo info, StubCodeContext context, JSMarshalerTypeNode node)
        {
            return node switch
            {
                JSSimpleNode { Kind: MarshalerKind.Void or MarshalerKind.Discard or MarshalerKind.DiscardNoWait } => new Forwarder().Bind(info, context),
                JSSimpleNode simple => new PrimitiveJSGenerator(info, context, simple.Kind),
                JSNullableNode nullable => new PrimitiveJSGenerator(info, context, nullable.Underlying.Kind),
                JSArrayNode => new PrimitiveJSGenerator(info, context, MarshalerKind.Array),
                JSViewNode view => new PrimitiveJSGenerator(info, context, view.ViewKind),
                JSTaskNode task => new TaskJSGenerator(info, context, task),
                JSDelegateNode function => new FuncJSGenerator(info, context, function),
                _ => throw new UnreachableException(),
            };
        }
    }
}