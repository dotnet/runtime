// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using TestLibrary;
using Xunit;

namespace InterpreterTransitions;

public struct Struct2i
{
    public int A, B;
}

public struct Struct6i
{
    public int A, B, C, D, E, F;
}

public struct Struct4ii
{
    public int A, B, C, D;
}

public struct Struct4if
{
    public int A, B;
    public float C, D;
}

public struct Struct4fi
{
    public float A, B;
    public int C, D;
}

public struct Struct4ff
{
    public float A, B, C, D;
}

public struct Struct3d
{
    public double A, B, C;
}

// Over-aligned, with a size that is not a multiple of its alignment.
[StructLayout(LayoutKind.Explicit, Size = 33, Pack = 16)]
public struct StructOddSizedAligned
{
    [FieldOffset(0)] public Vector128<byte> V;
    [FieldOffset(0)] public long A;
    [FieldOffset(16)] public long B;
    [FieldOffset(32)] public byte C;
}

// Excluded from interpretation by DOTNET_InterpreterExclude in the project. NoInlining keeps every call between
// this class and the interpreted test class a real transition.
public static unsafe class JitCode
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static double PrimitiveArgs(int a, float b, int c, double d, int e, double f) =>
        a + 10.0 * b + 100 * c + 1000 * d + 10000 * e + 100000 * f;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static double CallPrimitiveArgs(delegate*<int, float, int, double, int, double, double> fn) =>
        fn(1, 2, 3, 4, 5, 6);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Struct6iArg(Struct6i s) =>
        s.A + 10 * s.B + 100 * s.C + 1000 * s.D + 10000 * s.E + 100000 * s.F;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int CallStruct6iArg(delegate*<Struct6i, int> fn) =>
        fn(new Struct6i { A = 1, B = 2, C = 3, D = 4, E = 5, F = 6 });

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static double Struct4fiArg(Struct4fi s) =>
        s.A + 10.0 * s.B + 100 * s.C + 1000 * s.D;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static double CallStruct4fiArg(delegate*<Struct4fi, double> fn) =>
        fn(new Struct4fi { A = 1, B = 2, C = 3, D = 4 });

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static double Struct3dArg(Struct3d s) =>
        s.A + 10 * s.B + 100 * s.C;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static double CallStruct3dArg(delegate*<Struct3d, double> fn) =>
        fn(new Struct3d { A = 1, B = 2, C = 3 });

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long SmallArgs(byte a, byte b, byte c, byte d, byte e, byte f, byte g, byte h, byte i, char j, int k, int l, long m) =>
        Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(a, b), c), d), e), f), g), h), i), j), k), l), m);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long CallSmallArgs(delegate*<byte, byte, byte, byte, byte, byte, byte, byte, byte, char, int, int, long, long> fn) =>
        fn(1, 2, 3, 4, 5, 6, 7, 8, 9, 'a', 10, 11, 12);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long StackStructArg(int a, int b, int c, int d, int e, int f, int g, int h, Struct4ii s) =>
        Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(a, b), c), d), e), f), g), h), s.A), s.B), s.C), s.D);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long CallStackStructArg(delegate*<int, int, int, int, int, int, int, int, Struct4ii, long> fn) =>
        fn(1, 2, 3, 4, 5, 6, 7, 8, new Struct4ii { A = 9, B = 10, C = 11, D = 12 });

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long OddSizedAlignedArgs(StructOddSizedAligned s, long m, StructOddSizedAligned t) =>
        s.A + 10 * s.B + 100 * s.C + 1000 * m + 10000 * t.A + 100000 * t.B + 1000000 * t.C;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long CallOddSizedAlignedArgs(delegate*<StructOddSizedAligned, long, StructOddSizedAligned, long> fn) =>
        fn(new StructOddSizedAligned { A = 1, B = 2, C = 3 }, 4, new StructOddSizedAligned { A = 5, B = 6, C = 7 });

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct2i ReturnStruct2i() => new Struct2i { A = 1, B = 2 };

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct2i CallReturnStruct2i(delegate*<Struct2i> fn) => fn();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Vector2 CallReturnVector2(delegate*<Vector2> fn) => fn();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct6i ReturnStruct6i() => new Struct6i { A = 1, B = 2, C = 3, D = 4, E = 5, F = 6 };

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct6i CallReturnStruct6i(delegate*<Struct6i> fn) => fn();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct4ii ReturnStruct4ii() => new Struct4ii { A = 1, B = 2, C = 3, D = 4 };

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct4ii CallReturnStruct4ii(delegate*<Struct4ii> fn) => fn();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct4if ReturnStruct4if() => new Struct4if { A = 1, B = 2, C = 3, D = 4 };

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct4if CallReturnStruct4if(delegate*<Struct4if> fn) => fn();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct4fi ReturnStruct4fi() => new Struct4fi { A = 1, B = 2, C = 3, D = 4 };

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct4fi CallReturnStruct4fi(delegate*<Struct4fi> fn) => fn();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct4ff ReturnStruct4ff() => new Struct4ff { A = 1, B = 2, C = 3, D = 4 };

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct4ff CallReturnStruct4ff(delegate*<Struct4ff> fn) => fn();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct3d ReturnStruct3d() => new Struct3d { A = 1, B = 2, C = 3 };

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Struct3d CallReturnStruct3d(delegate*<Struct3d> fn) => fn();

    private static long Mix(long hash, long value) => hash * 31 + value;
}

// When a test run enables the interpreter, everything in this assembly is interpreted except JitCode.
// Each case calls JIT compiled code directly from the interpreter, then has JIT compiled code call an
// interpreted method with the same signature through a function pointer.
public unsafe class InterpreterTransitionsTests
{
    private const long SmallArgsHash = 841048816914586735;
    private const long StackStructArgHash = 27130606997161158;

    // Without the interpreter, or without a JIT, the calls below never cross between the two. Release runtimes
    // ignore DOTNET_InterpreterExclude, so JitCode would be interpreted as well.
    public static bool IsMixedModeInterpreter =>
        Utilities.IsInterpreter && RuntimeFeature.IsDynamicCodeCompiled && !TestLibrary.CoreClrConfigurationDetection.IsReleaseRuntime;

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void PrimitiveArgs()
    {
        Assert.Equal(654321.0, JitCode.PrimitiveArgs(1, 2, 3, 4, 5, 6));
        Assert.Equal(654321.0, JitCode.CallPrimitiveArgs(&PrimitiveArgsCallee));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void Struct6iArg()
    {
        Assert.Equal(654321, JitCode.Struct6iArg(new Struct6i { A = 1, B = 2, C = 3, D = 4, E = 5, F = 6 }));
        Assert.Equal(654321, JitCode.CallStruct6iArg(&Struct6iArgCallee));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void Struct4fiArg()
    {
        Assert.Equal(4321.0, JitCode.Struct4fiArg(new Struct4fi { A = 1, B = 2, C = 3, D = 4 }));
        Assert.Equal(4321.0, JitCode.CallStruct4fiArg(&Struct4fiArgCallee));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void Struct3dArg()
    {
        Assert.Equal(321.0, JitCode.Struct3dArg(new Struct3d { A = 1, B = 2, C = 3 }));
        Assert.Equal(321.0, JitCode.CallStruct3dArg(&Struct3dArgCallee));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void SmallArgs()
    {
        Assert.Equal(SmallArgsHash, JitCode.SmallArgs(1, 2, 3, 4, 5, 6, 7, 8, 9, 'a', 10, 11, 12));
        Assert.Equal(SmallArgsHash, JitCode.CallSmallArgs(&SmallArgsCallee));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void StackStructArg()
    {
        Assert.Equal(StackStructArgHash, JitCode.StackStructArg(1, 2, 3, 4, 5, 6, 7, 8, new Struct4ii { A = 9, B = 10, C = 11, D = 12 }));
        Assert.Equal(StackStructArgHash, JitCode.CallStackStructArg(&StackStructArgCallee));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void OddSizedAlignedArgs()
    {
        Assert.Equal(7654321, JitCode.OddSizedAlignedArgs(new StructOddSizedAligned { A = 1, B = 2, C = 3 }, 4, new StructOddSizedAligned { A = 5, B = 6, C = 7 }));
        Assert.Equal(7654321, JitCode.CallOddSizedAlignedArgs(&OddSizedAlignedArgsCallee));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void ReturnStruct2i()
    {
        Assert.Equal((1, 2), ToTuple(JitCode.ReturnStruct2i()));
        Assert.Equal((1, 2), ToTuple(JitCode.CallReturnStruct2i(&ReturnStruct2iCallee)));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void ReturnVector2()
    {
        Assert.Equal(new Vector2(1, 2), JitCode.CallReturnVector2(&ReturnVector2Callee));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void ReturnStruct6i()
    {
        Assert.Equal((1, 2, 3, 4, 5, 6), ToTuple(JitCode.ReturnStruct6i()));
        Assert.Equal((1, 2, 3, 4, 5, 6), ToTuple(JitCode.CallReturnStruct6i(&ReturnStruct6iCallee)));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void ReturnStruct4ii()
    {
        Assert.Equal((1, 2, 3, 4), ToTuple(JitCode.ReturnStruct4ii()));
        Assert.Equal((1, 2, 3, 4), ToTuple(JitCode.CallReturnStruct4ii(&ReturnStruct4iiCallee)));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void ReturnStruct4if()
    {
        Assert.Equal((1, 2, 3f, 4f), ToTuple(JitCode.ReturnStruct4if()));
        Assert.Equal((1, 2, 3f, 4f), ToTuple(JitCode.CallReturnStruct4if(&ReturnStruct4ifCallee)));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void ReturnStruct4fi()
    {
        Assert.Equal((1f, 2f, 3, 4), ToTuple(JitCode.ReturnStruct4fi()));
        Assert.Equal((1f, 2f, 3, 4), ToTuple(JitCode.CallReturnStruct4fi(&ReturnStruct4fiCallee)));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void ReturnStruct4ff()
    {
        Assert.Equal((1f, 2f, 3f, 4f), ToTuple(JitCode.ReturnStruct4ff()));
        Assert.Equal((1f, 2f, 3f, 4f), ToTuple(JitCode.CallReturnStruct4ff(&ReturnStruct4ffCallee)));
    }

    [ConditionalFact(nameof(IsMixedModeInterpreter))]
    public static void ReturnStruct3d()
    {
        Assert.Equal((1.0, 2.0, 3.0), ToTuple(JitCode.ReturnStruct3d()));
        Assert.Equal((1.0, 2.0, 3.0), ToTuple(JitCode.CallReturnStruct3d(&ReturnStruct3dCallee)));
    }

    private static double PrimitiveArgsCallee(int a, float b, int c, double d, int e, double f) =>
        a + 10.0 * b + 100 * c + 1000 * d + 10000 * e + 100000 * f;

    private static int Struct6iArgCallee(Struct6i s) =>
        s.A + 10 * s.B + 100 * s.C + 1000 * s.D + 10000 * s.E + 100000 * s.F;

    private static double Struct4fiArgCallee(Struct4fi s) =>
        s.A + 10.0 * s.B + 100 * s.C + 1000 * s.D;

    private static double Struct3dArgCallee(Struct3d s) =>
        s.A + 10 * s.B + 100 * s.C;

    private static long SmallArgsCallee(byte a, byte b, byte c, byte d, byte e, byte f, byte g, byte h, byte i, char j, int k, int l, long m) =>
        Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(a, b), c), d), e), f), g), h), i), j), k), l), m);

    private static long StackStructArgCallee(int a, int b, int c, int d, int e, int f, int g, int h, Struct4ii s) =>
        Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(Mix(a, b), c), d), e), f), g), h), s.A), s.B), s.C), s.D);

    private static long OddSizedAlignedArgsCallee(StructOddSizedAligned s, long m, StructOddSizedAligned t) =>
        s.A + 10 * s.B + 100 * s.C + 1000 * m + 10000 * t.A + 100000 * t.B + 1000000 * t.C;

    private static Struct2i ReturnStruct2iCallee() => new Struct2i { A = 1, B = 2 };

    private static Vector2 ReturnVector2Callee() => new Vector2(1, 2);

    private static Struct6i ReturnStruct6iCallee() => new Struct6i { A = 1, B = 2, C = 3, D = 4, E = 5, F = 6 };

    private static Struct4ii ReturnStruct4iiCallee() => new Struct4ii { A = 1, B = 2, C = 3, D = 4 };

    private static Struct4if ReturnStruct4ifCallee() => new Struct4if { A = 1, B = 2, C = 3, D = 4 };

    private static Struct4fi ReturnStruct4fiCallee() => new Struct4fi { A = 1, B = 2, C = 3, D = 4 };

    private static Struct4ff ReturnStruct4ffCallee() => new Struct4ff { A = 1, B = 2, C = 3, D = 4 };

    private static Struct3d ReturnStruct3dCallee() => new Struct3d { A = 1, B = 2, C = 3 };

    private static long Mix(long hash, long value) => hash * 31 + value;

    private static (int, int) ToTuple(Struct2i s) => (s.A, s.B);

    private static (int, int, int, int, int, int) ToTuple(Struct6i s) => (s.A, s.B, s.C, s.D, s.E, s.F);

    private static (int, int, int, int) ToTuple(Struct4ii s) => (s.A, s.B, s.C, s.D);

    private static (int, int, float, float) ToTuple(Struct4if s) => (s.A, s.B, s.C, s.D);

    private static (float, float, int, int) ToTuple(Struct4fi s) => (s.A, s.B, s.C, s.D);

    private static (float, float, float, float) ToTuple(Struct4ff s) => (s.A, s.B, s.C, s.D);

    private static (double, double, double) ToTuple(Struct3d s) => (s.A, s.B, s.C);
}
