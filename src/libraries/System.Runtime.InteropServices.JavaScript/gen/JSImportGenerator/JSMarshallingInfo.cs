// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.InteropServices.JavaScript;

namespace Microsoft.Interop.JavaScript
{
    // What the parser knows about a parameter or a return value: its type and its JSMarshalAs annotation, Missing for a type without the attribute.
    // The parser sees one parameter at a time, so it cannot resolve them: JSMethodResolver does, with the whole method in view, and replaces this with a JSMarshallingInfo.
    internal sealed record JSUnresolvedMarshallingInfo(JSTypeInfo TypeInfo, JSTypeAnnotation Annotation) : MarshallingInfo
    {
        public static JSUnresolvedMarshallingInfo CreateMissing(JSTypeInfo typeInfo) => new(typeInfo, JSMissingAnnotation.Instance);
    }

    // What the generator knows about a parameter or a return value: what its type and JSMarshalAs annotation resolve to.
    internal sealed record JSMarshallingInfo(JSTypeResolution Resolution) : MarshallingInfo
    {
        // For an element that is made after the signature is resolved. The annotation is Missing for a type without a JSMarshalAs attribute.
        public static JSMarshallingInfo Create(JSTypeInfo typeInfo, JSTypeAnnotation annotation) => new(JSTypeResolver.Create(typeInfo, annotation).Resolve());

        public static JSMarshallingInfo CreateMissing(JSTypeInfo typeInfo) => Create(typeInfo, JSMissingAnnotation.Instance);

        private SequenceEqualImmutableArray<TypePositionInfo> _elementDependencies = new(ImmutableArray<TypePositionInfo>.Empty);
        public override IEnumerable<TypePositionInfo> ElementDependencies => _elementDependencies;

        public JSMarshallingInfo AddElementDependencies(IEnumerable<TypePositionInfo> elementDependencies)
        {
            return this with { _elementDependencies = _elementDependencies.Array.AddRange(elementDependencies).ToSequenceEqual() };
        }
    }
}
