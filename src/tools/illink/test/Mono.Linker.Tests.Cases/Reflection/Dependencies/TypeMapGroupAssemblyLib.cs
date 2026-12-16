// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using Mono.Linker.Tests.Cases.Reflection.Dependencies;

[assembly: TypeMap<TypeMapGroupAssemblyGroup>("unconditional", typeof(GroupAssemblyUnconditionalTarget))]
[assembly: TypeMap<TypeMapGroupAssemblyGroup>("used", typeof(GroupAssemblyUsedTarget), typeof(GroupAssemblyUsedTrimTarget))]
[assembly: TypeMap<TypeMapGroupAssemblyGroup>("unused", typeof(GroupAssemblyUnusedTarget), typeof(GroupAssemblyUnusedTrimTarget))]

[assembly: TypeMapAssociation<TypeMapGroupAssemblyGroup>(typeof(GroupAssemblySource), typeof(GroupAssemblyProxy))]

namespace Mono.Linker.Tests.Cases.Reflection.Dependencies
{
	public class TypeMapGroupAssemblyGroup { }

	public class GroupAssemblyUnconditionalTarget { }

	public class GroupAssemblyUsedTarget { }
	public class GroupAssemblyUsedTrimTarget { }

	public class GroupAssemblyUnusedTarget { }
	public class GroupAssemblyUnusedTrimTarget { }

	public class GroupAssemblySource { }
	public class GroupAssemblyProxy { }
}
