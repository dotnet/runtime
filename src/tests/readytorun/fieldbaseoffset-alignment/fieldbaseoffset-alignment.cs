// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

// Regression test for https://github.com/dotnet/runtime/issues/139032.
//
// BaseA, MiddleB and the Derived* types live in three assemblies that are compiled into separate
// ReadyToRun images. When the runtime loads MiddleB from a ReadyToRun image, it aligns MiddleB's
// fields after BaseA's fields, while Crossgen2 compiling FieldAlignmentDerivedC lays MiddleB out
// without that padding. On x86 the start of the derived type's fields is only 4-byte aligned while
// long and double fields are 8-byte aligned, so the precompiled accessors in FieldAlignmentDerivedC
// must not bake in an offset relative to the start of the derived fields.
//
// This assembly is not compiled with Crossgen2. The JIT uses the runtime's field offsets for the
// direct field accesses below, so they are the reference for the precompiled accessors.
public static class FieldBaseOffsetAlignment
{
    static bool s_failed;

    static void Check(string testName, bool passed)
    {
        if (!passed)
        {
            Console.WriteLine($"  FAILED: {testName}");
            s_failed = true;
        }
    }

    static void TestDouble()
    {
        object tag = new object();
        DerivedDouble obj = new DerivedDouble { Tag = tag };

        obj.SetValue(42.5);
        Check("DerivedDouble.SetValue stores the field", obj.Value == 42.5);
        Check("DerivedDouble.SetValue preserves the following field", ReferenceEquals(obj.Tag, tag));

        obj.Value = -1.25;
        Check("DerivedDouble.GetValue loads the field", obj.GetValue() == -1.25);

        // An overwritten object reference crashes the GC.
        GC.Collect();
        GC.KeepAlive(obj);
    }

    static void TestLong()
    {
        object tag = new object();
        DerivedLong obj = new DerivedLong { Tag = tag };

        obj.SetValue(0x1122334455667788);
        Check("DerivedLong.SetValue stores the field", obj.Value == 0x1122334455667788);
        Check("DerivedLong.SetValue preserves the following field", ReferenceEquals(obj.Tag, tag));

        obj.Value = 42;
        Check("DerivedLong.GetValue loads the field", obj.GetValue() == 42);

        GC.Collect();
        GC.KeepAlive(obj);
    }

    public static int Main()
    {
        TestDouble();
        TestLong();

        Console.WriteLine(s_failed ? "FAILED" : "PASSED");
        return s_failed ? 1 : 100;
    }
}
