// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

[assembly: TypeMap<MultipleTypeMapAssemblies>("1", typeof(object))]
[assembly: TypeMap<MultipleTypeMapAssemblies>("2", typeof(string))]

[assembly: TypeMapAssociation<MultipleTypeMapAssemblies>(typeof(object), typeof(string))]
[assembly: TypeMapAssociation<MultipleTypeMapAssemblies>(typeof(string), typeof(object))]

[assembly: TypeMap<DuplicateTypeMapEntriesAcrossAssemblies>("1", typeof(string))]

[assembly: TypeMapAssemblyTarget<MultipleTypeMapAssemblies>("TypeMapLib3")] // Recursive check
[assembly: TypeMapAssemblyTarget<MultipleTypeMapAssemblies>("TypeMapLib4")]
[assembly: TypeMapAssemblyTarget<MultipleTypeMapAssemblies>("TypeMapApp")] // Circular check

[TypeMapTypeTarget("Lib4ValueHolder, TypeMapLib4")]
[TypeMapTypeTarget("Lib3ValueHolder")]
public class Lib3ValueHolder
{
    [TypeMap("lib3-ext")]
    [TypeMapAssociation(typeof(C1))]
    public static int GetFromLib3() => 300;

    [TypeMap("lib3-str")]
    [TypeMapAssociation(typeof(C1))]
    public static string GetStringFromLib3() => "from-lib3";
}