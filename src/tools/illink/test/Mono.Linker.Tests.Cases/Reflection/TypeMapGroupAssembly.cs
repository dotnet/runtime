// Licensed to the .NET Foundation and contributors. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Runtime.InteropServices;
using Mono.Linker.Tests.Cases.Expectations.Assertions;
using Mono.Linker.Tests.Cases.Expectations.Metadata;
using Mono.Linker.Tests.Cases.Reflection.Dependencies;

namespace Mono.Linker.Tests.Cases.Reflection
{
	// The entry assembly has no TypeMapAssemblyTarget pointing to TypeMapGroupAssemblyLib.
	// Its entries are still found because the library defines the type map group.
	[IgnoreTestCase("NativeAOT doesn't scan the assembly that defines the type map group yet", IgnoredBy = Tool.NativeAot)]
	[KeptAttributeAttribute(typeof(IgnoreTestCaseAttribute), By = Tool.Trimmer)]
	[SetupLinkerAction("link", "System.Private.CoreLib")] // Needed to apply embedded XML (RemoveAttributeInstances)
	[SetupLinkerArgument("--ignore-link-attributes", "false")]
	[SetupCompileBefore("TypeMapGroupAssemblyLib.dll", new[] { "Dependencies/TypeMapGroupAssemblyLib.cs" })]

	[KeptTypeInAssembly("TypeMapGroupAssemblyLib.dll", typeof(TypeMapGroupAssemblyGroup))]
	[KeptTypeInAssembly("TypeMapGroupAssemblyLib.dll", typeof(GroupAssemblyUnconditionalTarget))]
	[KeptTypeInAssembly("TypeMapGroupAssemblyLib.dll", typeof(GroupAssemblyUsedTarget))]
	[KeptTypeInAssembly("TypeMapGroupAssemblyLib.dll", typeof(GroupAssemblyUsedTrimTarget))]
	[KeptTypeInAssembly("TypeMapGroupAssemblyLib.dll", typeof(GroupAssemblySource))]
	[KeptTypeInAssembly("TypeMapGroupAssemblyLib.dll", typeof(GroupAssemblyProxy))]
	[RemovedTypeInAssembly("TypeMapGroupAssemblyLib.dll", typeof(GroupAssemblyUnusedTarget))]
	[RemovedTypeInAssembly("TypeMapGroupAssemblyLib.dll", typeof(GroupAssemblyUnusedTrimTarget))]

	[KeptAttributeInAssembly("TypeMapGroupAssemblyLib.dll", typeof(TypeMapAttribute<TypeMapGroupAssemblyGroup>))]
	[KeptAttributeInAssembly("TypeMapGroupAssemblyLib.dll", typeof(TypeMapAssociationAttribute<TypeMapGroupAssemblyGroup>))]

	public class TypeMapGroupAssembly
	{
		public static void Main()
		{
			var externalMap = TypeMapping.GetOrCreateExternalTypeMapping<TypeMapGroupAssemblyGroup>();
			var proxyMap = TypeMapping.GetOrCreateProxyTypeMapping<TypeMapGroupAssemblyGroup>();

			Console.WriteLine(externalMap);
			Console.WriteLine(proxyMap);
			_ = new GroupAssemblyUsedTrimTarget();
			_ = new GroupAssemblySource();
		}
	}
}
