// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// FieldAlignmentVersionedDerived is compiled against version 1 of this assembly and runs against version 2.
// Adding or removing a double changes whether these types require 8-byte alignment on ARM32 and WASM.
public class BaseGainsDouble
{
    public byte Flag;
#if V2
    public double Added;
#endif
}

public class BaseLosesDouble
{
    public byte Flag;
#if !V2
    public double Removed;
#endif
}
