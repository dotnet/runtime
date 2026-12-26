// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.Interop.JavaScript
{
    internal enum JSTypeResolutionFailureKind
    {
        Unsupported,
        NeedsAnnotation,
        Reason,
    }

    internal readonly record struct JSTypeResolutionFailure(JSTypeResolutionFailureKind Kind, string? Reason = null);

    internal readonly record struct JSTypeResolution
    {
        private JSTypeResolution(JSMarshalerTypeNode? node, JSTypeResolutionFailure failure)
        {
            Node = node;
            Failure = failure;
        }

        public JSMarshalerTypeNode? Node { get; }

        public JSTypeResolutionFailure Failure { get; }

        public static implicit operator JSTypeResolution(JSMarshalerTypeNode node) => new(node, default);

        public static implicit operator JSTypeResolution(JSTypeResolutionFailure failure) => new(null, failure);
    }
}
