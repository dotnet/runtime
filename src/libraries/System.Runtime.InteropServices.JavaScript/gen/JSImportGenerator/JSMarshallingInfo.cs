// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;

namespace Microsoft.Interop.JavaScript
{
    internal record JSMarshallingInfo(MarshallingInfo Inner, JSTypeInfo TypeInfo) : MarshallingInfo
    {
        protected JSMarshallingInfo()
            :this(NoMarshallingInfo.Instance, new JSInvalidTypeInfo())
        {
            Inner = null;
        }

        public JSTypeFlags JSType { get; init; }
        public SequenceEqualImmutableArray<JSTypeFlags>? JSTypeArguments { get; init; }
        // the same arguments with their own type arguments, for a Task or delegate that nests an array, a delegate or a Task
        public SequenceEqualImmutableArray<JSTypeArgument>? NestedJSTypeArguments { get; init; }

        private SequenceEqualImmutableArray<TypePositionInfo> _elementDependencies = new(ImmutableArray<TypePositionInfo>.Empty);
        public override IEnumerable<TypePositionInfo> ElementDependencies => _elementDependencies;

        public JSMarshallingInfo AddElementDependencies(IEnumerable<TypePositionInfo> elementDependencies)
        {
            return this with { _elementDependencies = _elementDependencies.Array.AddRange(elementDependencies).ToSequenceEqual() };
        }
    }

    // One type argument of a JSType: JSType.Promise<JSType.Array<JSType.Number>> has the argument Array, whose argument is Number.
    internal sealed record JSTypeArgument(JSTypeFlags Type, SequenceEqualImmutableArray<JSTypeArgument> Arguments)
    {
        public SequenceEqualImmutableArray<JSTypeFlags> ArgumentTypes => Arguments.Select(static argument => argument.Type).ToSequenceEqualImmutableArray();
    }

    internal sealed record JSMissingMarshallingInfo : JSMarshallingInfo
    {
        public JSMissingMarshallingInfo(JSTypeInfo typeInfo)
        {
            JSType = JSTypeFlags.Missing;
            TypeInfo = typeInfo;
        }
    }
}
