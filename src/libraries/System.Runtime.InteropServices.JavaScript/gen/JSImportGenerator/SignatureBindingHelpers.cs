// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;

namespace Microsoft.Interop.JavaScript
{
    internal static class SignatureBindingHelpers
    {
        public static string CreateSignaturesArgument(ImmutableArray<TypePositionInfo> elements)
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

                WriteBindingType(writer, JSGeneratorResolver.GetMarshallerTypeForBinding(element));
            }
            writer.Write(']');
            return writer.ToString();
        }

        // A type without type arguments is written as the JSMarshalerType property, and any other as the call of the JSMarshalerType factory with the types of its element, result or arguments,
        // e.g. Task(Array(Int32)). A Task without a result and a delegate without arguments are written with empty parentheses.
        private static void WriteBindingType(IndentedTextWriter writer, JSMarshalerTypeNode node)
        {
            writer.Write(MarshalerKindName(node.Kind));
            switch (node)
            {
                case JSSimpleNode:
                    break;
                case JSNullableNode nullable:
                    WriteChildren(writer, [nullable.Underlying]);
                    break;
                case JSArrayNode array:
                    WriteChildren(writer, [array.Element]);
                    break;
                case JSViewNode view:
                    WriteChildren(writer, [view.Element]);
                    break;
                case JSTaskNode { Result: { } result }:
                    WriteChildren(writer, [result]);
                    break;
                case JSTaskNode:
                    WriteChildren(writer, []);
                    break;
                case JSDelegateNode function:
                    WriteChildren(writer, function.Arguments.Array);
                    break;
                default:
                    throw new UnreachableException();
            }
        }

        private static void WriteChildren(IndentedTextWriter writer, IReadOnlyList<JSMarshalerTypeNode> children)
        {
            writer.Write('(');
            for (int i = 0; i < children.Count; i++)
            {
                if (i > 0)
                {
                    writer.Write(", ");
                }
                WriteBindingType(writer, children[i]);
            }
            writer.Write(')');
        }
        private static string MarshalerKindName(MarshalerKind marshalerKind)
        {
            return Constants.JSMarshalerTypeGlobalDot + marshalerKind;
        }
    }
}
