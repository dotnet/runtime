// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

// Test "X ^ -1" to "~X" and "~X ^ -1" to "X"
public class Program
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Fact]
    public static int CheckXorToNot()
    {
        bool fail = false;

        if (Xor(0xAB, 0xCD) != 0x66)
        {
            fail = true;
        }

        if(XorSwapNot(0xAB) != 0xFFFFFF54)
        {
            fail = true;
        }

        if(NotXorToIdentity(0xAB) != 0xAB)
        {
            fail = true;
        }

        if (fail)
        {
            return 101;
        }
        return 100;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static uint Xor(uint a, uint b)
    {
        //X64-FULL-LINE: mov [[REG0:[a-z0-9]+]], [[REG1:[a-z0-9]+]]
        //X64-FULL-LINE-NEXT: xor [[REG0]], [[REG2:[a-z0-9]+]]
        return a ^ b;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static uint XorSwapNot(uint a)
    {
        //X64-FULL-LINE: mov [[REG0:[a-z0-9]+]], [[REG1:[a-z0-9]+]]
        //X64-FULL-LINE-NEXT: not [[REG0]]
        return a ^ unchecked((uint)-1);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static uint NotXorToIdentity(uint a)
    {
        //X64: mov
        //X64-NOT: not
        //X64-NOT: xor
        //X64: ret
        return ~a ^ unchecked((uint)-1);
    }
}
