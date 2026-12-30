// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices.JavaScript;
using System.Threading.Tasks;

internal static partial class DeferredInteropTest
{
    private static readonly TaskCompletionSource s_release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [JSImport("recordStart", "deferred-interop-test")]
    private static partial void RecordStart(int id);

    [JSExport]
    internal static async Task<int> Call(int id)
    {
        RecordStart(id);
        if (id == 1)
        {
            await s_release.Task;
        }

        return id;
    }

    [JSExport]
    internal static Task Release()
    {
        s_release.SetResult();
        return Task.CompletedTask;
    }
}
