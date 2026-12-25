// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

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
        protected static void WriteMarshallingLambdas(IndentedTextWriter writer, JSTypeInfo typeInfo, JSBindingType bindingType, bool toManaged, int depth)
        {
            switch (typeInfo)
            {
                case JSTaskTypeInfo task when task.ResultTypeInfo.KnownType != KnownManagedType.Void:
                    writer.Write(", ");
                    WriteMarshallingLambda(writer, task.ResultTypeInfo, bindingType.Arguments![0], "__task_result_arg", "__task_result", toManaged, depth);
                    break;
                case JSFunctionTypeInfo function:
                    for (int i = 0; i < function.ArgsTypeInfo.Length; i++)
                    {
                        // JS calls the delegate when it goes to JS, and C# when it comes from JS: arguments go the other way, the result the same way
                        bool isReturn = !function.IsAction && i == function.ArgsTypeInfo.Length - 1;
                        string index = (i + 1).ToString(CultureInfo.InvariantCulture);
                        writer.Write(", ");
                        WriteMarshallingLambda(writer, function.ArgsTypeInfo[i], bindingType.Arguments![i], "__delegate_arg_arg" + index, "__delegate_arg" + index, toManaged == isReturn, depth);
                    }
                    break;
            }
        }

        private static void WriteMarshallingLambda(
            IndentedTextWriter writer,
            JSTypeInfo sourceType,
            JSBindingType bindingType,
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
            string method = toManaged ? GetToManagedMethod(bindingType.Kind) : GetToJSMethod(bindingType.Kind);
            writer.WriteLine($"static (ref {Constants.JSMarshalerArgumentGlobal} {argumentIdentifier}, {modifier}{sourceType.FullTypeName} {managedIdentifier}) =>");
            writer.WriteLine('{');
            writer.Indent++;
            writer.Write($"{argumentIdentifier}.{method}({modifier}{managedIdentifier}");
            WriteMarshallingLambdas(writer, sourceType, bindingType, toManaged, depth + 1);
            writer.WriteLine(");");
            writer.Indent--;
            writer.Write('}');
        }
    }
}
