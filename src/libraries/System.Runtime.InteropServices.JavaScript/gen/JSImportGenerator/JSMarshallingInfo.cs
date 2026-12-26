// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.InteropServices.JavaScript;

namespace Microsoft.Interop.JavaScript
{
    // The shape of the type at the root, as NoSpanAndTaskMixingResolver needs it: it is decided by the type alone, also where the type cannot be marshaled.
    internal enum JSRootShape
    {
        Other,
        Span,
        Task,
    }

    // What the generator knows about a parameter or a return value: what its type and JSMarshalAs annotation resolve to.
    internal record JSMarshallingInfo(MarshallingInfo Inner, JSTypeResolution Resolution, JSRootShape Shape) : MarshallingInfo
    {
        // The annotation is Missing for a type without a JSMarshalAs attribute.
        public static JSMarshallingInfo Create(JSTypeInfo typeInfo, JSTypeAnnotation annotation)
        {
            return new JSMarshallingInfo(NoMarshallingInfo.Instance, JSTypeResolver.Resolve(typeInfo, annotation), typeInfo switch
            {
                JSSpanTypeInfo => JSRootShape.Span,
                JSTaskTypeInfo => JSRootShape.Task,
                _ => JSRootShape.Other,
            });
        }

        public static JSMarshallingInfo CreateMissing(JSTypeInfo typeInfo) => Create(typeInfo, JSMissingAnnotation.Instance);

        private SequenceEqualImmutableArray<TypePositionInfo> _elementDependencies = new(ImmutableArray<TypePositionInfo>.Empty);
        public override IEnumerable<TypePositionInfo> ElementDependencies => _elementDependencies;

        public JSMarshallingInfo AddElementDependencies(IEnumerable<TypePositionInfo> elementDependencies)
        {
            return this with { _elementDependencies = _elementDependencies.Array.AddRange(elementDependencies).ToSequenceEqual() };
        }
    }
}
