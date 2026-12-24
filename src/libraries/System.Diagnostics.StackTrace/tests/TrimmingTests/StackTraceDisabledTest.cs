// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

class Program
{
    static async Task<int> Main()
    {
        try
        {
            await ThrowAsync();
        }
        catch (InvalidOperationException ex)
        {
            if (!ex.ToString().Contains(nameof(ThrowAsync)))
            {
                Console.Error.WriteLine($"Unexpected stack trace: {ex}");
                return -1;
            }
        }

        if (HasStackTraceMethod("TryResolveStateMachineMethod"))
        {
            Console.Error.WriteLine("StackTrace.TryResolveStateMachineMethod was not trimmed.");
            return -2;
        }

        return 100;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task ThrowAsync()
    {
        await Task.Yield();
        throw new InvalidOperationException();
    }

    // Look the type up by a non-constant name so the trimmer doesn't preserve its members.
    private static bool HasStackTraceMethod(string name) =>
        FindCoreLibType("System.Diagnostics.StackTrace")
            ?.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static) is not null;

    private static Type FindCoreLibType(string name) =>
        typeof(object).Assembly.GetType(name, throwOnError: false);
}
