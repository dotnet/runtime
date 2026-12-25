// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Xunit;

public class OversizedAllocations
{
    [Theory]
    [InlineData(0x3FFFFFE0)]
    [InlineData(int.MaxValue)]
    public static void OversizedString_ThrowsOutOfMemoryException(int length)
    {
        OutOfMemoryException constructorException = Assert.Throws<OutOfMemoryException>(() => new string('a', length));
        OutOfMemoryException createException = Assert.Throws<OutOfMemoryException>(() => string.Create(length, 0, static (span, state) => { }));

        Assert.NotEqual(new OutOfMemoryException().Message, constructorException.Message);
        Assert.Equal(constructorException.Message, createException.Message);

        if (IntPtr.Size == 8)
        {
            string expectedMessage = Assert.Throws<OutOfMemoryException>(() => new byte[int.MaxValue]).Message;
            Assert.Equal(expectedMessage, constructorException.Message);
        }
    }

    [Fact]
    public static void OversizedArrays_ThrowConsistentOutOfMemoryException()
    {
        // CoreCLR QCalls can replace the exception, so compare against Array.CreateInstance.
        string expected = Assert.Throws<OutOfMemoryException>(() => Array.CreateInstance(typeof(byte), int.MaxValue)).Message;
        Assert.Equal(expected, Assert.Throws<OutOfMemoryException>(() => GC.AllocateArray<byte>(int.MaxValue)).Message);
        Assert.Equal(expected, Assert.Throws<OutOfMemoryException>(() => GC.AllocateUninitializedArray<byte>(int.MaxValue)).Message);
        Assert.Equal(expected, Assert.Throws<OutOfMemoryException>(() => new byte[65536, 65536]).Message);
        Assert.Equal(expected, Assert.Throws<OutOfMemoryException>(() => new byte[0, int.MaxValue]).Message);
        if (IntPtr.Size == 4)
        {
            Assert.Equal(expected, Assert.Throws<OutOfMemoryException>(() => new long[0x40000000]).Message);
        }
    }
}
