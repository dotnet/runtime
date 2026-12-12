// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Xunit;

// FieldAlignmentVersionedDerived is compiled against version 1 of FieldAlignmentVersionedBase, but this
// test runs against version 2. BaseGainsDouble gains a double and BaseLosesDouble loses one, so whether
// the base type requires 8-byte alignment on ARM32 and WASM changes after the derived assembly is compiled.
// The precompiled accessors must still access the fields where the runtime places them.
//
// This assembly is not compiled with Crossgen2. The JIT uses the runtime's field offsets for the
// direct field accesses below, so they are the reference for the precompiled accessors.
public static class FieldBaseOffsetAlignmentVersioning
{
    static void TestGainsDoubleSmallFields()
    {
        object tag = new object();
        GainsDoubleSmallFields obj = new GainsDoubleSmallFields { Flag = 0x5A, Tag = tag };

        obj.SetValue(0x12345678);
        obj.SetSmall(0xA5);
        Assert.True(obj.Value == 0x12345678, "GainsDoubleSmallFields.SetValue did not store the field correctly");
        Assert.True(obj.Small == 0xA5, "GainsDoubleSmallFields.SetSmall did not store the field correctly");
        Assert.True(obj.Flag == 0x5A, "GainsDoubleSmallFields setters overwrote the base field");
        Assert.True(ReferenceEquals(obj.Tag, tag), "GainsDoubleSmallFields setters overwrote the following field");

        obj.Value = 42;
        obj.Small = 7;
        Assert.True(obj.GetValue() == 42, "GainsDoubleSmallFields.GetValue did not load the field correctly");
        Assert.True(obj.GetSmall() == 7, "GainsDoubleSmallFields.GetSmall did not load the field correctly");

        // An overwritten object reference crashes the GC.
        GC.Collect();
        GC.KeepAlive(obj);
    }

    static void TestGainsDoubleLongField()
    {
        object tag = new object();
        GainsDoubleLongField obj = new GainsDoubleLongField { Flag = 0x5A, Tag = tag };

        obj.SetValue(0x1122334455667788);
        Assert.True(obj.Value == 0x1122334455667788, "GainsDoubleLongField.SetValue did not store the field correctly");
        Assert.True(obj.Flag == 0x5A, "GainsDoubleLongField.SetValue overwrote the base field");
        Assert.True(ReferenceEquals(obj.Tag, tag), "GainsDoubleLongField.SetValue overwrote the following field");

        obj.Value = 42;
        Assert.True(obj.GetValue() == 42, "GainsDoubleLongField.GetValue did not load the field correctly");

        GC.Collect();
        GC.KeepAlive(obj);
    }

    static void TestLosesDoubleSmallFields()
    {
        object tag = new object();
        LosesDoubleSmallFields obj = new LosesDoubleSmallFields { Flag = 0x5A, Tag = tag };

        obj.SetValue(0x12345678);
        obj.SetSmall(0xA5);
        Assert.True(obj.Value == 0x12345678, "LosesDoubleSmallFields.SetValue did not store the field correctly");
        Assert.True(obj.Small == 0xA5, "LosesDoubleSmallFields.SetSmall did not store the field correctly");
        Assert.True(obj.Flag == 0x5A, "LosesDoubleSmallFields setters overwrote the base field");
        Assert.True(ReferenceEquals(obj.Tag, tag), "LosesDoubleSmallFields setters overwrote the following field");

        obj.Value = 42;
        obj.Small = 7;
        Assert.True(obj.GetValue() == 42, "LosesDoubleSmallFields.GetValue did not load the field correctly");
        Assert.True(obj.GetSmall() == 7, "LosesDoubleSmallFields.GetSmall did not load the field correctly");

        GC.Collect();
        GC.KeepAlive(obj);
    }

    static void TestLosesDoubleLongField()
    {
        object tag = new object();
        LosesDoubleLongField obj = new LosesDoubleLongField { Flag = 0x5A, Tag = tag };

        obj.SetValue(0x1122334455667788);
        Assert.True(obj.Value == 0x1122334455667788, "LosesDoubleLongField.SetValue did not store the field correctly");
        Assert.True(obj.Flag == 0x5A, "LosesDoubleLongField.SetValue overwrote the base field");
        Assert.True(ReferenceEquals(obj.Tag, tag), "LosesDoubleLongField.SetValue overwrote the following field");

        obj.Value = 42;
        Assert.True(obj.GetValue() == 42, "LosesDoubleLongField.GetValue did not load the field correctly");

        GC.Collect();
        GC.KeepAlive(obj);
    }

    public static int Main()
    {
        Assert.True(typeof(BaseGainsDouble).GetField("Added") != null, "The test is not running against version 2 of FieldAlignmentVersionedBase");
        Assert.True(typeof(BaseLosesDouble).GetField("Removed") == null, "The test is not running against version 2 of FieldAlignmentVersionedBase");

        TestGainsDoubleSmallFields();
        TestGainsDoubleLongField();
        TestLosesDoubleSmallFields();
        TestLosesDoubleLongField();

        return 100;
    }
}
