// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;

namespace SuperPmi.Driver;

internal static class TextLines
{
    /// <summary>The lines of <paramref name="text"/> without their "\n", "\r\n" or "\r" terminators.</summary>
    public static List<string> Split(string text)
    {
        List<string> lines = [];
        using StringReader reader = new(text);
        while (reader.ReadLine() is string line)
        {
            lines.Add(line);
        }

        return lines;
    }
}
