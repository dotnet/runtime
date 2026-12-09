// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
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
        CheckDebuggerDisplays();
        return DisablePrivateReflectionTests.RunTypeMap();
    }

    // The debugger displays of the tasks and timers have the names of the callbacks, which are known when they are not available to reflection
    private static void CheckDebuggerDisplays()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        PropertyInfo taskDisplay = typeof(Task).GetProperty("DebuggerDisplayMethodDescription", flags);
        PropertyInfo taskOfTDisplay = typeof(Task<int>).GetProperty("DebuggerDisplayMethodDescription", flags);
        PropertyInfo timerDisplay = typeof(Timer).GetProperty("DisplayString", flags);

        DisablePrivateReflectionTests.Check((string)taskDisplay.GetValue(new Task(PrivateDiagnostics.Nop)) == "PrivateDiagnostics.Nop", "debugger display of a task over a method of a private type");
        DisablePrivateReflectionTests.Check((string)taskOfTDisplay.GetValue(new Task<int>(PrivateDiagnostics.Value)) == "PrivateDiagnostics.Value", "debugger display of a task with a result over a method of a private type");
        string display = (string)taskDisplay.GetValue(new Task(PrivateDiagnostics.GetLambda()));
        DisablePrivateReflectionTests.Check(display.StartsWith("PrivateDiagnostics", StringComparison.Ordinal) && display.Contains("GetLambda"), "debugger display of a task over a lambda of a private type: " + display);

        using Timer timer = new Timer(PrivateDiagnostics.TimerTick, null, Timeout.Infinite, Timeout.Infinite);
        display = (string)timerDisplay.GetValue(timer);
        DisablePrivateReflectionTests.Check(display.Contains("PrivateDiagnostics.TimerTick(null)"), "debugger display of a timer over a method of a private type: " + display);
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
