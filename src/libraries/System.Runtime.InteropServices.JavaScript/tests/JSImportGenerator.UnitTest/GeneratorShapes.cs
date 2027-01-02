// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using Xunit;

namespace JSImportGenerator.Unit.Tests
{
    // The generator switches over the cases of the type info, the annotation and the marshaler node: JSTypeResolver over the type infos and annotations,
    // and JSGeneratorResolver and BaseJSGenerator over the nodes. A switch ends in an arm that throws, so a case that is added and not handled
    // would only fail when a user's code reaches it. These tests fail first: when one does, handle the new case in those switches and then list it here.
    public class GeneratorShapes
    {
        private static readonly Assembly s_generator = typeof(Microsoft.Interop.JavaScript.JSImportGenerator).Assembly;

        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "These tests inspect the untrimmed generator assembly.")]
        private static string[] CasesOf(string baseTypeName) => s_generator.GetTypes()
            .Where(type => !type.IsAbstract && type.BaseType?.Name == baseTypeName)
            .Select(type => type.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        [Fact]
        public void TypeInfoCasesAreTheOnesTheResolverHandles()
        {
            Assert.Equal(
                new[]
                {
                    "JSArraySegmentTypeInfo",
                    "JSArrayTypeInfo",
                    "JSFunctionTypeInfo",
                    "JSInvalidTypeInfo",
                    "JSNullableTypeInfo",
                    "JSSimpleTypeInfo",
                    "JSSpanTypeInfo",
                    "JSTaskTypeInfo",
                },
                CasesOf("JSTypeInfo"));
        }

        [Fact]
        public void AnnotationCasesAreTheOnesTheResolverHandles()
        {
            Assert.Equal(
                new[]
                {
                    "JSArrayAnnotation",
                    "JSFunctionAnnotation",
                    "JSInvalidAnnotation",
                    "JSMissingAnnotation",
                    "JSPromiseAnnotation",
                    "JSSimpleAnnotation",
                },
                CasesOf("JSTypeAnnotation"));
        }

        [Fact]
        public void MarshalerNodeCasesAreTheOnesTheGeneratorHandles()
        {
            Assert.Equal(
                new[]
                {
                    "JSArrayNode",
                    "JSDelegateNode",
                    "JSNullableNode",
                    "JSSimpleNode",
                    "JSTaskNode",
                    "JSViewNode",
                },
                CasesOf("JSMarshalerTypeNode"));
        }
    }
}
