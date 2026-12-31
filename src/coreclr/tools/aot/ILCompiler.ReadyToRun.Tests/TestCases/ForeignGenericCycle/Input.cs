// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

// The override passes its own type parameter, wrapped, to the method it overrides, which is declared
// in another assembly. This forms a generic cycle through IRegistry.Register's TState.
public sealed class Decorator : IRegistry
{
    private readonly IRegistry _inner;

    public Decorator(IRegistry inner) => _inner = inner;

    public void Register<TState>(TState state) => _inner.Register((state, 0));
}

public sealed class Inner : IRegistry
{
    public void Register<TState>(TState state) => Console.WriteLine(state);
}

public static class EntryPoints
{
    public static void Run()
    {
        IRegistry registry = new Decorator(new Inner());
        registry.Register(42);
    }
}
