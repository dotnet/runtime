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

    private sealed class Holder<T>
    {
        public static int Field;
    }

    private static void Generic<T>() { }
    private static void CallListAdd() => new List<PrivateClass>().Add(null);
    private static void CallListAddOfInt() => new List<int>().Add(1);
    private static void CallGeneric() => Generic<PrivateClass>();
    private static void SetHolderField() => Holder<PrivateClass>.Field = 1;
    private static void SetHolderFieldOfInt() => Holder<int>.Field = 1;
    private static unsafe object NewFunctionPointerArray() => new delegate*<PrivateClass, void>[1];

    // The token of the first ldtoken
    private static int GetLdtokenToken(Delegate method)
    {
        byte[] il = method.Method.GetMethodBody().GetILAsByteArray();
        int index = Array.IndexOf(il, (byte)0xD0);
        DisablePrivateReflectionTests.Check(index >= 0, "the IL has an ldtoken");

        return BitConverter.ToInt32(il, index + 1);
    }

    // The token of the instruction before the final ret
    private static int GetLastToken(Delegate method, byte opcode)
    {
        byte[] il = method.Method.GetMethodBody().GetILAsByteArray();
        DisablePrivateReflectionTests.Check(il[^1] == 0x2A && il[^6] == opcode, "the IL ends with the instruction and a ret");

        return BitConverter.ToInt32(il, il.Length - 5);
    }

    // Module.ResolveType, ResolveMethod and ResolveField do not return a hidden type, also not through a type spec or a generic argument that mentions it.
    // Native AOT has no metadata tokens.
    private static void CheckResolveType()
    {
        Module module = typeof(Program).Module;

        foreach (Func<Type> getType in new Func<Type>[] { ArrayType, ListType })
        {
            int token = GetLdtokenToken(getType);

            DisablePrivateReflectionTests.Expect<NotSupportedException>(() => module.ResolveType(token), "ResolveType of a type spec over a hidden type");
            DisablePrivateReflectionTests.Expect<NotSupportedException>(() => module.ResolveMember(token), "ResolveMember of a type spec over a hidden type");
        }

        // The function pointer is the element type of the array
        int functionPointerToken = GetLastToken(NewFunctionPointerArray, 0x8D);
        DisablePrivateReflectionTests.Expect<NotSupportedException>(() => module.ResolveType(functionPointerToken), "ResolveType of a function pointer over a hidden type");

        // A member ref to a method of a generic type over a hidden type, and a method spec over a hidden type
        foreach (int token in new[] { GetLastToken(CallListAdd, 0x28), GetLastToken(CallGeneric, 0x28) })
        {
            DisablePrivateReflectionTests.Expect<NotSupportedException>(() => module.ResolveMethod(token), "ResolveMethod over a hidden type");
            DisablePrivateReflectionTests.Expect<NotSupportedException>(() => module.ResolveMember(token), "ResolveMember of a method over a hidden type");
        }

        int fieldToken = GetLastToken(SetHolderField, 0x80);
        DisablePrivateReflectionTests.Expect<NotSupportedException>(() => module.ResolveField(fieldToken), "ResolveField over a hidden type");
        DisablePrivateReflectionTests.Expect<NotSupportedException>(() => module.ResolveMember(fieldToken), "ResolveMember of a field over a hidden type");

        DisablePrivateReflectionTests.Check(module.ResolveMethod(GetLastToken(CallListAddOfInt, 0x28)).DeclaringType == typeof(List<int>), "ResolveMethod over a type that is not hidden");
        DisablePrivateReflectionTests.Check(module.ResolveField(GetLastToken(SetHolderFieldOfInt, 0x80)).DeclaringType == typeof(Holder<int>), "ResolveField over a type that is not hidden");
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
