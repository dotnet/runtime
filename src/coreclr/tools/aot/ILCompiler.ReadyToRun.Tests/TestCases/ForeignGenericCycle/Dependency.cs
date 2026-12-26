// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Declared before IRegistry so that Register's TState has a GenericParam row number
// larger than the number of GenericParam rows in the referencing assembly.
public sealed class Padding<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>
{
}

public interface IRegistry
{
    void Register<TState>(TState state);
}
