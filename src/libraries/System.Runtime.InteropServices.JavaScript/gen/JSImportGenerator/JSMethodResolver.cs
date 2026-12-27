// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Runtime.InteropServices.JavaScript;

namespace Microsoft.Interop.JavaScript
{
    // Resolves a method as a whole: its declaration, and its elements (the parameters and the return value), which it resolves with the type resolver.
    // Every rule that decides whether a method can be generated is applied here, and each failure is reported: none stops the others from being found.
    internal static class JSMethodResolver
    {
        public static JSMethodResolution Resolve(JSMethodDeclaration declaration, ImmutableArray<TypePositionInfo> elements)
        {
            ImmutableArray<TypePositionInfo> resolved = ImmutableArray.CreateRange(elements, ResolveElement);
            ImmutableArray<JSMethodResolutionFailure> failures = FindDeclarationFailures(declaration);
            foreach (TypePositionInfo element in resolved)
            {
                if (element.MarshallingAttributeInfo is JSMarshallingInfo { Resolution.Node: null })
                {
                    failures = failures.Add(new JSMethodResolutionFailure(JSMethodResolutionFailureKind.ElementNotResolved, element));
                }
            }
            if (FindSpanAndTaskFailure(resolved) is { } spanAndTask)
            {
                failures = failures.Add(spanAndTask);
            }
            return new JSMethodResolution(resolved.ToSequenceEqual(), failures.ToSequenceEqual());
        }

        private static ImmutableArray<JSMethodResolutionFailure> FindDeclarationFailures(JSMethodDeclaration declaration)
        {
            ImmutableArray<JSMethodResolutionFailure>.Builder failures = ImmutableArray.CreateBuilder<JSMethodResolutionFailure>();

            // JSImport has no body and is partial, JSExport has a body and is not
            if (declaration.IsGeneric
                || declaration.HasBody != declaration.IsExport
                || !declaration.IsStatic
                || declaration.IsPartial == declaration.IsExport)
            {
                failures.Add(new JSMethodResolutionFailure(JSMethodResolutionFailureKind.InvalidShape));
            }
            if (declaration.NonPartialContainingType is not null)
            {
                failures.Add(new JSMethodResolutionFailure(JSMethodResolutionFailureKind.ContainingTypeNotPartial));
            }
            if (declaration.ReturnsByRef)
            {
                failures.Add(new JSMethodResolutionFailure(JSMethodResolutionFailureKind.RefReturn));
            }
            return failures.ToImmutable();
        }

        private static TypePositionInfo ResolveElement(TypePositionInfo element)
        {
            if (element.MarshallingAttributeInfo is not JSUnresolvedMarshallingInfo unresolved)
            {
                return element;
            }

            // An annotation that cannot be read is decided first: it is not known what the element should be.
            // A rule about where the element is, not about its type, is decided before the type, and instead of it.
            JSTypeResolution resolution = HasInvalidAnnotation(element)
                ? new JSTypeResolutionFailure(JSTypeResolutionFailureKind.Reason, SR.AnnotationNotJSType)
                : HasInOutRef(element)
                    ? new JSTypeResolutionFailure(JSTypeResolutionFailureKind.Reason, SR.InOutRefNotSupported)
                    : JSTypeResolver.Create(unresolved.TypeInfo, unresolved.Annotation).Resolve();
            return element with { MarshallingAttributeInfo = new JSMarshallingInfo(resolution) };
        }

        private static bool HasInvalidAnnotation(TypePositionInfo element)
        {
            return element.MarshallingAttributeInfo is JSUnresolvedMarshallingInfo { Annotation: JSInvalidAnnotation };
        }

        // out of scope for Net7.0
        private static bool HasInOutRef(TypePositionInfo element)
        {
            return !element.IsManagedReturnPosition && (element.IsByRef || element.ByValueContentsMarshalKind != ByValueContentsMarshalKind.Default);
        }

        // A Span and a Task are only a conflict where both resolve; an element that cannot be marshaled is reported for that.
        private static JSMethodResolutionFailure? FindSpanAndTaskFailure(ImmutableArray<TypePositionInfo> elements)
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
