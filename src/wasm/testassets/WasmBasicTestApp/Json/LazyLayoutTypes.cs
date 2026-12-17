// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Library;

// Types with mixed primitive and GC fields so that their layout and GC descriptors matter to
// composite ReadyToRun code that cannot see this lazy-loaded assembly.
public struct LazyStruct
{
    public byte Small;
    public object Ref;
    public long Large;

    public LazyStruct(byte small, object reference, long large)
    {
        Small = small;
        Ref = reference;
        Large = large;
    }

    public override readonly string ToString() => $"{Small}/{Ref}/{Large}";
}

public struct LazyGenericStruct<T>
{
    public byte Tag;
    public T Value;
}

public interface ILazyShape
{
    int Area { get; }
}

public class LazyBase
{
    public byte BaseSmall;
    public object BaseRef;
    public long BaseLarge;

    public virtual string Describe() => "LazyBase";

    public string DescribeFromLazy() => Describe();
}

public static class LazyHelpers
{
    public static int SumAreas(ILazyShape[] shapes)
    {
        int total = 0;
        foreach (ILazyShape shape in shapes)
            total += shape.Area;
        return total;
    }
}
