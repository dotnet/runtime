// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Linq;
using System.Runtime.InteropServices.JavaScript;

namespace Microsoft.Interop.JavaScript
{
    // The JSMarshalAs annotation of a parameter or a return value: a tree like the JSType classes it names, one record per shape.
    // The parser builds the case that matches the class, so a Promise always has its result and an Array its element, and a simple JS type has no children.
    internal abstract record JSTypeAnnotation
    {
        private protected JSTypeAnnotation(JSTypeFlags type, string displayString)
        {
            Type = type;
            DisplayString = displayString;
        }

        // The JS type that the annotation names. The leaf rules read it for any annotation: a Promise, an Array and a Function name a JS type that no leaf accepts.
        public JSTypeFlags Type { get; }

        // The annotation as it is written in the attribute, for the message about a type that cannot have it.
        public string DisplayString { get; }
    }

    // An annotation with a part where a JSType belongs but something else is written: a C# type such as int, or a type that does not exist, or a Promise or an Array with the wrong number of type arguments.
    // It stands for the whole annotation. The method resolver reports it, so the type resolver never sees one.
    internal sealed record JSInvalidAnnotation : JSTypeAnnotation
    {
        public static readonly JSInvalidAnnotation Instance = new();

        private JSInvalidAnnotation() : base(JSTypeFlags.None, string.Empty)
        {
        }
    }

    // A JS type without type arguments. A Promise, an Array or a Function is never simple: the parser builds the case for it.
    internal sealed record JSSimpleAnnotation : JSTypeAnnotation
    {
        public JSSimpleAnnotation(JSTypeFlags type) : base(type, $"JSType.{type}")
        {
        }
    }

    // A type without the attribute.
    internal sealed record JSMissingAnnotation : JSTypeAnnotation
    {
        public static readonly JSMissingAnnotation Instance = new();

        private JSMissingAnnotation() : base(JSTypeFlags.Missing, string.Empty)
        {
        }
    }

    internal sealed record JSPromiseAnnotation(JSTypeAnnotation Result) : JSTypeAnnotation(JSTypeFlags.Promise, $"JSType.Promise<{Result.DisplayString}>");

    internal sealed record JSArrayAnnotation(JSTypeAnnotation Element) : JSTypeAnnotation(JSTypeFlags.Array, $"JSType.Array<{Element.DisplayString}>");

    // JSType.Function<T...>: the annotations of the arguments and, for a Func, of the result as the last one.
    internal sealed record JSFunctionAnnotation(SequenceEqualImmutableArray<JSTypeAnnotation> Arguments)
        : JSTypeAnnotation(JSTypeFlags.Function, Arguments.Array.IsEmpty
            ? "JSType.Function"
            : $"JSType.Function<{string.Join(", ", Arguments.Array.Select(static argument => argument.DisplayString))}>");
}
