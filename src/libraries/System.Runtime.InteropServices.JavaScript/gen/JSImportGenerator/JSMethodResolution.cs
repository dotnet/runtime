// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;

namespace Microsoft.Interop.JavaScript
{
    internal enum JSMethodResolutionFailureKind
    {
        InvalidShape,
        ContainingTypeNotPartial,
        RefReturn,
        InvalidAnnotation,
        SpanAndTask,
    }

    internal readonly record struct JSMethodResolutionFailure(JSMethodResolutionFailureKind Kind, TypePositionInfo? Element = null)
    {
        public bool IsDeclarationFailure => Kind switch
        {
            JSMethodResolutionFailureKind.InvalidShape or JSMethodResolutionFailureKind.ContainingTypeNotPartial or JSMethodResolutionFailureKind.RefReturn or JSMethodResolutionFailureKind.InvalidAnnotation => true,
            JSMethodResolutionFailureKind.SpanAndTask => false,
            _ => throw new UnreachableException(),
        };
    }

    internal readonly record struct JSMethodResolution(SequenceEqualImmutableArray<TypePositionInfo> Elements, SequenceEqualImmutableArray<JSMethodResolutionFailure> Failures);
}
