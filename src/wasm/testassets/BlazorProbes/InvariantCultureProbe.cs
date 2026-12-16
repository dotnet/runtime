// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Globalization;

namespace BlazorBasicTestApp;

internal static class InvariantCultureProbe
{
    public static void Run()
    {
        try
        {
            CultureInfo culture = new("es-ES", useUserOverride: false);
            Console.WriteLine($"TestOutput -> es-ES: Is-LCID-InvariantCulture: {culture.LCID == CultureInfo.InvariantCulture.LCID}, NativeName: {culture.NativeName}");
        }
        catch (CultureNotFoundException ex)
        {
            Console.WriteLine($"TestOutput -> Could not create es-ES culture: {ex.Message}");
        }

        Console.WriteLine($"TestOutput -> CurrentCulture.NativeName: {CultureInfo.CurrentCulture.NativeName}");
    }
}
