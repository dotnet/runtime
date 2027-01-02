// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace System.Threading.Tests
{
    public class VolatileTests
    {
        [Fact]
        public void Barriers_DoNotThrow()
        {
            Volatile.ReadBarrier();
            Volatile.WriteBarrier();
        }

        [Fact]
        public void BarriersViaReflection()
        {
            MethodInfo readBarrierMethod = typeof(Volatile).GetMethod(nameof(Volatile.ReadBarrier), BindingFlags.Public | BindingFlags.Static);
            MethodInfo writeBarrierMethod = typeof(Volatile).GetMethod(nameof(Volatile.WriteBarrier), BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(readBarrierMethod);
            Assert.NotNull(writeBarrierMethod);
            readBarrierMethod.Invoke(null, null);
            writeBarrierMethod.Invoke(null, null);
        }

        [Fact]
        public void BarriersAndVolatileOperations()
        {
            int value1 = 0;
            int value2 = 0;
            long value3 = 0;

            Volatile.ReadBarrier();
            Volatile.WriteBarrier();

            Volatile.Write(ref value1, 42);
            Volatile.WriteBarrier();
            Assert.Equal(42, value1);

            Volatile.ReadBarrier();
            int result1 = Volatile.Read(ref value1);
            Assert.Equal(42, result1);

            Volatile.ReadBarrier();
            Volatile.ReadBarrier();
            Volatile.WriteBarrier();
            Volatile.WriteBarrier();

            Volatile.Write(ref value2, 100);
            Volatile.WriteBarrier();
            Volatile.ReadBarrier();
            int result2 = Volatile.Read(ref value2);
            Assert.Equal(100, result2);

            Volatile.Write(ref value3, 123456789L);
            Volatile.ReadBarrier();
            long result3 = Volatile.Read(ref value3);
            Assert.Equal(123456789L, result3);
        }

        private sealed class Fields64
        {
            public long Before = 0x1111111111111111;
            public long Int64;
            public ulong UInt64;
            public double Double;
            public long After = 0x2222222222222222;
        }

        [Theory]
        [InlineData(0L)]
        [InlineData(1L)]
        [InlineData(-1L)]
        [InlineData(0x0123456789ABCDEF)]
        [InlineData(0x00000000FFFFFFFF)]
        [InlineData(long.MinValue)]
        [InlineData(long.MaxValue)]
        [InlineData(unchecked((long)0xFFF8000000001234))] // NaN with a payload
        public void ReadWrite_64Bit(long bits)
        {
            var fields = new Fields64();

            Volatile.Write(ref fields.Int64, bits);
            Volatile.Write(ref fields.UInt64, (ulong)~bits);
            Volatile.Write(ref fields.Double, BitConverter.Int64BitsToDouble(bits));

            Assert.Equal(bits, Volatile.Read(ref fields.Int64));
            Assert.Equal((ulong)~bits, Volatile.Read(ref fields.UInt64));
            Assert.Equal(bits, BitConverter.DoubleToInt64Bits(Volatile.Read(ref fields.Double)));

            Assert.Equal(bits, fields.Int64);
            Assert.Equal((ulong)~bits, fields.UInt64);
            Assert.Equal(bits, BitConverter.DoubleToInt64Bits(fields.Double));
            Assert.Equal(0x1111111111111111, fields.Before);
            Assert.Equal(0x2222222222222222, fields.After);
        }

        [Fact]
        public void ReadWrite_64Bit_NullRef_Throws()
        {
            Assert.Throws<NullReferenceException>(() => Volatile.Read(ref Unsafe.NullRef<long>()));
            Assert.Throws<NullReferenceException>(() => Volatile.Read(ref Unsafe.NullRef<double>()));
            Assert.Throws<NullReferenceException>(() => Volatile.Write(ref Unsafe.NullRef<long>(), 1));
            Assert.Throws<NullReferenceException>(() => Volatile.Write(ref Unsafe.NullRef<double>(), 1.0));
        }

        [Fact]
        public void ReadWrite_64Bit_Loop()
        {
            var fields = new Fields64();
            int iterations = 0;

            while (Volatile.Read(ref fields.Int64) < 100)
            {
                Volatile.Write(ref fields.Int64, Volatile.Read(ref fields.Int64) + 1);
                Volatile.Write(ref fields.Double, Volatile.Read(ref fields.Double) + 0.5);
                iterations++;
            }

            Assert.Equal(100, iterations);
            Assert.Equal(100, fields.Int64);
            Assert.Equal(50.0, fields.Double);
        }
    }
}
