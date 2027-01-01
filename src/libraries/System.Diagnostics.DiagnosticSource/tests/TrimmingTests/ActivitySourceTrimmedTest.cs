// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;

internal static class Program
{
    private static int Main()
    {
        using ActivitySource source = new("trim-probe");
        using ActivityListener listener = new()
        {
            ShouldListenTo = static _ => throw new InvalidOperationException("Disabled ActivitySource evaluated the listener filter."),
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };

        ActivitySource.AddActivityListener(listener);
        listener.RefreshSources();
        if (source.HasListeners() || source.CreateActivity("create", ActivityKind.Internal) is not null ||
            source.StartActivity("start") is not null)
        {
            return 1;
        }

        using DiagnosticListener diagnosticListener = new("diagnostic-probe");
        using Activity activity = new Activity("manual").Start();
        if (!ReferenceEquals(Activity.Current, activity) || diagnosticListener.Name != "diagnostic-probe")
        {
            return 2;
        }

        return IsTypePresent("System.Diagnostics.SynchronizedList`1") ||
               IsTypePresent("System.Diagnostics.DsesActivitySourceListener") ? 3 : 100;
    }

    // Keep the type name opaque to the linker so the check cannot root it.
    private static bool IsTypePresent(string name) => typeof(ActivitySource).Assembly.GetType(name, throwOnError: false) is not null;
}
