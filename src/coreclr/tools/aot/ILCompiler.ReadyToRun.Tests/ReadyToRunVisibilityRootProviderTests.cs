// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

extern alias crossgen2;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using crossgen2::ILCompiler;
using crossgen2::Internal.JitInterface;

using ILCompiler.ReadyToRun.Tests.TestCasesRunner;

using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

using Xunit;

namespace ILCompiler.ReadyToRun.Tests;

public class ReadyToRunVisibilityRootProviderTests
{
    [Fact]
    public void StringConstructorFactoriesAreVisibilityRoots()
    {
        ReadyToRunCompilerContext context = CreateCoreLibContext(out EcmaModule coreLib);
        Assert.True(ReadyToRunVisibilityRootProvider.UseVisibilityBasedRootProvider(coreLib));

        RecordingRootingServiceProvider roots = new();
        new ReadyToRunVisibilityRootProvider(coreLib).AddCompilationRoots(roots);

        MetadataType stringType = (MetadataType)context.GetWellKnownType(WellKnownType.String);
        List<MethodDesc> constructors = new();
        foreach (MethodDesc method in stringType.GetMethods())
        {
            if (method.IsConstructor && method.IsInternalCall)
            {
                constructors.Add(method);
            }
        }
        Assert.NotEmpty(constructors);
        foreach (MethodDesc constructor in constructors)
        {
            MethodSignatureBuilder signature = new(constructor.Signature)
            {
                Flags = MethodSignatureFlags.Static,
                ReturnType = stringType,
            };
            MethodDesc? factory = stringType.GetMethod("Ctor"u8, signature.ToSignature());
            Assert.NotNull(factory);
            Assert.Contains(factory, roots.Methods);
        }

        MethodDesc? privateHelper = stringType.GetMethod("CreateStringForSByteConstructor"u8, null);
        Assert.NotNull(privateHelper);
        Assert.DoesNotContain(privateHelper, roots.Methods);
    }

    [Fact]
    public void XmlSignatureEntriesRootOnlyTheMatchingOverload()
    {
        CreateCoreLibContext(out EcmaModule coreLib);
        const string Descriptor = """
            <linker>
              <assembly fullname="System.Private.CoreLib">
                <type fullname="System.DateTime">
                  <method signature="System.Void .ctor(System.Int64)" />
                </type>
              </assembly>
            </linker>
            """;
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(Descriptor));
        RecordingRootingServiceProvider roots = new();
        new ReadyToRunXmlRootProvider(stream, default, coreLib, "test descriptor").AddCompilationRoots(roots);

        MetadataType dateTime = coreLib.GetType("System"u8, "DateTime"u8);
        MethodDesc? int64Constructor = null;
        MethodDesc? dateConstructor = null;
        foreach (MethodDesc method in dateTime.GetMethods())
        {
            if (!method.IsConstructor)
                continue;

            MethodSignature signature = method.Signature;
            if (signature.Length == 1 && signature[0].IsWellKnownType(WellKnownType.Int64))
                int64Constructor = method;
            else if (signature.Length == 3 && signature[0].IsWellKnownType(WellKnownType.Int32) &&
                signature[1].IsWellKnownType(WellKnownType.Int32) && signature[2].IsWellKnownType(WellKnownType.Int32))
                dateConstructor = method;
        }

        Assert.NotNull(int64Constructor);
        Assert.NotNull(dateConstructor);
        Assert.Contains(int64Constructor, roots.Methods);
        Assert.DoesNotContain(dateConstructor, roots.Methods);
    }

    private static ReadyToRunCompilerContext CreateCoreLibContext(out EcmaModule coreLib)
    {
        string targetArchitecture = TestPaths.TargetArchitecture.ToLowerInvariant();
        string targetOS = TestPaths.TargetOS.ToLowerInvariant();
        TargetArchitecture architecture = targetArchitecture switch
        {
            "armel" => TargetArchitecture.ARM,
            "wasm" => TargetArchitecture.Wasm32,
            _ => Enum.Parse<TargetArchitecture>(targetArchitecture, ignoreCase: true),
        };
        TargetOS operatingSystem = targetOS switch
        {
            "android" => TargetOS.Linux,
            "win" => TargetOS.Windows,
            _ => Enum.Parse<TargetOS>(targetOS, ignoreCase: true),
        };
        TargetAbi abi = targetArchitecture == "armel" ||
            (targetOS == "android" && architecture == TargetArchitecture.ARM)
            ? TargetAbi.NativeAotArmel : TargetAbi.NativeAot;
        bool targetAllowsRuntimeCodeGeneration = operatingSystem is not
            (TargetOS.iOS or TargetOS.iOSSimulator or TargetOS.MacCatalyst or TargetOS.tvOS or
             TargetOS.tvOSSimulator or TargetOS.Browser or TargetOS.Wasi)
            && architecture is not TargetArchitecture.Wasm32;
        bool targetIsSingleThreaded = architecture is TargetArchitecture.Wasm32;
        InstructionSetSupport instructionSetSupport = new(default, default, architecture);
        TargetDetails target = new(architecture, operatingSystem, abi, instructionSetSupport.GetVectorTSimdVector());
        ReadyToRunCompilerContext context = new(target, SharedGenericsMode.CanonicalReferenceTypes,
            bubbleIncludesCoreModule: true, targetAllowsRuntimeCodeGeneration, targetIsSingleThreaded,
            instructionSetSupport, oldTypeSystemContext: null)
        {
            InputFilePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["System.Private.CoreLib"] = TestPaths.SystemPrivateCoreLibPath,
            },
            ReferenceFilePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        };
        coreLib = (EcmaModule)context.GetModuleForSimpleName("System.Private.CoreLib");
        context.SetSystemModule(coreLib);
        context.SetCompilationGroup(new ReadyToRunSingleAssemblyCompilationModuleGroup(new ReadyToRunCompilationModuleGroupConfig
        {
            Context = context,
            IsInputBubble = true,
            CompilationModuleSet = [coreLib],
            VersionBubbleModuleSet = [coreLib],
            CrossModuleInlineable = [],
            InstructionSetSupport = instructionSetSupport,
        }));
        return context;
    }

    private sealed class RecordingRootingServiceProvider : IRootingServiceProvider
    {
        public HashSet<MethodDesc> Methods { get; } = new();

        public void AddCompilationRoot(MethodDesc method, bool rootMinimalDependencies, string reason, bool isJitHelper = false)
        {
            Methods.Add(method);
        }
    }
}
