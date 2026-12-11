// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Xunit;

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
    static void TestDouble()
    {
        object tag = new object();
        DerivedDouble obj = new DerivedDouble { Tag = tag };

        obj.SetValue(42.5);
        Assert.True(obj.Value == 42.5, "DerivedDouble.SetValue did not store the field correctly");
        Assert.True(ReferenceEquals(obj.Tag, tag), "DerivedDouble.SetValue overwrote the following field");

        obj.Value = -1.25;
        Assert.True(obj.GetValue() == -1.25, "DerivedDouble.GetValue did not load the field correctly");

        // An overwritten object reference crashes the GC.
        GC.Collect();
        GC.KeepAlive(obj);
    }

    static void TestLong()
    {
        object tag = new object();
        DerivedLong obj = new DerivedLong { Tag = tag };

        obj.SetValue(0x1122334455667788);
        Assert.True(obj.Value == 0x1122334455667788, "DerivedLong.SetValue did not store the field correctly");
        Assert.True(ReferenceEquals(obj.Tag, tag), "DerivedLong.SetValue overwrote the following field");

        obj.Value = 42;
        Assert.True(obj.GetValue() == 42, "DerivedLong.GetValue did not load the field correctly");

        GC.Collect();
        GC.KeepAlive(obj);
    }

    public static int Main()
    {
        // With just one inherited byte, the 4-byte field base needs another 4 bytes of
        // padding before the runtime's 8-byte enum field.
        var enumObj = new DerivedLongEnum { Value = LongEnum.Expected };
        Assert.True(enumObj.GetValue() == LongEnum.Expected, "DerivedLongEnum.GetValue did not load the field correctly");
        enumObj.SetValue(default);
        Assert.True(enumObj.Value == default, "DerivedLongEnum.SetValue did not store the field correctly");

        TestDouble();
        TestLong();

        return 100;
    }
}
