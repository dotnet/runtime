// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public class Runtime_135497
{
    private class Holder
    {
        public (Vector<byte>, Vector<byte>) Table;
    }

    [Fact]
    public static void TestEntryPoint()
    {
        if (Sve2.IsSupported)
        {
            var holder = new Holder { Table = (new Vector<byte>(10), new Vector<byte>(20)) };
            var tables = new[] { holder.Table };

            for (int i = 0; i < 2; i++)
            {
                Vector<byte> indices = Vector<byte>.Indices + new Vector<byte>((byte)(i * Vector<byte>.Count));
                Vector<byte> expected = new Vector<byte>((byte)(10 + i * 10));

                Assert.Equal(expected, LookupField(holder, indices));
                Assert.Equal(expected, LookupArray(tables, indices));
                Assert.Equal(expected, LookupCall(holder, indices));
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<byte> LookupField(Holder holder, Vector<byte> indices)
        => Sve2.VectorTableLookup(holder.Table, indices);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<byte> LookupArray((Vector<byte>, Vector<byte>)[] tables, Vector<byte> indices)
        => Sve2.VectorTableLookup(tables[0], indices);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<byte> LookupCall(Holder holder, Vector<byte> indices)
        => Sve2.VectorTableLookup(GetTable(holder), indices);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Vector<byte>, Vector<byte>) GetTable(Holder holder) => holder.Table;
}
