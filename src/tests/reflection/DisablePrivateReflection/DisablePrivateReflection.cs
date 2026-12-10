// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

[assembly: TypeMapAssemblyTarget<PrivateReflectionUniverse>("DisablePrivateReflectionLibrary")]

public class Program
{
    [Fact]
    public static int TestEntryPoint()
    {
        DisablePrivateReflectionTests.Run();
        DisablePrivateReflectionConsumer.Run();
        DisablePrivateReflectionTests.RunCustomMarshaler();
        CheckDynamicMethod();
        CheckCastMessages();
        CheckResolveType();
        CheckAttributesSettingHiddenMembers();
        return DisablePrivateReflectionTests.RunTypeMap();
    }

    public sealed class DerivedSettableAttribute : SettableAttribute;

    private static byte[] EncodeAttribute(byte namedArgumentKind, string memberName)
    {
        // The prolog and the number of named arguments, then the kind, the type (int) and the name of the named argument, and its value
        byte[] name = System.Text.Encoding.UTF8.GetBytes(memberName);
        return [1, 0, 1, 0, namedArgumentKind, 0x08, (byte)name.Length, .. name, 1, 0, 0, 0];
    }

    // A C# attribute can't set a member whose setter is not public, but an attribute written in IL can, so the methods get an attribute with an encoded blob.
    // Whether an attribute that sets a hidden member is available does not depend on how it is asked for, or on the assembly of the attribute class that derives from it.
    private static void CheckAttributesSettingHiddenMembers()
    {
        TypeBuilder type = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Decorated"), AssemblyBuilderAccess.Run).DefineDynamicModule("Decorated").DefineType("Decorated", TypeAttributes.Public);
        (string Name, byte[] Blob)[] attributeBlobs = [("Plain", [1, 0, 0, 0]), ("Property", EncodeAttribute(0x54, nameof(SettableAttribute.Value))), ("Field", EncodeAttribute(0x53, "InternalField"))];

        foreach (Type attribute in new[] { typeof(SettableAttribute), typeof(DerivedSettableAttribute) })
        {
            foreach ((string name, byte[] blob) in attributeBlobs)
            {
                MethodBuilder method = type.DefineMethod(attribute.Name + name, MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
                method.GetILGenerator().Emit(OpCodes.Ret);
                method.SetCustomAttribute(attribute.GetConstructor(Type.EmptyTypes), blob);
            }
        }

        Type decorated = type.CreateType();
        foreach (Type attribute in new[] { typeof(SettableAttribute), typeof(DerivedSettableAttribute) })
        {
            foreach ((string name, _) in attributeBlobs)
            {
                MethodInfo method = decorated.GetMethod(attribute.Name + name);
                bool isAvailable = name == "Plain";
                DisablePrivateReflectionTests.Check(
                    (method.GetCustomAttributes(typeof(SettableAttribute), inherit: false).Length == 1) == isAvailable && (method.CustomAttributes.Count() == 1) == isAvailable &&
                    method.IsDefined(typeof(SettableAttribute), inherit: false) == isAvailable, "attribute " + attribute.Name + " that sets " + name);
            }
        }
    }

    private static Type ArrayType() => typeof(PrivateClass[]);
    private static Type ListType() => typeof(List<PrivateClass>);

    // Module.ResolveType does not return a hidden type, also not through a type spec that mentions it. Native AOT has no metadata tokens.
    private static void CheckResolveType()
    {
        foreach (Func<Type> getType in new Func<Type>[] { ArrayType, ListType })
        {
            // The IL is ldtoken, the token of the type spec, call, ret
            byte[] il = getType.Method.GetMethodBody().GetILAsByteArray();
            int token = BitConverter.ToInt32(il, 1);

            DisablePrivateReflectionTests.Expect<NotSupportedException>(() => typeof(Program).Module.ResolveType(token), "ResolveType of a type spec over a hidden type");
        }
    }

    // The message of a failed cast has the names of the types, which the placeholders replace when they are not available to reflection
    private static void CheckCastMessages()
    {
        string name = typeof(PrivateClass).Name;
        string structName = typeof(PrivateStruct).Name;
        string message = GetMessage(() => _ = (PublicClass)Make(new PrivateClass()));
        DisablePrivateReflectionTests.Check(message.Contains($"'{name}'") && !message.Contains(nameof(PrivateClass)), "message of a failed cast from a private type: " + message);
        message = GetMessage(() => _ = (PrivateStruct)Make(new PublicClass()));
        DisablePrivateReflectionTests.Check(message.Contains($"'{structName}'") && !message.Contains(nameof(PrivateStruct)), "message of a failed cast to a private type: " + message);
        message = GetMessage(() => _ = (PrivateClass[])Make(new PublicClass[0]));
        DisablePrivateReflectionTests.Check(message.Contains($"'{name}[]'") && !message.Contains(nameof(PrivateClass)), "message of a failed cast to an array of a private type: " + message);
        message = GetMessage(() => _ = (List<PrivateClass>)Make(new List<PrivateStruct>()));
        DisablePrivateReflectionTests.Check(message.Contains($"[{name}]") && message.Contains($"[{structName}]") && !message.Contains(nameof(PrivateClass)), "message of a failed cast to a generic type over a private type: " + message);
        message = GetMessage(() => _ = (List<int>)Make(new List<string>()));
        DisablePrivateReflectionTests.Check(message.Contains("'System.Collections.Generic.List`1[System.String]'") && message.Contains("'System.Collections.Generic.List`1[System.Int32]'"), "message of a failed cast between types that are not hidden: " + message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object Make(object o) => o;

    private static string GetMessage(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidCastException e)
        {
            return e.Message;
        }

        return "";
    }

    // A dynamic method owned by a type of the assembly is not a method of its metadata, but it is in the stack trace
    private static void CheckDynamicMethod()
    {
        DynamicMethod dynamicMethod = new("DynamicThrower", typeof(void), Type.EmptyTypes, typeof(PublicThrower), skipVisibility: true);
        ILGenerator il = dynamicMethod.GetILGenerator();
        il.Emit(OpCodes.Ldstr, "dynamic");
        il.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor([typeof(string)]));
        il.Emit(OpCodes.Throw);

        string trace = null;
        try
        {
            ((Action)dynamicMethod.CreateDelegate(typeof(Action)))();
        }
        catch (InvalidOperationException e)
        {
            trace = e.ToString();
        }

        DisablePrivateReflectionTests.Check(trace is not null && trace.Contains("DynamicThrower"), "stack trace of a dynamic method owned by a type of the assembly: " + trace);
    }
}
