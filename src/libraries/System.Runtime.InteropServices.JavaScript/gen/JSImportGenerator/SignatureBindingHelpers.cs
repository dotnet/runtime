// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;

namespace Microsoft.Interop.JavaScript
{
    internal static class SignatureBindingHelpers
    {
        public static string CreateSignaturesArgument(ImmutableArray<TypePositionInfo> elements, StubCodeContext context)
        {
            var writer = new IndentedTextWriter();
            writer.Write('[');
            bool first = true;
            foreach (TypePositionInfo element in elements.Where(static element => element.NativeIndex != TypePositionInfo.UnsetIndex).OrderBy(static element => element.NativeIndex))
            {
                if (!first)
                {
                    writer.Write(", ");
                }
                first = false;

                WriteBindingType(writer, JSGeneratorResolver.GetMarshallerTypeForBinding(element, context));
            }
            writer.Write(']');
            return writer.ToString();
        }

        // A leaf is written as the JSMarshalerType property, and a type with children as the call of the JSMarshalerType factory, e.g. Task(Array(Int32)).
        private static void WriteBindingType(IndentedTextWriter writer, JSBindingType bindingType)
        {
            writer.Write(MarshalerKindName(bindingType.Kind));
            if (bindingType.Arguments is not null)
            {
                writer.Write('(');
                for (int i = 0; i < bindingType.Arguments.Length; i++)
                {
                    if (i > 0)
                    {
                        writer.Write(", ");
                    }
                    WriteBindingType(writer, bindingType.Arguments[i]);
                }
                writer.Write(')');
            }
        }

        private static string MarshalerKindName(MarshalerKind marshalerKind)
        {
            return Constants.JSMarshalerTypeGlobalDot + marshalerKind;
        }
    }

    // A marshaler type with the marshaler types of its children, in the order the JSMarshalerType factory takes them; Arguments is null for a leaf.
    internal sealed record JSBindingType(MarshalerKind Kind, JSBindingType[]? Arguments = null);
}
