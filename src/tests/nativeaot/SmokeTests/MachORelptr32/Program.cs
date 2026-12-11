// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading;

static class First
{
    internal static object Value;
}

static class Second
{
    internal static object Value;
}

class Program
{
    static int Main(string[] args)
    {
        // Each GC static base starts with a relative pointer to its MethodTable.
        Volatile.Write(ref First.Value, args);
        Volatile.Write(ref Second.Value, args);
        return ReferenceEquals(Volatile.Read(ref First.Value), Volatile.Read(ref Second.Value)) ? 100 : 1;
    }
}
