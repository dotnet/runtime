// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Reflection.Metadata;

namespace BlazorBasicTestApp;

internal static class MetadataUpdaterProbe
{
    public static void Run()
    {
        Console.WriteLine($"TestOutput -> MetadataUpdater.IsSupported: {MetadataUpdater.IsSupported}");
        if (MetadataUpdater.IsSupported)
        {
            return;
        }

        try
        {
            MetadataUpdater.ApplyUpdate(typeof(MetadataUpdaterProbe).Assembly, new byte[1], new byte[1], ReadOnlySpan<byte>.Empty);
            Console.WriteLine("TestOutput -> MetadataUpdater.ApplyUpdate: no exception");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"TestOutput -> MetadataUpdater.ApplyUpdate: {ex.GetType().FullName}");
        }
    }
}
