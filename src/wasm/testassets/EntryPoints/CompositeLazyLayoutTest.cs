// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using Library;

// Composite ReadyToRun code that directly references types from the lazy-loaded Json assembly.
// Layout-dependent composite types must be laid out by the runtime, and GC references inside them
// must be reported, even though the composite is compiled without the lazy assembly.
public partial class LazyLoadingTest
{
    // The exported type is loaded at startup to register exports, before Json is loaded. Keep it free of
    // constructs that load Json with the type, such as generic constraints over lazy types.
    [JSExport]
    public static void Run() => LazyLayoutChecks.Run();
}

internal static class LazyLayoutChecks
{
    private static int s_passed;
    private static int s_failed;
    private static int s_missing;

    public static void Run()
    {
        Check("StructField", StructField);
        Check("NestedStruct", NestedStruct);
        Check("ClassField", ClassField);
        Check("Inheritance", Inheritance);
        Check("Interface", Interface);
        Check("Generics", Generics);
        Check("Statics", Statics);
        Check("Arrays", Arrays);
        TestOutput.WriteLine($"LazyLayoutTest passed={s_passed} failed={s_failed} missing={s_missing}");
    }

    // When Json has not been lazy-loaded, every check must fail cleanly with a load error for Json
    // when it first needs a Json type, rather than crashing or reading a wrong layout.
    private static void Check(string name, Func<string> check)
    {
        string result;
        try
        {
            result = check();
        }
        catch (Exception ex)
        {
            if (ex.ToString().Contains("Could not load file or assembly 'Json"))
            {
                s_missing++;
                TestOutput.WriteLine($"LayoutCheck:{name}=missing {ex.GetType().Name}");
            }
            else
            {
                s_failed++;
                TestOutput.WriteLine($"LayoutCheck:{name}=FAIL {ex}");
            }
            return;
        }

        if (result == "ok")
        {
            s_passed++;
            TestOutput.WriteLine($"LayoutCheck:{name}=ok");
        }
        else
        {
            s_failed++;
            TestOutput.WriteLine($"LayoutCheck:{name}=FAIL {result}");
        }
    }

    private static string Expect<T>(string what, T expected, T actual)
        => EqualityComparer<T>.Default.Equals(expected, actual) ? "ok" : $"{what}: expected '{expected}' got '{actual}'";

    private static string All(params string[] results)
    {
        foreach (string result in results)
        {
            if (result != "ok")
                return result;
        }
        return "ok";
    }

    // Heap-allocated so a missing GC report could free or move it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string HeapString(string value) => new string(value.AsSpan());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Churn()
    {
        for (int i = 0; i < 4; i++)
        {
            object[] garbage = new object[2000];
            for (int j = 0; j < garbage.Length; j++)
                garbage[j] = new byte[64 + j % 32];
            GC.KeepAlive(garbage);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
    }

    private struct Holder
    {
        public byte Before;
        public LazyStruct Inner;
        public int After;
    }

    private struct Outer
    {
        public short Lead;
        public Holder Holder;
        public long Tail;
    }

    private sealed class Container
    {
        public byte A;
        public Outer Outer;
        public int Z;
    }

    private sealed class HolderClass
    {
        public byte Before;
        public LazyStruct Inner;
        public LazyBase Base;
        public int After;
    }

    private class Derived : LazyBase
    {
        public byte DerivedSmall;
        public object DerivedRef;
        public override string Describe() => "Derived:" + DerivedRef;
    }

    private sealed class Derived2 : Derived
    {
        public long More;
        public override string Describe() => "Derived2:" + base.Describe();
    }

    private struct Square : ILazyShape
    {
        public object Tag;
        public int Side;
        public int Area => Side * Side;
    }

    private sealed class Box<T>
    {
        public byte Tag;
        public T Value;
    }

    private static class StaticHolder
    {
        public static LazyStruct S;
        public static int Counter;
    }

    // Signature mentions only composite types; the field offset depends on the lazy layout.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadZ(Container c) => c.Z;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadCounter() => StaticHolder.Counter;

    private static string StructField()
    {
        Holder h = new() { Before = 0x11, Inner = new LazyStruct(0x22, HeapString("struct-ref"), 0x3333_4444_5555_6666), After = 0x7777_8888 };
        Churn();
        return All(
            Expect("Before", (byte)0x11, h.Before),
            Expect("Inner.Small", (byte)0x22, h.Inner.Small),
            Expect("Inner.Ref", "struct-ref", (string)h.Inner.Ref),
            Expect("Inner.Large", 0x3333_4444_5555_6666L, h.Inner.Large),
            Expect("After", 0x7777_8888, h.After));
    }

    private static string NestedStruct()
    {
        Container c = new()
        {
            A = 1,
            Outer = new Outer
            {
                Lead = 2,
                Holder = new Holder { Before = 3, Inner = new LazyStruct(4, HeapString("nested-ref"), 5), After = 6 },
                Tail = 7,
            },
            Z = 8,
        };
        Churn();
        return All(
            Expect("A", (byte)1, c.A),
            Expect("Lead", (short)2, c.Outer.Lead),
            Expect("Before", (byte)3, c.Outer.Holder.Before),
            Expect("Inner.Small", (byte)4, c.Outer.Holder.Inner.Small),
            Expect("Inner.Ref", "nested-ref", (string)c.Outer.Holder.Inner.Ref),
            Expect("Inner.Large", 5L, c.Outer.Holder.Inner.Large),
            Expect("After", 6, c.Outer.Holder.After),
            Expect("Tail", 7L, c.Outer.Tail),
            Expect("Z", 8, c.Z),
            Expect("ReadZ", 8, ReadZ(c)));
    }

    private static string ClassField()
    {
        HolderClass h = new()
        {
            Before = 9,
            Inner = new LazyStruct(10, HeapString("class-ref"), 11),
            Base = new LazyBase { BaseSmall = 12, BaseRef = HeapString("base-ref"), BaseLarge = 13 },
            After = 14,
        };
        Churn();
        return All(
            Expect("Before", (byte)9, h.Before),
            Expect("Inner", "10/class-ref/11", h.Inner.ToString()),
            Expect("Base.BaseSmall", (byte)12, h.Base.BaseSmall),
            Expect("Base.BaseRef", "base-ref", (string)h.Base.BaseRef),
            Expect("Base.BaseLarge", 13L, h.Base.BaseLarge),
            Expect("After", 14, h.After));
    }

    private static string Inheritance()
    {
        Derived2 d = new()
        {
            BaseSmall = 15,
            BaseRef = HeapString("inherited-ref"),
            BaseLarge = 16,
            DerivedSmall = 17,
            DerivedRef = HeapString("derived-ref"),
            More = 18,
        };
        Churn();
        LazyBase asBase = d;
        return All(
            Expect("BaseSmall", (byte)15, d.BaseSmall),
            Expect("BaseRef", "inherited-ref", (string)d.BaseRef),
            Expect("BaseLarge", 16L, d.BaseLarge),
            Expect("DerivedSmall", (byte)17, d.DerivedSmall),
            Expect("DerivedRef", "derived-ref", (string)d.DerivedRef),
            Expect("More", 18L, d.More),
            Expect("Describe", "Derived2:Derived:derived-ref", asBase.Describe()),
            Expect("DescribeFromLazy", "Derived2:Derived:derived-ref", d.DescribeFromLazy()),
            Expect("IsDerived", true, asBase is Derived));
    }

    // A generic constraint over a lazy type makes the declaring class load Json, so keep it off LazyLayoutChecks.
    private static class Constrained
    {
        public static int AreaOf<T>(T shape) where T : ILazyShape => shape.Area;
    }

    private static string Interface()
    {
        ILazyShape[] shapes = [new Square { Tag = HeapString("a"), Side = 2 }, new Square { Tag = HeapString("b"), Side = 3 }];
        Churn();
        return All(
            Expect("SumAreas", 13, LazyHelpers.SumAreas(shapes)),
            Expect("Constrained", 16, Constrained.AreaOf(new Square { Side = 4 })),
            Expect("BoxedTag", "b", (string)((Square)shapes[1]).Tag));
    }

    private static string Generics()
    {
        var list = new List<LazyStruct> { new(19, HeapString("list-ref"), 20) };
        var dictionary = new Dictionary<string, LazyStruct> { ["key"] = new(21, HeapString("dict-ref"), 22) };
        var lazyOverComposite = new LazyGenericStruct<Holder> { Tag = 23, Value = new Holder { Before = 24, Inner = new LazyStruct(25, HeapString("generic-ref"), 26), After = 27 } };
        var compositeOverLazyValue = new Box<LazyStruct> { Tag = 28, Value = new LazyStruct(29, HeapString("box-ref"), 30) };
        var compositeOverLazyRef = new Box<LazyBase> { Tag = 31, Value = new LazyBase { BaseRef = HeapString("box-base-ref") } };
        Churn();
        return All(
            Expect("List", "19/list-ref/20", list[0].ToString()),
            Expect("Dictionary", "21/dict-ref/22", dictionary["key"].ToString()),
            Expect("LazyGeneric.Tag", (byte)23, lazyOverComposite.Tag),
            Expect("LazyGeneric.Value", "24|25/generic-ref/26|27", $"{lazyOverComposite.Value.Before}|{lazyOverComposite.Value.Inner}|{lazyOverComposite.Value.After}"),
            Expect("BoxValue", "28|29/box-ref/30", $"{compositeOverLazyValue.Tag}|{compositeOverLazyValue.Value}"),
            Expect("BoxRef", "31|box-base-ref", $"{compositeOverLazyRef.Tag}|{compositeOverLazyRef.Value.BaseRef}"));
    }

    private static string Statics()
    {
        StaticHolder.S = new LazyStruct(32, HeapString("static-ref"), 33);
        StaticHolder.Counter = 34;
        Churn();
        return All(
            Expect("S", "32/static-ref/33", StaticHolder.S.ToString()),
            Expect("Counter", 34, ReadCounter()));
    }

    private static string Arrays()
    {
        Holder[] holders = new Holder[16];
        for (int i = 0; i < holders.Length; i++)
            holders[i] = new Holder { Before = (byte)i, Inner = new LazyStruct((byte)(i + 1), HeapString($"array-{i}"), i * 1000L), After = -i };
        Churn();
        for (int i = 0; i < holders.Length; i++)
        {
            string result = Expect($"[{i}]", $"{i}|{i + 1}/array-{i}/{i * 1000L}|{-i}", $"{holders[i].Before}|{holders[i].Inner}|{holders[i].After}");
            if (result != "ok")
                return result;
        }
        return "ok";
    }
}
