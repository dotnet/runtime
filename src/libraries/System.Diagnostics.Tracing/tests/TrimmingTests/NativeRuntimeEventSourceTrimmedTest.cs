// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Threading;

const long Bytes = 1024;
GC.AddMemoryPressure(Bytes);
GC.RemoveMemoryPressure(Bytes);

using var waitHandle = new ManualResetEvent(initialState: true);
using var unsignaled = new ManualResetEvent(initialState: false);
if (!waitHandle.WaitOne(0) || WaitHandle.WaitAny([unsignaled, waitHandle], 0) != 1)
{
    Console.Error.WriteLine("Waiting on a signaled event failed.");
    return -1;
}

if (HasType("System.Diagnostics.Tracing.NativeRuntimeEventSource"))
{
    Console.Error.WriteLine("NativeRuntimeEventSource was not trimmed.");
    return -2;
}

return 100;

static bool HasType(string name) => typeof(object).Assembly.GetType(name, throwOnError: false) is not null;
