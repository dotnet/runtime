// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

extern alias crossgen2;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using ILCompiler.ReadyToRun.Tests.TestCasesRunner;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;
using Xunit;

using crossgen2::ILCompiler;
using crossgen2::ILCompiler.IBC;
using crossgen2::Internal.Pgo;

namespace ILCompiler.ReadyToRun.Tests;

public class MIbcProfileParserTests
{
    private static (ReadyToRunCompilerContext Context, EcmaModule CoreLib) CreateCompilerContext()
    {
        string targetArchitecture = TestPaths.TargetArchitecture;
        string targetOS = TestPaths.TargetOS;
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
        TargetAbi abi =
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
        EcmaModule coreLib = (EcmaModule)context.GetModuleForSimpleName("System.Private.CoreLib");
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
        return (context, coreLib);
    }

    private sealed class MibcGroupBuilder : IPgoEncodedValueEmitter<TypeSystemEntityOrUnknown, TypeSystemEntityOrUnknown>
    {
        private readonly MetadataBuilder _metadata = new();
        private readonly BlobBuilder _ilStorage = new();
        private readonly MethodBodyStreamEncoder _ilStream;
        private readonly BlobHandle _voidMethodSig;

        public MibcGroupBuilder(EcmaModule coreLib)
        {
            _ilStream = new MethodBodyStreamEncoder(_ilStorage);

            _metadata.AddModule(
                generation: 0,
                moduleName: _metadata.GetOrAddString("test.mibc.dll"),
                mvid: _metadata.GetOrAddGuid(Guid.NewGuid()),
                encId: default,
                encBaseId: default);

            _metadata.AddAssembly(
                name: _metadata.GetOrAddString("test.mibc"),
                version: new Version(1, 0, 0, 0),
                culture: default,
                publicKey: default,
                flags: 0,
                hashAlgorithm: AssemblyHashAlgorithm.None);

            // Global <Module> TypeDefinition (row 1)
            _metadata.AddTypeDefinition(
                attributes: default,
                @namespace: default,
                name: _metadata.GetOrAddString("<Module>"),
                baseType: default,
                fieldList: MetadataTokens.FieldDefinitionHandle(1),
                methodList: MetadataTokens.MethodDefinitionHandle(1));

            BlobBuilder voidSig = new();
            new BlobEncoder(voidSig).MethodSignature().Parameters(0, r => r.Void(), _ => { });
            _voidMethodSig = _metadata.GetOrAddBlob(voidSig);

            AssemblyNameInfo coreLibName = coreLib.Assembly.GetName();
            ImmutableArray<byte> pkt = coreLibName.PublicKeyOrToken;
            AssemblyReferenceHandle coreLibRef = _metadata.AddAssemblyReference(
                name: _metadata.GetOrAddString("System.Private.CoreLib"),
                version: coreLibName.Version ?? new Version(0, 0, 0, 0),
                culture: default,
                publicKeyOrToken: !pkt.IsDefaultOrEmpty ? _metadata.GetOrAddBlob(pkt) : default,
                flags: default,
                hashValue: default);

            TypeReferenceHandle objectTypeRef = _metadata.AddTypeReference(
                resolutionScope: coreLibRef,
                @namespace: _metadata.GetOrAddString("System"),
                name: _metadata.GetOrAddString("Object"));

            BlobBuilder toStringSig = new();
            new BlobEncoder(toStringSig).MethodSignature(isInstanceMethod: true).Parameters(0, r => r.Type().String(), _ => { });
            ResolvableToString = _metadata.AddMemberReference(objectTypeRef, _metadata.GetOrAddString("ToString"), _metadata.GetOrAddBlob(toStringSig));

            BlobBuilder getHashCodeSig = new();
            new BlobEncoder(getHashCodeSig).MethodSignature(isInstanceMethod: true).Parameters(0, r => r.Type().Int32(), _ => { });
            ResolvableGetHashCode = _metadata.AddMemberReference(objectTypeRef, _metadata.GetOrAddString("GetHashCode"), _metadata.GetOrAddBlob(getHashCodeSig));

            BlobBuilder instanceVoidSig = new();
            new BlobEncoder(instanceVoidSig).MethodSignature(isInstanceMethod: true).Parameters(0, r => r.Void(), _ => { });
            BlobHandle instanceVoidSigHandle = _metadata.GetOrAddBlob(instanceVoidSig);

            ResolvableCtor = _metadata.AddMemberReference(objectTypeRef, _metadata.GetOrAddString(".ctor"), instanceVoidSigHandle);
            UnresolvableMissingMethodOnExistingType = _metadata.AddMemberReference(objectTypeRef, _metadata.GetOrAddString("DoesNotExistInCoreLib"), instanceVoidSigHandle);

            AssemblyReferenceHandle missingAsmRef = _metadata.AddAssemblyReference(
                name: _metadata.GetOrAddString("MissingAssembly"),
                version: new Version(1, 0, 0, 0),
                culture: default,
                publicKeyOrToken: default,
                flags: default,
                hashValue: default);
            TypeReferenceHandle missingTypeRef = _metadata.AddTypeReference(
                resolutionScope: missingAsmRef,
                @namespace: _metadata.GetOrAddString("MissingNs"),
                name: _metadata.GetOrAddString("MissingType"));
            UnresolvableMissingAssemblyMethod = _metadata.AddMemberReference(missingTypeRef, _metadata.GetOrAddString("MissingMethod"), instanceVoidSigHandle);
        }

        public EntityHandle ResolvableToString { get; }
        public EntityHandle ResolvableGetHashCode { get; }
        public EntityHandle ResolvableCtor { get; }
        public EntityHandle UnresolvableMissingMethodOnExistingType { get; }
        public EntityHandle UnresolvableMissingAssemblyMethod { get; }

        private InstructionEncoder _activeGroupIL;

        public void EmitMethodEntry(
            InstructionEncoder il,
            EntityHandle methodHandle,
            double? exclusiveWeight = null,
            (EntityHandle Callee, int Weight)[]? callWeights = null,
            PgoSchemaElem[]? schemaData = null)
        {
            il.OpCode(ILOpCode.Ldtoken);
            il.Token(methodHandle);

            if (exclusiveWeight.HasValue)
            {
                il.LoadString(_metadata.GetOrAddUserString("ExclusiveWeight"));
                il.LoadConstantR8(exclusiveWeight.Value);
            }

            if (callWeights is { Length: > 0 })
            {
                il.LoadString(_metadata.GetOrAddUserString("WeightedCallData"));
                il.LoadConstantI4(callWeights.Length);
                foreach ((EntityHandle callee, int weight) in callWeights)
                {
                    il.OpCode(ILOpCode.Ldtoken);
                    il.Token(callee);
                    il.LoadConstantI4(weight);
                }
            }

            if (schemaData != null)
            {
                il.LoadString(_metadata.GetOrAddUserString("InstrumentationDataStart"));
                _activeGroupIL = il;
                PgoProcessor.EncodePgoData<TypeSystemEntityOrUnknown, TypeSystemEntityOrUnknown>(schemaData, this, emitAllElementsUnconditionally: true);
                _activeGroupIL = default;
            }

            il.OpCode(ILOpCode.Pop);
        }

        public ImmutableArray<byte> BuildPE(Action<InstructionEncoder> writeGroupEntries)
        {
            BlobBuilder groupIlBlob = new();
            InstructionEncoder groupIl = new(groupIlBlob);
            writeGroupEntries(groupIl);
            groupIl.OpCode(ILOpCode.Ret);

            int groupRva = _ilStream.AddMethodBody(groupIl, maxStack: 8);
            MethodDefinitionHandle groupMethodHandle = _metadata.AddMethodDefinition(
                MethodAttributes.Public | MethodAttributes.Static,
                MethodImplAttributes.IL,
                _metadata.GetOrAddString("Assemblies_System.Private.CoreLib;_1"),
                _voidMethodSig,
                groupRva,
                MetadataTokens.ParameterHandle(1));

            BlobBuilder dictIlBlob = new();
            InstructionEncoder dictIl = new(dictIlBlob);
            dictIl.LoadString(_metadata.GetOrAddUserString("System.Private.CoreLib;"));
            dictIl.OpCode(ILOpCode.Ldtoken);
            dictIl.Token(groupMethodHandle);
            dictIl.OpCode(ILOpCode.Pop);
            dictIl.OpCode(ILOpCode.Ret);

            int dictRva = _ilStream.AddMethodBody(dictIl, maxStack: 8);
            _metadata.AddMethodDefinition(
                MethodAttributes.Public | MethodAttributes.Static,
                MethodImplAttributes.IL,
                _metadata.GetOrAddString("AssemblyDictionary"),
                _voidMethodSig,
                dictRva,
                MetadataTokens.ParameterHandle(1));

            ManagedPEBuilder peBuilder = new(
                new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll),
                new MetadataRootBuilder(_metadata),
                _ilStorage);

            BlobBuilder peBlob = new();
            peBuilder.Serialize(peBlob);
            return ImmutableArray.Create(peBlob.ToArray());
        }

        void IPgoEncodedValueEmitter<TypeSystemEntityOrUnknown, TypeSystemEntityOrUnknown>.EmitLong(long value, long previousValue)
        {
            if (value is >= int.MinValue and <= int.MaxValue)
            {
                _activeGroupIL.LoadConstantI4(checked((int)value));
            }
            else
            {
                _activeGroupIL.LoadConstantI8(value);
            }
        }

        void IPgoEncodedValueEmitter<TypeSystemEntityOrUnknown, TypeSystemEntityOrUnknown>.EmitType(TypeSystemEntityOrUnknown type, TypeSystemEntityOrUnknown previousValue)
        {
            _activeGroupIL.LoadConstantI4(type.AsUnknown & 0x00FFFFFF);
        }

        void IPgoEncodedValueEmitter<TypeSystemEntityOrUnknown, TypeSystemEntityOrUnknown>.EmitMethod(TypeSystemEntityOrUnknown method, TypeSystemEntityOrUnknown previousValue)
        {
            _activeGroupIL.LoadConstantI4(method.AsUnknown & 0x00FFFFFF);
        }

        bool IPgoEncodedValueEmitter<TypeSystemEntityOrUnknown, TypeSystemEntityOrUnknown>.EmitDone()
        {
            _activeGroupIL.LoadString(_metadata.GetOrAddUserString("InstrumentationDataEnd"));
            return true;
        }
    }

    [Fact]
    public void UnresolvableEntryDoesNotDropFollowingEntry()
    {
        (ReadyToRunCompilerContext context, EcmaModule coreLib) = CreateCompilerContext();
        MetadataType objectType = (MetadataType)context.GetWellKnownType(WellKnownType.Object);
        MethodDesc toStringMethod = objectType.GetMethod("ToString"u8, null);
        MethodDesc getHashCodeMethod = objectType.GetMethod("GetHashCode"u8, null);

        MibcGroupBuilder builder = new(coreLib);
        ImmutableArray<byte> peBytes = builder.BuildPE(il =>
        {
            builder.EmitMethodEntry(il, builder.UnresolvableMissingMethodOnExistingType);
            builder.EmitMethodEntry(il, builder.ResolvableToString);
            builder.EmitMethodEntry(il, builder.UnresolvableMissingAssemblyMethod);
            builder.EmitMethodEntry(il, builder.ResolvableGetHashCode);
        });

        using PEReader peReader = new(peBytes);
        ProfileData profileData = MIbcProfileParser.ParseMIbcFile(
            context,
            peReader,
            new HashSet<string> { "System.Private.CoreLib" },
            onlyDefinedInAssembly: null);

        MethodProfileData[] entries = profileData.GetAllMethodProfileData().ToArray();
        Assert.Equal(2, entries.Length);
        Assert.NotNull(profileData.GetMethodProfileData(toStringMethod));
        Assert.NotNull(profileData.GetMethodProfileData(getHashCodeMethod));
    }

    [Fact]
    public void UnresolvableEntryWithOptionalDataDoesNotLeakIntoFollowingEntry()
    {
        (ReadyToRunCompilerContext context, EcmaModule coreLib) = CreateCompilerContext();
        MetadataType objectType = (MetadataType)context.GetWellKnownType(WellKnownType.Object);
        MethodDesc toStringMethod = objectType.GetMethod("ToString"u8, null);

        MibcGroupBuilder builder = new(coreLib);
        PgoSchemaElem[] schemaData =
        [
            new PgoSchemaElem
            {
                InstrumentationKind = PgoInstrumentationKind.BasicBlockIntCount,
                ILOffset = 0,
                Count = 1,
                DataLong = 777,
            }
        ];

        ImmutableArray<byte> peBytes = builder.BuildPE(il =>
        {
            builder.EmitMethodEntry(
                il,
                builder.UnresolvableMissingAssemblyMethod,
                exclusiveWeight: 1234.5,
                callWeights: [(builder.UnresolvableMissingMethodOnExistingType, 10), (builder.ResolvableCtor, 42)],
                schemaData: schemaData);
            builder.EmitMethodEntry(il, builder.ResolvableToString);
        });

        using PEReader peReader = new(peBytes);
        ProfileData profileData = MIbcProfileParser.ParseMIbcFile(
            context,
            peReader,
            new HashSet<string> { "System.Private.CoreLib" },
            onlyDefinedInAssembly: null);

        MethodProfileData[] entries = profileData.GetAllMethodProfileData().ToArray();
        Assert.Single(entries);

        MethodProfileData toStringData = profileData.GetMethodProfileData(toStringMethod);
        Assert.NotNull(toStringData);
        Assert.NotEqual(1234.5, toStringData.ExclusiveWeight);
        Assert.Null(toStringData.CallWeights);
        Assert.Null(toStringData.SchemaData);
    }

    [Fact]
    public void ConsecutiveUnresolvableEntriesPreserveFollowingEntryAndItsData()
    {
        (ReadyToRunCompilerContext context, EcmaModule coreLib) = CreateCompilerContext();
        MetadataType objectType = (MetadataType)context.GetWellKnownType(WellKnownType.Object);
        MethodDesc toStringMethod = objectType.GetMethod("ToString"u8, null);
        MethodDesc getHashCodeMethod = objectType.GetMethod("GetHashCode"u8, null);

        MibcGroupBuilder builder = new(coreLib);
        PgoSchemaElem[] unresolvableSchema =
        [
            new PgoSchemaElem
            {
                InstrumentationKind = PgoInstrumentationKind.BasicBlockIntCount,
                ILOffset = 0,
                Count = 1,
                DataLong = 999,
            }
        ];
        PgoSchemaElem[] toStringSchema =
        [
            new PgoSchemaElem
            {
                InstrumentationKind = PgoInstrumentationKind.BasicBlockIntCount,
                ILOffset = 4,
                Count = 1,
                DataLong = 123,
            }
        ];

        ImmutableArray<byte> peBytes = builder.BuildPE(il =>
        {
            builder.EmitMethodEntry(
                il,
                builder.UnresolvableMissingMethodOnExistingType,
                exclusiveWeight: 99.0,
                callWeights: [(builder.ResolvableCtor, 5)]);
            builder.EmitMethodEntry(
                il,
                builder.UnresolvableMissingAssemblyMethod,
                exclusiveWeight: 88.0,
                schemaData: unresolvableSchema);
            builder.EmitMethodEntry(
                il,
                builder.ResolvableToString,
                exclusiveWeight: 55.0,
                callWeights: [(builder.ResolvableGetHashCode, 7)],
                schemaData: toStringSchema);
        });

        using PEReader peReader = new(peBytes);
        ProfileData profileData = MIbcProfileParser.ParseMIbcFile(
            context,
            peReader,
            new HashSet<string> { "System.Private.CoreLib" },
            onlyDefinedInAssembly: null);

        MethodProfileData[] entries = profileData.GetAllMethodProfileData().ToArray();
        Assert.Single(entries);

        MethodProfileData toStringData = profileData.GetMethodProfileData(toStringMethod);
        Assert.NotNull(toStringData);
        Assert.Equal(55.0, toStringData.ExclusiveWeight);
        Assert.NotNull(toStringData.CallWeights);
        Assert.Single(toStringData.CallWeights);
        Assert.Equal(7, toStringData.CallWeights[getHashCodeMethod]);
        Assert.NotNull(toStringData.SchemaData);
        Assert.Single(toStringData.SchemaData);
        Assert.Equal(4, toStringData.SchemaData[0].ILOffset);
        Assert.Equal(123, toStringData.SchemaData[0].DataLong);
    }
}
