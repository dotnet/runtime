// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using Xunit;

readonly record struct OsrAabb(Vector3 Min, Vector3 Max);

readonly struct OsrFrustum
{
    [InlineArray(6)]
    private struct Sides
    {
        private Plane _first;
    }

    private readonly Sides _planes;

    public OsrFrustum(Plane plane)
    {
        Sides sides = default;
        for (int i = 0; i < 6; i++)
        {
            sides[i] = plane;
        }
        _planes = sides;
    }

    public bool Contains(OsrAabb box)
    {
        for (int i = 0; i < 6; i++)
        {
            Plane plane = _planes[i];
            Vector3 normal = plane.Normal;
            Vector3 furthest = new(
                normal.X >= 0 ? box.Max.X : box.Min.X,
                normal.Y >= 0 ? box.Max.Y : box.Min.Y,
                normal.Z >= 0 ? box.Max.Z : box.Min.Z);

            if (Vector3.Dot(normal, furthest) + plane.D < 0)
            {
                return false;
            }
        }

        return true;
    }
}

sealed class OsrGroup
{
    public IReadOnlyList<(int Mesh, Matrix4x4 Transform, string Name, OsrAabb Bounds)>? Parts { get; init; }
}

public class Runtime_138484
{
    private readonly Dictionary<string, int> _looks = new(StringComparer.Ordinal);
    private readonly List<(int Mesh, Matrix4x4 Transform, int Look, OsrAabb Bounds)> _items = new();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private int Draw(IReadOnlyList<OsrGroup> groups, OsrFrustum view)
    {
        _items.Clear();

        for (int frame = 0; frame < 3000; frame++)
        {
            for (int m = 0; m < groups.Count; m++)
            {
                if (groups[m].Parts is not { } parts)
                {
                    continue;
                }

                for (int t = 0; t < parts.Count; t++)
                {
                    (int mesh, Matrix4x4 transform, string name, OsrAabb bounds) = parts[t];

                    if (!view.Contains(bounds))
                    {
                        continue;
                    }

                    if (!_looks.TryGetValue(name, out int look))
                    {
                        look = name.Length;
                    }

                    if (!ReferenceEquals(name, parts[t].Item3))
                    {
                        return -1;
                    }

                    _looks[name] = look;
                    _items.Add((mesh, transform, look, bounds));
                }
            }
        }

        return _items.Count;
    }

    [Fact]
    public static void TestEntryPoint()
    {
        var groups = new List<OsrGroup>();

        for (int g = 0; g < 400; g++)
        {
            var parts = new List<(int, Matrix4x4, string, OsrAabb)>();

            for (int p = 0; p < 8; p++)
            {
                parts.Add((
                    g * 8 + p,
                    Matrix4x4.CreateTranslation(g, p, 1),
                    $"look-{g % 37}-{p}",
                    new OsrAabb(
                        new Vector3(g, 0, p),
                        new Vector3(g + 1, 2, p + 1))));
            }

            groups.Add(new OsrGroup { Parts = parts });
        }

        OsrFrustum view = new(new Plane(new Vector3(0, 1, 0), 0));
        var drawer = new Runtime_138484();
        Assert.Equal(400 * 8 * 3000, drawer.Draw(groups, view));
    }
}
