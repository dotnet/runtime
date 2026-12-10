// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

// This assembly is not annotated with DisablePrivateReflectionAttribute, but it can see the private types of the library
// (InternalsVisibleTo). The attributes of its types that mention these types are available, and surface them as private types.
[GenericMarker<PrivateClass>]
[GenericMarker<PrivateStruct>]
[GenericMarker<List<PrivateClass>>]
[GenericMarker<PrivateClass[]>]
[TypeMarker(typeof(PrivateClass))]
[TypeMarker(typeof(PrivateStruct))]
[TypeMarker(typeof(List<PrivateClass>))]
[TypeMarker(typeof(PrivateClass[]))]
public class ConsumerWithPrivateArguments;

// The attribute class is a type that is not available to reflection (it is nested in an internal type), so the attribute is not available either
[PrivateContainer.NestedMarker]
public class ConsumerWithHiddenAttribute
{
    [PrivateContainer.NestedMarker]
    [Marker]
    public void Method() { }
}

public class ConsumerDerived : PublicMembers;

public static class DisablePrivateReflectionConsumer
{
    // UnsafeAccessor does not use reflection: it reaches the members that are not available to it, also the ones of types that are
    // not available, whose names can be given as strings.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Secret")]
    private static extern int Secret([UnsafeAccessorType("PrivateWithSecrets, DisablePrivateReflectionLibrary")] object instance);

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    [return: UnsafeAccessorType("PrivateWithSecrets, DisablePrivateReflectionLibrary")]
    private static extern object CreateSecret(int secret);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_secret")]
    private static extern ref int SecretField([UnsafeAccessorType("PrivateWithSecrets, DisablePrivateReflectionLibrary")] object instance);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "Secret")]
    private static extern int PublicSecret(PublicWithSecrets instance);

    public static int Run()
    {
        DisablePrivateReflectionTests.CheckAttributesWithPrivateArguments(typeof(ConsumerWithPrivateArguments), "type of another assembly");

        // The attribute of a hidden type is not available to the types and members of other assemblies either (and getting them does not fail)
        Type attributed = typeof(ConsumerWithHiddenAttribute);
        DisablePrivateReflectionTests.Check(attributed.GetCustomAttributes(inherit: false).Length == 0 && !attributed.CustomAttributes.Any() &&
            !attributed.IsDefined(typeof(PrivateContainer.NestedMarkerAttribute), inherit: false), "attribute of a hidden type on a type of another assembly");
        MethodInfo attributedMethod = attributed.GetMethod(nameof(ConsumerWithHiddenAttribute.Method));
        DisablePrivateReflectionTests.Check(attributedMethod.GetCustomAttributes(inherit: false).Length == 1 && attributedMethod.GetCustomAttributes(inherit: false)[0] is MarkerAttribute &&
            attributedMethod.CustomAttributes.Single().AttributeType == typeof(MarkerAttribute), "attributes of a hidden type and of a visible type on a member of another assembly");

        // A type of another assembly that derives from a public type sees the public members only
        DisablePrivateReflectionTests.CheckMembers(typeof(ConsumerDerived), "type derived from a public type of another assembly");

        object hidden = CreateSecret(31);
        SecretField(hidden) = 32;
        DisablePrivateReflectionTests.Check(Secret(hidden) == 32 && PublicSecret(new PublicWithSecrets()) == 21, "UnsafeAccessor of members that are not available, from another assembly");

        return 100;
    }
}
