// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;

public sealed class InlineCatchLibrary
{
    private sealed class PrivateException : Exception;
    private sealed class GenericException<T> : Exception;

    private static bool s_catchInFilter = true;

    private readonly int _value;

    public InlineCatchLibrary(int value) => _value = value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int CatchFromOtherModule(int input)
    {
        try
        {
            ThrowForInput(input);
            return 10;
        }
        catch (PrivateException)
        {
            return 20;
        }
        catch (ArgumentException)
        {
            return 30;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowForInput(int input)
    {
        switch (input)
        {
            case 1:
                throw new PrivateException();
            case 2:
                throw new ArgumentException();
            case 3:
                throw new InvalidOperationException();
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int CatchNullReference()
    {
        try
        {
            return _value;
        }
        catch (NullReferenceException)
        {
            return 50;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int FilterNullReference()
    {
        try
        {
            return _value;
        }
        catch (NullReferenceException) when (s_catchInFilter)
        {
            return 60;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SharedGenericCatch<T, U>()
    {
        try
        {
            throw new GenericException<U>();
        }
        catch (GenericException<T>)
        {
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
