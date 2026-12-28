// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using SourceGenerators;
using ImportStubContext = Microsoft.Interop.JavaScript.JSMethodStubPipeline.StubGenerationContext;

[assembly: System.Resources.NeutralResourcesLanguage("en-US")]

namespace Microsoft.Interop.JavaScript
{
    [Generator]
    public sealed class JSImportGenerator : IIncrementalGenerator
    {
        public static class StepNames
        {
            public const string CalculateStubInformation = JSMethodStubPipeline.CalculateStubInformationStep;
            public const string GenerateSingleStub = nameof(GenerateSingleStub);
        }

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            IncrementalValuesProvider<string> generateSingleStub = JSMethodStubPipeline
                .GetStubContexts(context, Constants.JSImportAttribute)
                .Select(static (data, ct) => data.CanGenerate ? GenerateSource(data) : GeneratePlaceholder(data))
                .WithComparer(StringComparer.Ordinal)
                .WithTrackingName(StepNames.GenerateSingleStub);

            context.RegisterConcatenatedOutputs(generateSingleStub, "JSImports.g.cs");
        }

        private static string GenerateSource(ImportStubContext incrementalContext)
        {
            var diagnostics = new GeneratorDiagnosticsBag(new DescriptorProvider(), incrementalContext.DiagnosticLocation, SR.ResourceManager, typeof(FxResources.Microsoft.Interop.JavaScript.JSImportGenerator.SR));
            const int NumImplicitArguments = 2;
            ImmutableArray<TypePositionInfo> originalElementInfo = incrementalContext.SignatureContext.SignatureContext.ElementTypeInformation;
            ImmutableArray<TypePositionInfo>.Builder typeInfoBuilder = ImmutableArray.CreateBuilder<TypePositionInfo>(originalElementInfo.Length + NumImplicitArguments);

            TypePositionInfo nativeOnlyParameterTemplate = new TypePositionInfo(
                SpecialTypeInfo.Void,
                JSMarshallingInfo.CreateMissing(new JSInvalidTypeInfo("")))
            {
                ManagedIndex = TypePositionInfo.UnsetIndex,
            };

            typeInfoBuilder.Add(nativeOnlyParameterTemplate with
            {
                InstanceIdentifier = Constants.ArgumentException,
                NativeIndex = 0,
            });
            typeInfoBuilder.Add(nativeOnlyParameterTemplate with
            {
                InstanceIdentifier = Constants.ArgumentReturn,
                NativeIndex = 1,
            });

            bool hasReturn = false;
            foreach (TypePositionInfo info in originalElementInfo)
            {
                // The implicit arguments establish ambient state before any parameter is marshalled.
                TypePositionInfo updatedInfo = info with
                {
                    MarshallingAttributeInfo = info.MarshallingAttributeInfo is JSMarshallingInfo jsInfo
                        ? jsInfo.AddElementDependencies([typeInfoBuilder[0], typeInfoBuilder[1]])
                        : info.MarshallingAttributeInfo,
                };

                if (info.IsManagedReturnPosition)
                {
                    hasReturn = info.ManagedType != SpecialTypeInfo.Void;
                }

                typeInfoBuilder.Add(info.IsNativeReturnPosition
                    ? updatedInfo
                    : updatedInfo with { NativeIndex = updatedInfo.NativeIndex + NumImplicitArguments });
            }

            var stubGenerator = new ManagedToNativeStubGenerator(
                typeInfoBuilder.ToImmutable(),
                setLastError: false,
                diagnostics,
                new JSGeneratorResolver(),

                new CodeEmitOptions(SkipInit: true));

            var writer = new IndentedTextWriter();
            incrementalContext.ContainingSyntaxContext.WriteTo(
                writer,
                (Context: incrementalContext, Generator: stubGenerator, HasReturn: hasReturn),
                static (writer, state) => WriteImport(writer, state.Context, state.Generator, state.HasReturn));
            return writer.ToString();
        }

        // The project does not build, so this never runs. It only gives the partial method an implementation.
        private static string GeneratePlaceholder(ImportStubContext context)
        {
            if (context.PlaceholderSignature is not { } signature)
            {
                return "";
            }

            // a containing type that is not partial is then reported on that type (CS0260), and not as a second type in generated code
            ContainingSyntaxContext containingTypes = context.ContainingSyntaxContext with
            {
                ContainingSyntax = context.ContainingSyntaxContext.ContainingSyntax
                    .Select(static type => type with { Modifiers = CodeWriterHelpers.AddModifier(type.Modifiers, "partial") })
                    .ToImmutableArray(),
            };
            return containingTypes.WrapMemberInContainingSyntax($"{signature} => throw new global::System.NotSupportedException();");
        }

        private static void WriteImport(
            IndentedTextWriter writer,
            ImportStubContext context,
            ManagedToNativeStubGenerator stubGenerator,
            bool hasReturn)
        {
            const string LocalFunctionName = "__InvokeJSFunction";
            SignatureContext signature = context.SignatureContext.SignatureContext;
            writer.WriteLine($"[{Constants.DebuggerNonUserCodeAttribute}]");
            writer.WriteLine($"[{Constants.SupportedOSPlatformAttribute}({CodeWriterHelpers.StringLiteral(Constants.BrowserPlatform)})]");
            writer.WriteLine($"{string.Join(" ", context.StubMethodSyntaxTemplate.Modifiers)} {signature.StubReturnType} {context.StubMethodSyntaxTemplate.Identifier}({string.Join(", ", signature.StubParameters.Select(static parameter => parameter.Declaration))})");
            using (writer.WriteBlock())
            {
                // Under the updated rules a type-level modifier does not establish an unsafe context.
                writer.WriteLine("unsafe");
                using (writer.WriteBlock())
                {
                    WriteBinding(writer, context.Declaration.Import!, context.SignatureContext);
                    writer.WriteLine();
                    stubGenerator.GenerateStubBody(writer, LocalFunctionName);
                    writer.WriteLine();
                    WriteInvokeFunction(writer, LocalFunctionName, context.SignatureContext, stubGenerator.GenerateTargetMethodSignatureData(), hasReturn);
                }
            }
            writer.WriteLine();
            writer.WriteLine($"static {Constants.JSFunctionSignatureGlobal} {context.SignatureContext.BindingName};");
        }

        private static void WriteBinding(IndentedTextWriter writer, JSImportInfo import, JSSignatureContext signature)
        {
            // not null: a method whose attribute cannot be read has no stub
            string functionName = CodeWriterHelpers.StringLiteral(import.FunctionName!);
            string moduleName = import.ModuleName is null ? "null" : CodeWriterHelpers.StringLiteral(import.ModuleName);
            string signatures = SignatureBindingHelpers.CreateSignaturesArgument(signature.SignatureContext.ElementTypeInformation);
            writer.WriteLine($"if ({signature.BindingName} == null)");
            using (writer.WriteBlock())
            {
                writer.WriteLine($"{signature.BindingName} = {Constants.JSFunctionSignatureGlobal}.{Constants.BindJSFunctionMethod}({functionName}, {moduleName}, {signatures});");
            }
        }

        private static void WriteInvokeFunction(
            IndentedTextWriter writer,
            string functionName,
            JSSignatureContext signatureContext,
            GeneratedMethodSignature signature,
            bool hasReturn)
        {
            string arguments = "[" + string.Join(", ", signature.Parameters.Select(static parameter => parameter.Identifier)) + "]";
            writer.WriteLine($"[{Constants.DebuggerNonUserCodeAttribute}]");
            writer.WriteLine($"{(hasReturn ? Constants.JSMarshalerArgumentGlobal : "void")} {functionName}{signature.ParameterList}");
            using (writer.WriteBlock())
            {
                if (hasReturn)
                {
                    writer.WriteLine($"{Constants.SpanGlobal}<{Constants.JSMarshalerArgumentGlobal}> {Constants.ArgumentsBuffer} = {arguments};");
                    writer.WriteLine($"{Constants.JSFunctionSignatureGlobal}.InvokeJS({signatureContext.BindingName}, {Constants.ArgumentsBuffer});");
                    writer.WriteLine($"return {Constants.ArgumentsBuffer}[1];");
                }
                else
                {
                    writer.WriteLine($"{Constants.JSFunctionSignatureGlobal}.InvokeJS({signatureContext.BindingName}, {arguments});");
                }
            }
        }
    }
}
