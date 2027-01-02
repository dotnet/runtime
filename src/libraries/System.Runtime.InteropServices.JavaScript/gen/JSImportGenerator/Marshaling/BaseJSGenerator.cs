// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices.JavaScript;

namespace Microsoft.Interop.JavaScript
{
    internal abstract class BaseJSGenerator(TypePositionInfo info, StubCodeContext codeContext) : IBoundMarshallingGenerator
    {
        private static readonly ValueTypeInfo s_jsMarshalerArgument = new(Constants.JSMarshalerArgumentGlobal, Constants.JSMarshalerArgument, IsByRefLike: false);

        public TypePositionInfo TypeInfo => info;

        public StubCodeContext CodeContext => codeContext;

        public ManagedTypeInfo NativeType => s_jsMarshalerArgument;

        public SignatureBehavior NativeSignatureBehavior => TypeInfo.IsByRef ? SignatureBehavior.PointerToNativeType : SignatureBehavior.NativeType;

        public ValueBoundaryBehavior ValueBoundaryBehavior => TypeInfo.IsByRef ? ValueBoundaryBehavior.AddressOfNativeIdentifier : ValueBoundaryBehavior.NativeIdentifier;

        public virtual bool UsesNativeIdentifier => true;

        public ByValueMarshalKindSupport SupportsByValueMarshalKind(ByValueContentsMarshalKind marshalKind, out GeneratorDiagnostic? diagnostic)
        {
            diagnostic = null;
            return ByValueMarshalKindSupport.NotSupported;
        }

        public virtual void Generate(IndentedTextWriter writer, StubIdentifierContext context)
        {
            MarshalDirection marshalDirection = MarshallerHelpers.GetMarshalDirection(TypeInfo, CodeContext);
            if (context.CurrentStage == StubIdentifierContext.Stage.Setup
                && marshalDirection == MarshalDirection.ManagedToUnmanaged
                && !TypeInfo.IsManagedReturnPosition)
            {
                var (_, js) = context.GetIdentifiers(TypeInfo);
                writer.WriteLine($"{TypeNames.GlobalAlias}{TypeNames.System_Runtime_CompilerServices_Unsafe}.SkipInit(out {js});");
            }
        }

        protected static string GetToManagedMethod(MarshalerKind marshalerKind)
        {
            return marshalerKind == MarshalerKind.BigInt64 ? Constants.ToManagedBigMethod : Constants.ToManagedMethod;
        }

        protected static string GetToJSMethod(MarshalerKind marshalerKind)
        {
            return marshalerKind == MarshalerKind.BigInt64 ? Constants.ToJSBigMethod : Constants.ToJSMethod;
        }

        // Writes the marshalling lambdas that the ToJS or ToManaged call of a Task or a delegate takes after the value:
        // one for a Task result, and one for each delegate argument and result. depth is how deep the lambdas sit inside other lambdas.
        protected static void WriteMarshallingLambdas(IndentedTextWriter writer, JSMarshalerTypeNode node, bool toManaged, int depth)
        {
            switch (node)
            {
                case JSTaskNode { Result: { } result }:
                    writer.Write(", ");
                    WriteMarshallingLambda(writer, result, "__task_result_arg", "__task_result", toManaged, depth);
                    break;
                case JSDelegateNode function:
                    ImmutableArray<JSMarshalerTypeNode> arguments = function.Arguments.Array;
                    for (int i = 0; i < arguments.Length; i++)
                    {
                        // JS calls the delegate when it goes to JS, and C# when it comes from JS: arguments go the other way, the result the same way
                        bool isReturn = !function.IsAction && i == arguments.Length - 1;
                        string index = (i + 1).ToString(CultureInfo.InvariantCulture);
                        writer.Write(", ");
                        WriteMarshallingLambda(writer, arguments[i], "__delegate_arg_arg" + index, "__delegate_arg" + index, toManaged == isReturn, depth);
                    }
                    break;
                case JSTaskNode:
                case JSSimpleNode:
                case JSNullableNode:
                case JSArrayNode:
                case JSViewNode:
                    // no lambdas: the code of the generator takes the value as it is
                    break;
                default:
                    throw new UnreachableException();
            }
        }

        private static void WriteMarshallingLambda(
            IndentedTextWriter writer,
            JSMarshalerTypeNode node,
            string argumentIdentifier,
            string managedIdentifier,
            bool toManaged,
            int depth)
        {
            if (depth > 0)
            {
                // a nested lambda must not reuse the parameter names of the lambdas around it
                string suffix = "_" + depth.ToString(CultureInfo.InvariantCulture);
                argumentIdentifier += suffix;
                managedIdentifier += suffix;
            }
            string modifier = toManaged ? "out " : "";
            // a nullable goes through the method for its underlying type: ToJSBig and ToManagedBig take a long? too
            MarshalerKind kind = node is JSNullableNode nullable ? nullable.Underlying.Kind : node.Kind;
            string method = toManaged ? GetToManagedMethod(kind) : GetToJSMethod(kind);
            writer.WriteLine($"static (ref {Constants.JSMarshalerArgumentGlobal} {argumentIdentifier}, {modifier}{node.ManagedTypeName} {managedIdentifier}) =>");
            writer.WriteLine('{');
            writer.Indent++;
            writer.Write($"{argumentIdentifier}.{method}({modifier}{managedIdentifier}");
            WriteMarshallingLambdas(writer, node, toManaged, depth + 1);
            writer.WriteLine(");");
            writer.Indent--;
            writer.Write('}');
        }
    }
}
