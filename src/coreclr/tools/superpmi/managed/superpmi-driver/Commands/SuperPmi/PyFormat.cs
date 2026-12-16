// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Globalization;

namespace SuperPmi.Driver;

/// <summary>
/// A metric value that remembers whether it is an integer or a floating point number, so that summaries format
/// it ("{:,d}" vs "{:,.2f}") and serialize it to JSON (5 vs 5.0) the same way regardless of where it came from.
/// </summary>
internal readonly record struct Num(double Value, bool IsFloat)
{
    public static readonly Num Zero = new(0, false);

    public static Num Int(long value) => new(value, false);

    public static Num Float(double value) => new(value, true);

    /// <summary>Parses a CSV value: a float if it contains '.', else an integer.</summary>
    public static Num Parse(string text) =>
        text.Contains('.') ? Float(double.Parse(text, CultureInfo.InvariantCulture)) : Int(long.Parse(text, CultureInfo.InvariantCulture));

    public long AsLong => (long)Value;

    public static Num operator +(Num a, Num b) => new(a.Value + b.Value, a.IsFloat || b.IsFloat);

    public static Num operator -(Num a, Num b) => new(a.Value - b.Value, a.IsFloat || b.IsFloat);

    /// <summary>Python's str() of the value.</summary>
    public override string ToString() => IsFloat ? Py.FloatRepr(Value) : AsLong.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A set of named metrics, e.g. the "Overall" metrics of a collection.</summary>
internal sealed class MetricSet : Dictionary<string, Num>
{
    public MetricSet()
    {
    }

    public MetricSet(MetricSet other) : base(other)
    {
    }
}

/// <summary>The "Overall", "MinOpts" and "FullOpts" metric sets of one side (base or diff) of a diff.</summary>
internal sealed class DiffMetrics : Dictionary<string, MetricSet>
{
}

/// <summary>Formatting that matches Python's format specifications used by the summaries and log messages.</summary>
internal static class PyFormat
{
    private static readonly CultureInfo s_invariant = CultureInfo.InvariantCulture;

    /// <summary>"{:,d}"</summary>
    public static string Int(long value) => value.ToString("N0", s_invariant);

    /// <summary>"{:,d}" of an integral metric.</summary>
    public static string Int(Num value) => Int(value.AsLong);

    /// <summary>"{:.Nf}", or "{:,.Nf}" with <paramref name="thousands"/>.</summary>
    public static string Fixed(double value, int decimals, bool thousands = false) =>
        value.ToString((thousands ? "N" : "F") + decimals.ToString(s_invariant), s_invariant);

    /// <summary>"{:.N%}"</summary>
    public static string Percent(double value, int decimals) => Fixed(value * 100, decimals) + "%";
}
