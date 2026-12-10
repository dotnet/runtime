// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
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
        return DisablePrivateReflectionTests.RunTypeMap();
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
