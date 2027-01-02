// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;

public class TypeArgumentModuleInitializer
{
    private static class Owner<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int GetValue() => 1;
    }

    private interface ITarget
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        static virtual int GetValue<T>() => 2;
    }

    private sealed class Receiver : ITarget, IComparer<object>
    {
        public int Compare(object x, object y) => 4;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int GetValue<T>() => 3;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Constrained<T, U>() where T : class, ITarget => T.GetValue<U>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Dispatch<T>(IComparer<object> comparer) where T : class
    {
        IComparer<T> typed = comparer;
        return typed.Compare(null, null);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Verify<T>() where T : class
    {
        Assert.Equal(1, new Func<int>(Owner<T>.GetValue)());
        Assert.Equal(2, Constrained<Receiver, T>());
        Assert.Equal(3, new Func<int>(GetValue<T>)());

        // The interpreter uses ldvirtftn instead of a dictionary dispatch cell.
        if (!TestLibrary.Utilities.IsInterpreter)
        {
            Assert.Equal(4, Dispatch<T>(new Receiver()));
        }
    }

    [Fact]
    public static void LookupDoesNotActivateTypeArgument()
    {
        // Capture the closed method while its type argument's module is initializing,
        // but leave its dictionary entries empty until after initialization fails.
        Action verify = null;
        AppContext.SetData("TypeArgumentLibrary.Capture", (Action)(() => verify = Verify<TypeArgument>));
        try
        {
            TypeInitializationException ex = Assert.Throws<TypeInitializationException>(() => TypeArgument.Touch());
            Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Equal("TypeArgumentLibrary failed", ex.InnerException.Message);
            Assert.NotNull(verify);
            verify();
        }
        finally
        {
            AppContext.SetData("TypeArgumentLibrary.Capture", null);
        }
    }
}
