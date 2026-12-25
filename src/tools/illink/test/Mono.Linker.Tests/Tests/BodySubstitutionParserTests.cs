// Copyright (c) .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.IO;
using System.Text;
using Mono.Cecil;
using Mono.Linker.Steps;
using Mono.Linker.Tests.TestCasesRunner;
using Xunit;

namespace Mono.Linker.Tests.Tests;

public class BodySubstitutionParserTests
{
    [Theory]
    [InlineData(false, 2128, "out parameter")]
    [InlineData(true, 2129, "parameterless constructor")]
    public void InvalidStubIsNotRegistered(bool constructor, int warningCode, string reason)
    {
        var logger = new TrimmingTestLogger();
        var context = new LinkContext(new Pipeline(), logger, string.Empty);
        using var assembly = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("Target", new Version()), "Target", ModuleKind.Dll);
        context.Resolver.CacheAssembly(assembly);

        var module = assembly.MainModule;
        var baseType = new TypeDefinition("Example", "Base", TypeAttributes.Public, module.TypeSystem.Object);
        module.Types.Add(baseType);
        var baseConstructor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, module.TypeSystem.Void);
        baseConstructor.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
        baseType.Methods.Add(baseConstructor);

        var type = new TypeDefinition("Example", "Derived", TypeAttributes.Public, baseType);
        module.Types.Add(type);

        var method = constructor
            ? new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, module.TypeSystem.Void)
            : new MethodDefinition("GetValue", MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.Boolean);
        if (!constructor)
            method.Parameters.Add(new ParameterDefinition("value", ParameterAttributes.Out, new ByReferenceType(module.TypeSystem.Int32)));
        type.Methods.Add(method);
        var originalBody = method.Body;

        string signature = constructor ? "System.Void .ctor()" : "System.Boolean GetValue(System.Int32&amp;)";
        string value = constructor ? "" : " value=\"true\"";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes($"""
            <linker>
              <assembly fullname="Target">
                <type fullname="Example.Derived">
                  <method signature="{signature}" body="stub"{value} />
                </type>
              </assembly>
            </linker>
            """));
        new BodySubstitutionParser(context, stream, "substitutions.xml").Parse(context.Annotations.MemberActions.PrimarySubstitutionInfo);
        context.FlushCachedWarnings();

        var message = Assert.Single(logger.GetLoggedMessages());
        Assert.Equal(MessageCategory.Warning, message.Category);
        Assert.Equal(warningCode, message.Code);
        var origin = Assert.IsType<MessageOrigin>(message.Origin);
        Assert.Equal("substitutions.xml", origin.FileName);
        Assert.Equal(4, origin.SourceLine);
        Assert.Equal(8, origin.SourceColumn);
        Assert.Contains(method.GetDisplayName(), message.Text);
        Assert.Contains(reason, message.Text);
        Assert.Equal(MethodAction.Nothing, context.Annotations.GetAction(method));
        Assert.False(context.Annotations.TryGetMethodStubValue(method, out _));

        context.Annotations.SetAction(assembly, AssemblyAction.Link);
        new CodeRewriterStep().Process(context);
        Assert.Same(originalBody, method.Body);
    }
}
