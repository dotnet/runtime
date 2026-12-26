// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.Interop.JavaScript
{
    internal enum JSMethodResolutionFailureKind
    {
        SpanAndTask,
    }

    internal readonly record struct JSMethodResolutionFailure(JSMethodResolutionFailureKind Kind, TypePositionInfo Element);

    internal readonly record struct JSMethodResolution(SequenceEqualImmutableArray<TypePositionInfo> Elements, JSMethodResolutionFailure? Failure);
}
