// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections;
using System.Runtime.CompilerServices;
using System.Threading;

static class First
{
    internal static object Value;
    [ThreadStatic] internal static int Number;
}

static class Second
{
    internal static object Value;
    [ThreadStatic] internal static object Current;
}

static class Lazy
{
    internal static int Value;

    static Lazy() => Value = Environment.CurrentManagedThreadId;
}

interface IBox
{
    T Get<T>();
}

sealed class Box : IBox
{
    internal object Value;
    public T Get<T>() => (T)Value;
}

class Program
{
    // The order file moves the method. Both funclets must keep their offsets from it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CheckHandler(int divisor)
    {
        try
        {
            First.Number = 7 / divisor;
        }
        catch (DivideByZeroException)
        {
            // Unwinding through the funclet also needs the link to its parent's exception data.
            throw new InvalidOperationException("FrozenMarker");
        }
        finally
        {
            First.Number++;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool CheckDispatch(IBox box, ICollection args)
    {
        // Exercise two generic virtual dispatch cells and an ordinary interface dispatch.
        return ReferenceEquals(box.Get<object>(), args) && box.Get<string[]>().Length == args.Count;
    }

    static int Main(string[] args)
    {
        // Each GC static base starts with a relative pointer to its MethodTable.
        Volatile.Write(ref First.Value, args);
        Volatile.Write(ref Second.Value, args);
        if (!ReferenceEquals(Volatile.Read(ref First.Value), Volatile.Read(ref Second.Value)))
            return 1;

        // The class constructor context precedes the non-GC static base.
        if (Lazy.Value != Environment.CurrentManagedThreadId)
            return 2;

        // First's descriptor aliases the start of the thread-static table. Order Second
        // before First and check that both descriptors retain their original indices.
        First.Number = 42;
        Second.Current = new Box { Value = args };
        GC.Collect();
        if (First.Number != 42 || !CheckDispatch((IBox)Second.Current, args))
            return 3;

        try
        {
            CheckHandler(0);
            return 4;
        }
        catch (InvalidOperationException e)
        {
            if (First.Number != 43)
                return 5;

            // Read the frozen string through the exception.
            return e.Message.Length == 12 && e.Message[0] == 'F' ? 100 : 6;
        }
    }
}
