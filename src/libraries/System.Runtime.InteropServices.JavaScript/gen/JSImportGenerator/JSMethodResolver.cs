// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Runtime.InteropServices.JavaScript;

namespace Microsoft.Interop.JavaScript
{
    // Resolves the elements of a signature, the parameters and the return value, with the type resolver and applies the rules that need all of them.
    // The failure of an element stays with the element, and does not stop the others from being resolved: each is reported.
    internal static class JSMethodResolver
    {
        public static JSMethodResolution Resolve(ImmutableArray<TypePositionInfo> elements)
        {
            ImmutableArray<TypePositionInfo> resolved = ImmutableArray.CreateRange(elements, ResolveElement);
            return new JSMethodResolution(resolved.ToSequenceEqual(), FindFailure(resolved));
        }

        private static TypePositionInfo ResolveElement(TypePositionInfo element)
        {
            if (element.MarshallingAttributeInfo is not JSUnresolvedMarshallingInfo unresolved)
            {
                return element;
            }

            // a rule about where the element is, not about its type: it is decided before the type, and instead of it
            JSTypeResolution resolution = HasInOutRef(element)
                ? new JSTypeResolutionFailure(JSTypeResolutionFailureKind.Reason, SR.InOutRefNotSupported)
                : JSTypeResolver.Resolve(unresolved.TypeInfo, unresolved.Annotation);
            return element with { MarshallingAttributeInfo = new JSMarshallingInfo(resolution) };
        }

        // out of scope for Net7.0
        private static bool HasInOutRef(TypePositionInfo element)
        {
            return !element.IsManagedReturnPosition && (element.IsByRef || element.ByValueContentsMarshalKind != ByValueContentsMarshalKind.Default);
        }

        // A Span and a Task are only a conflict where both resolve; an element that cannot be marshaled is reported for that.
        private static JSMethodResolutionFailure? FindFailure(ImmutableArray<TypePositionInfo> elements)
        {
            bool hasSpan = false;
            TypePositionInfo? taskReturn = null;
            foreach (TypePositionInfo element in elements)
            {
                if (element.MarshallingAttributeInfo is not JSMarshallingInfo { Resolution.Node: { } node })
                {
                    continue;
                }
                hasSpan |= node is JSViewNode { ViewKind: MarshalerKind.Span };
                if (node is JSTaskNode && element.IsManagedReturnPosition)
                {
                    taskReturn = element;
                }
            }

            return hasSpan && taskReturn is not null ? new JSMethodResolutionFailure(JSMethodResolutionFailureKind.SpanAndTask, taskReturn) : null;
        }
    }
}
