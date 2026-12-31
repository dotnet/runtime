// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace LibraryImportGenerator.IntegrationTests
{
    internal partial class NativeExportsNE
    {
        internal partial class CallingConventions
        {
            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "add_integers_cdecl")]
            [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
            public static unsafe partial long AddLongsCdecl(long i, long j, long k, long l, long m, long n, long o, long p, long q);
            [LibraryImport(NativeExportsNE_Binary, EntryPoint = "add_integers_stdcall")]
            [UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall)])]
            public static unsafe partial long AddLongsStdcall(long i, long j, long k, long l, long m, long n, long o, long p, long q);
        }
    }

    public class CallingConventionTests
    {
        [Fact]
        public void UnmanagedCallConvPropagated()
        {
            Random rng = new Random(1234);
            long i = rng.Next();
            long j = rng.Next();
            long k = rng.Next();
            long l = rng.Next();
            long m = rng.Next();
            long n = rng.Next();
            long o = rng.Next();
            long p = rng.Next();
            long q = rng.Next();
            long expected = i + j + k + l + m + n + o + p + q;
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, NativeExportsNE.CallingConventions.AddLongsCdecl(i, j, k, l, m, n, o, p, q));
                Assert.Equal(expected, NativeExportsNE.CallingConventions.AddLongsStdcall(i, j, k, l, m, n, o, p, q));
            }
        }
    }
}
