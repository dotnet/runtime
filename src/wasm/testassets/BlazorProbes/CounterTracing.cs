// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Text;

namespace BlazorBasicTestApp;

internal static class CounterTracing
{
    public static void LogIncrement()
    {
        for (int i = 0; i < 100; i++)
        {
            var message = new StringBuilder();
            message.Append("Incrementing count: ");
            message.Append(i);
            message.Append(' ');
            message.Append(DateTime.Now.ToString("O"));
            if (i % 50 == 0)
            {
                Console.WriteLine(message.ToString());
            }
        }
    }
}
