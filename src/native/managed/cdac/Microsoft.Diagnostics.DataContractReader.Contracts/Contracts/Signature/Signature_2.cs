// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

namespace Microsoft.Diagnostics.DataContractReader.Contracts;

internal sealed class Signature_2(Target target) : Signature_1(target), ISignature
{
    TargetPointer ISignature.GetVarArgArgsBase(TargetPointer vaSigCookieAddr) => throw new NotImplementedException();

    void ISignature.GetVarArgSignature(TargetPointer vaSigCookieAddr, out TargetPointer signatureAddress, out uint signatureLength) => throw new NotImplementedException();
}
