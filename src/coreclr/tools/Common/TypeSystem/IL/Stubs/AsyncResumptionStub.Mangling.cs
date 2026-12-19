// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Internal.IL.Stubs;
using Internal.Text;
using Internal.TypeSystem;

namespace ILCompiler
{
    public partial class AsyncResumptionStub : ILStubMethod, IPrefixMangledMethod
    {
        MethodDesc IPrefixMangledMethod.BaseMethod => _targetMethod;

        ReadOnlySpan<byte> IPrefixMangledMethod.Prefix => ContextOffset == 0
            ? "Resume"u8
            : new Utf8StringBuilder().Append("Resume"u8).Append(checked((int)ContextOffset)).AsSpan();
    }
}
