// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Loop cloning for multi-dimensional (rectangular) array bounds checks.
//
// Each test method is shaped so the fast clone (with bounds checks stripped)
// is correct, and the slow clone (with bounds checks intact) is also
// exercised by inputs that would OOB the fast path. The JIT picks between
// them via runtime cloning conditions, so we need both paths to produce the
// right answer (or the expected throw).
//
// The methods under test are AggressiveOptimization: they run only a few
// times, so under tiering they would otherwise stay at Tier0 and never clone.

using System;
using System.Runtime.CompilerServices;
using TestLibrary;
using Xunit;

public class MdArrayCloning
{
    // ---- Helpers ----------------------------------------------------------

    static int[,] Make2D(int rows, int cols)
    {
        var a = new int[rows, cols];
        for (int i = 0; i < rows; i++)
            for (int j = 0; j < cols; j++)
                a[i, j] = i * cols + j;
        return a;
    }

    static int[,,] Make3D(int d0, int d1, int d2)
    {
        var a = new int[d0, d1, d2];
        for (int i = 0; i < d0; i++)
            for (int j = 0; j < d1; j++)
                for (int k = 0; k < d2; k++)
                    a[i, j, k] = ((i * d1) + j) * d2 + k;
        return a;
    }

    // ---- Cases where bounds-check elimination must be safe ----------------

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DDimLimits(int[,] a)
    {
        // Loop bounds match a.GetLength(d), accessed at a[i,j] — both bounds
        // checks should be removable.
        int sum = 0;
        for (int i = 0; i < a.GetLength(0); i++)
            for (int j = 0; j < a.GetLength(1); j++)
                sum += a[i, j];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DCachedLengths(int[,] a)
    {
        // Lengths cached in locals; the cloning condition becomes
        // (len0 <= a.MDLen0) which is true iff the local matches.
        int len0 = a.GetLength(0);
        int len1 = a.GetLength(1);
        int sum  = 0;
        for (int i = 0; i < len0; i++)
            for (int j = 0; j < len1; j++)
                sum += a[i, j];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum3D(int[,,] a)
    {
        int sum = 0;
        for (int i = 0; i < a.GetLength(0); i++)
            for (int j = 0; j < a.GetLength(1); j++)
                for (int k = 0; k < a.GetLength(2); k++)
                    sum += a[i, j, k];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DLengthMinus1(int[,] a)
    {
        // Limit with constant offset: `< len - 1`.
        int sum = 0;
        for (int i = 0; i < a.GetLength(0) - 1; i++)
            for (int j = 0; j < a.GetLength(1) - 1; j++)
                sum += a[i, j];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DNeedsZeroTripGuard(int[,] a)
    {
        int sum = 0;
        for (int i = 1; i < a.GetLength(0); i++)
            sum += a[i, 0];
        return sum;
    }

    // ---- Cases where the runtime guard must NOT pick the fast path --------

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DUserLimit(int[,] a, int limit0, int limit1)
    {
        // User-provided limits can exceed the actual dim lengths. The cloning
        // condition checks at runtime that limit0 <= MDLen0 and limit1 <=
        // MDLen1 before taking the fast clone. If a limit is too large the
        // slow clone (with bounds checks) must run.
        int sum = 0;
        for (int i = 0; i < limit0; i++)
            for (int j = 0; j < limit1; j++)
                sum += a[i, j];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DSwappedIndex(int[,] a, int limit)
    {
        // Iter var bound by `limit` is used as the column index, which is
        // bounded by a.GetLength(1) NOT a.GetLength(0). For a square matrix
        // this is fine; for non-square it can OOB when limit > GetLength(1).
        int sum = 0;
        for (int i = 0; i < limit; i++)
            sum += a[0, i];
        return sum;
    }

    // ---- "Trivially true" condition path ----------------------------------

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DDirect(int[,] a, int dim0Hint)
    {
        // Outer loop limit == access dim length, so the cloning condition
        // MDLen0 <= MDLen0 is trivially true → static optimization removes
        // the dim-0 bounds check without duplicating the loop.
        int sum = 0;
        for (int i = 0; i < a.GetLength(0); i++)
            sum += a[i, dim0Hint];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DStride2(int[,] a)
    {
        // Non-unit (constant) stride.
        int sum = 0;
        for (int i = 0; i < a.GetLength(0); i += 2)
            for (int j = 0; j < a.GetLength(1); j += 2)
                sum += a[i, j];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DDecreasing(int[,] a)
    {
        // Decreasing IV (i--).
        int sum = 0;
        for (int i = a.GetLength(0) - 1; i >= 0; i--)
            for (int j = a.GetLength(1) - 1; j >= 0; j--)
                sum += a[i, j];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DDecStride2(int[,] a)
    {
        // Decreasing non-unit stride.
        int sum = 0;
        for (int i = a.GetLength(0) - 1; i >= 0; i -= 2)
            for (int j = a.GetLength(1) - 1; j >= 0; j -= 2)
                sum += a[i, j];
        return sum;
    }

    // ---- foreach / GetUpperBound (issue #103321) pattern ------------------

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DGetUpperBound(int[,] a)
    {
        // The literal #103321 example: inline GetLowerBound/GetUpperBound on
        // each iteration. The limit shape is LOWER + LEN - 1; the iter init
        // is LOWER. Both must match for the bounded-range optimization to
        // fire (and strip the per-dim bounds check on a[i,j]).
        int sum = 0;
        for (int i = a.GetLowerBound(0); i < a.GetUpperBound(0); i++)
            for (int j = a.GetLowerBound(1); j < a.GetUpperBound(1); j++)
                sum += a[i, j];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DGetUpperBoundLE(int[,] a)
    {
        // LE variant: iterates the full valid index range.
        int sum = 0;
        for (int i = a.GetLowerBound(0); i <= a.GetUpperBound(0); i++)
            for (int j = a.GetLowerBound(1); j <= a.GetUpperBound(1); j++)
                sum += a[i, j];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum1DOfDim0_GetUpperBound(int[,] a)
    {
        // Bounded-range loop on dim 0, body accesses a fixed column. The
        // dim-0 bounds check on the access is removable.
        int sum = 0;
        for (int i = a.GetLowerBound(0); i < a.GetUpperBound(0); i++)
            sum += a[i, 0];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DInitMismatch(int[,] a)
    {
        // Init is a const 0 but the limit is GetUpperBound(0) — these don't
        // bracket the iter range to the valid index range, so the bounded-
        // range optimization must not apply. Cloning bails entirely (limit
        // not analyzable) so the original loop with bounds checks runs.
        int sum = 0;
        for (int i = 0; i < a.GetUpperBound(0); i++)
            sum += a[i, 0];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DForeach(int[,] a)
    {
        int sum = 0;
        foreach (int value in a)
            sum += value;
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum3DForeach(int[,,] a)
    {
        int sum = 0;
        foreach (int value in a)
            sum += value;
        return sum;
    }

    // ---- Sum reference (slow but obviously correct) -----------------------

    static int Sum2DSlow(int[,] a, int limit0, int limit1)
    {
        int sum = 0;
        for (int i = 0; i < limit0; i++)
            for (int j = 0; j < limit1; j++)
                sum += a[i, j];
        return sum;
    }

    // ======================================================================
    // Tests where the fast path is provably safe.
    // ======================================================================

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 5)]
    [InlineData(10, 20)]
    [InlineData(100, 1)]
    [InlineData(1, 100)]
    public static void DimLimits_AlwaysSafe(int rows, int cols)
    {
        var a   = Make2D(rows, cols);
        int got = Sum2DDimLimits(a);
        int want = Sum2DSlow(a, rows, cols);
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 5)]
    [InlineData(10, 20)]
    public static void CachedLengths_AlwaysSafe(int rows, int cols)
    {
        var a   = Make2D(rows, cols);
        int got = Sum2DCachedLengths(a);
        int want = Sum2DSlow(a, rows, cols);
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(2, 3, 4)]
    [InlineData(10, 5, 7)]
    public static void Sum3D_AlwaysSafe(int d0, int d1, int d2)
    {
        var a   = Make3D(d0, d1, d2);
        int got = Sum3D(a);
        int want = 0;
        for (int i = 0; i < d0; i++)
            for (int j = 0; j < d1; j++)
                for (int k = 0; k < d2; k++)
                    want += ((i * d1) + j) * d2 + k;
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 5)]
    [InlineData(10, 20)]
    public static void LengthMinus1_AlwaysSafe(int rows, int cols)
    {
        var a   = Make2D(rows, cols);
        int got = Sum2DLengthMinus1(a);
        int want = 0;
        for (int i = 0; i < rows - 1; i++)
            for (int j = 0; j < cols - 1; j++)
                want += a[i, j];
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 5)]
    [InlineData(10, 20)]
    public static void MDLengthLimit_ZeroTripGuard(int rows, int cols)
    {
        var a   = Make2D(rows, cols);
        int got = Sum2DNeedsZeroTripGuard(a);
        int want = 0;
        for (int i = 1; i < rows; i++)
            want += a[i, 0];
        Assert.Equal(want, got);
    }

    [Fact]
    public static void Direct_TriviallyTrueCondition()
    {
        // Trivially-true cloning condition (MDLen0 <= MDLen0).
        var a   = Make2D(10, 5);
        int got = Sum2DDirect(a, 2);
        int want = 0;
        for (int i = 0; i < 10; i++)
            want += a[i, 2];
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 5)]
    [InlineData(10, 20)]
    public static void Stride2_AlwaysSafe(int rows, int cols)
    {
        var a   = Make2D(rows, cols);
        int got = Sum2DStride2(a);
        int want = 0;
        for (int i = 0; i < rows; i += 2)
            for (int j = 0; j < cols; j += 2)
                want += a[i, j];
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 5)]
    [InlineData(10, 20)]
    public static void Decreasing_AlwaysSafe(int rows, int cols)
    {
        var a   = Make2D(rows, cols);
        int got = Sum2DDecreasing(a);
        int want = Sum2DSlow(a, rows, cols);
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 5)]
    [InlineData(10, 20)]
    public static void DecStride2_AlwaysSafe(int rows, int cols)
    {
        var a   = Make2D(rows, cols);
        int got = Sum2DDecStride2(a);
        int want = 0;
        for (int i = rows - 1; i >= 0; i -= 2)
            for (int j = cols - 1; j >= 0; j -= 2)
                want += a[i, j];
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 3)]
    [InlineData(10, 20)]
    public static void GetUpperBound_AlwaysSafe(int rows, int cols)
    {
        // Issue #103321: `for (i = arr.GetLowerBound(d); i < arr.GetUpperBound(d); ...)`.
        var a   = Make2D(rows, cols);
        int got = Sum2DGetUpperBound(a);
        int want = 0;
        for (int i = 0; i < rows - 1; i++)
            for (int j = 0; j < cols - 1; j++)
                want += a[i, j];
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 3)]
    [InlineData(10, 20)]
    public static void GetUpperBoundLE_AlwaysSafe(int rows, int cols)
    {
        var a   = Make2D(rows, cols);
        int got = Sum2DGetUpperBoundLE(a);
        int want = Sum2DSlow(a, rows, cols);
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 7)]
    public static void Sum1DOfDim0_GetUpperBound_AlwaysSafe(int rows, int cols)
    {
        var a   = Make2D(rows, cols);
        int got = Sum1DOfDim0_GetUpperBound(a);
        int want = 0;
        for (int i = 0; i < rows - 1; i++)
            want += a[i, 0];
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 7)]
    public static void InitMismatch_StillCorrect(int rows, int cols)
    {
        // Init constant 0 doesn't match LOWER (= 0 for int[,], but the JIT
        // can't lexically prove that). The bounded-range optimization must
        // not apply; the test asserts only that the answer is still correct.
        var a   = Make2D(rows, cols);
        int got = Sum2DInitMismatch(a);
        int want = 0;
        for (int i = 0; i < rows - 1; i++)
            want += a[i, 0];
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 5)]
    [InlineData(10, 20)]
    public static void Foreach2D_AlwaysSafe(int rows, int cols)
    {
        var a    = Make2D(rows, cols);
        int got  = Sum2DForeach(a);
        int want = Sum2DSlow(a, rows, cols);
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(2, 3, 4)]
    [InlineData(10, 5, 7)]
    public static void Foreach3D_AlwaysSafe(int d0, int d1, int d2)
    {
        var a   = Make3D(d0, d1, d2);
        int got = Sum3DForeach(a);
        int want = 0;
        for (int i = 0; i < d0; i++)
            for (int j = 0; j < d1; j++)
                for (int k = 0; k < d2; k++)
                    want += ((i * d1) + j) * d2 + k;
        Assert.Equal(want, got);
    }

    // ======================================================================
    // Tests where the user-provided limits stay within bounds.
    // The fast path is taken and the answer must match the slow path.
    // ======================================================================

    [Theory]
    [InlineData(10, 20, 10, 20)]   // limits == lengths
    [InlineData(10, 20,  5,  7)]   // limits well inside
    [InlineData(10, 20,  0,  5)]   // zero outer iterations
    [InlineData(10, 20,  5,  0)]   // zero inner iterations
    public static void UserLimit_InBounds_FastPath(int rows, int cols, int l0, int l1)
    {
        var a    = Make2D(rows, cols);
        int got  = Sum2DUserLimit(a, l0, l1);
        int want = Sum2DSlow(a, l0, l1);
        Assert.Equal(want, got);
    }

    // ======================================================================
    // Tests where the limit exceeds a dim length → the cloning condition
    // must steer execution into the slow clone, which throws IOORE.
    // ======================================================================

    [Theory]
    [InlineData(10, 20, 11, 20)]   // outer limit > dim 0
    [InlineData(10, 20, 10, 21)]   // inner limit > dim 1
    [InlineData(10, 20, 100, 5)]   // outer way past dim 0
    public static void UserLimit_OutOfBounds_Throws(int rows, int cols, int l0, int l1)
    {
        var a = Make2D(rows, cols);
        Assert.Throws<IndexOutOfRangeException>(() => Sum2DUserLimit(a, l0, l1));
    }

    // ======================================================================
    // Cross-dim cases: iter var bound by `limit` is used as a different dim.
    // Square matrix: fast path is correct. Non-square with limit > other-dim:
    // must throw.
    // ======================================================================

    [Theory]
    [InlineData(5, 5, 5)]    // square, in-bounds for dim 1 (cols=5)
    [InlineData(5, 5, 3)]    // partial
    [InlineData(5, 5, 0)]    // empty
    [InlineData(3, 7, 7)]    // non-square, in-bounds for dim 1 (cols=7)
    [InlineData(7, 3, 3)]    // non-square, in-bounds for dim 1 (cols=3)
    public static void Swapped_InBounds(int rows, int cols, int limit)
    {
        var a    = Make2D(rows, cols);
        int got  = Sum2DSwappedIndex(a, limit);
        int want = 0;
        for (int i = 0; i < limit; i++)
            want += a[0, i];
        Assert.Equal(want, got);
    }

    [Theory]
    [InlineData(3, 7, 8)]   // limit > cols (dim 1)
    [InlineData(7, 3, 4)]   // limit > cols (dim 1)
    [InlineData(5, 5, 6)]   // limit > both
    public static void Swapped_OutOfBounds_Throws(int rows, int cols, int limit)
    {
        var a = Make2D(rows, cols);
        Assert.Throws<IndexOutOfRangeException>(() => Sum2DSwappedIndex(a, limit));
    }

    // ======================================================================
    // Loop-invariant index in one dimension: the cloning conditions check
    // it once (lower bound is zero and index < length), so an out-of-range
    // index must still throw via the slow clone.
    // ======================================================================

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumRow(int[,] a, int row, int limit)
    {
        int sum = 0;
        for (int j = 0; j < limit; j++)
            sum += a[row, j];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumColumn(int[,] a, int col)
    {
        int sum = 0;
        for (int i = 0; i < a.GetLength(0); i++)
            sum += a[i, col];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumRowBounded(Array a, int row)
    {
        int[,] md  = (int[,])a;
        int    sum = 0;
        for (int j = 0; j < md.GetLength(1); j++)
            sum += md[row, j];
        return sum;
    }

    [Theory]
    [InlineData(4, 6, 0)]
    [InlineData(4, 6, 3)]
    public static void InvariantIndex_InBounds(int rows, int cols, int index)
    {
        var a       = Make2D(rows, cols);
        int wantRow = 0;
        for (int j = 0; j < cols; j++)
            wantRow += a[index, j];
        int wantCol = 0;
        for (int i = 0; i < rows; i++)
            wantCol += a[i, index];

        Assert.Equal(wantRow, SumRow(a, index, cols));
        Assert.Equal(wantCol, SumColumn(a, index));
    }

    [Theory]
    [InlineData(4, 6, 4)]    // row == rows
    [InlineData(4, 6, -1)]   // negative row
    [InlineData(4, 6, int.MinValue)]
    public static void InvariantIndex_OutOfBounds_Throws(int rows, int cols, int row)
    {
        var a = Make2D(rows, cols);
        Assert.Throws<IndexOutOfRangeException>(() => SumRow(a, row, cols));
    }

    [Fact]
    public static void InvariantIndex_ColumnOutOfBounds_Throws()
    {
        var a = Make2D(6, 4);
        Assert.Throws<IndexOutOfRangeException>(() => SumColumn(a, 4));
    }

    [Fact]
    public static void InvariantIndex_EmptyLoop_DoesNotThrow()
    {
        var a = Make2D(4, 6);
        Assert.Equal(0, SumRow(a, 100, 0));
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void InvariantIndex_NonZeroLowerBound()
    {
        var a = Array.CreateInstance(typeof(int), new int[] { 3, 4 }, new int[] { 10, 0 });
        for (int j = 0; j < 4; j++)
            a.SetValue(j + 1, 11, j);

        Assert.Equal(10, SumRowBounded(a, 11));
        Assert.Throws<IndexOutOfRangeException>(() => SumRowBounded(a, 0));
    }

    // ======================================================================
    // Bounded MD array (non-zero lower bounds): Array.CreateInstance with
    // explicit lower bounds. The morph form subtracts MDARR_LOWER_BOUND
    // (read at runtime), so cloning must remain sound even when the lower
    // bound isn't zero.
    // ======================================================================

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DBounded(Array a)
    {
        int[,] md = (int[,])a;

        // Iterate dim 0 from 0 to GetLength(0)-1, accessing a[i, 0]. Note:
        // for a bounded MD array, valid indices are
        // [GetLowerBound(d), GetUpperBound(d)], NOT [0, GetLength(d)).
        // The bounds checks (after morph) subtract the lower bound, so
        // accessing at `i` with i < GetLength(d) (when lower bound != 0)
        // throws IOORE for the first iteration if lower bound > 0.
        int sum = 0;
        for (int i = 0; i < md.GetLength(0); i++)
            sum += md[i, 0];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumCrossArrayBoundedRange(Array bounds, int[,] data)
    {
        int[,] source = (int[,])bounds;

        int sum = 0;
        for (int i = source.GetLowerBound(0); i < source.GetUpperBound(0); i++)
            sum += data[i, 0];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumSzArrayBoundedRange(Array bounds, int[] data)
    {
        int[,] source = (int[,])bounds;

        int sum = 0;
        for (int i = source.GetLowerBound(0); i < source.GetUpperBound(0); i++)
            sum += data[i];
        return sum;
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void Bounded_NonZeroLowerBound_Throws()
    {
        var a = Array.CreateInstance(typeof(int), new int[] { 4, 4 }, new int[] { 10, 10 });
        // Indexing at 0 below the [10, 10] lower bound must throw, whether or
        // not cloning fires.
        Assert.Throws<IndexOutOfRangeException>(() => Sum2DBounded(a));
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void CrossArrayBoundedRange_NonZeroLowerBound_Throws()
    {
        var sourceBounds = Array.CreateInstance(typeof(int), new int[] { 4, 4 }, new int[] { 10, 10 });
        var data         = Make2D(4, 1);
        Assert.Throws<IndexOutOfRangeException>(() => SumCrossArrayBoundedRange(sourceBounds, data));
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void SzArrayBoundedRange_NonZeroLowerBound_Throws()
    {
        var sourceBounds = Array.CreateInstance(typeof(int), new int[] { 4, 4 }, new int[] { 10, 10 });
        var data         = new int[4];
        Assert.Throws<IndexOutOfRangeException>(() => SumSzArrayBoundedRange(sourceBounds, data));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DOwnBoundedRange(int[,] a)
    {
        int sum = 0;
        for (int i = a.GetLowerBound(0); i < a.GetUpperBound(0); i++)
            for (int j = a.GetLowerBound(1); j < a.GetUpperBound(1); j++)
                sum += a[i, j] * (i - 9) * (j - 19);
        return sum;
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void Bounded_NonZeroLowerBound_OwnRange_ReadsCorrectElements()
    {
        var a = (int[,])Array.CreateInstance(typeof(int), new int[] { 3, 4 }, new int[] { 10, 20 });
        int expected = 0;
        for (int i = 10; i < 13; i++)
            for (int j = 20; j < 24; j++)
            {
                a[i, j] = (i * 100) + j;
                if ((i < 12) && (j < 23))
                    expected += a[i, j] * (i - 9) * (j - 19);
            }

        Assert.Equal(expected, Sum2DOwnBoundedRange(a));
    }

    static int[,] MakeBounded2D(int len0, int len1, int lb0, int lb1)
    {
        var a = (int[,])Array.CreateInstance(typeof(int), new int[] { len0, len1 }, new int[] { lb0, lb1 });
        for (int i = 0; i < len0; i++)
            for (int j = 0; j < len1; j++)
                a[lb0 + i, lb1 + j] = (i * 100) + j + 1;
        return a;
    }

    [Theory]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    [InlineData(10, 20)]
    [InlineData(-3, -5)]
    public static void BoundedLE_OwnRange_ReadsCorrectElements(int lb0, int lb1)
    {
        var a        = MakeBounded2D(3, 4, lb0, lb1);
        int expected = 0;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 4; j++)
                expected += (i * 100) + j + 1;

        Assert.Equal(expected, Sum2DGetUpperBoundLE(a));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum1DGetUpperBoundLEStride2(int[,] a)
    {
        int sum = 0;
        for (int i = a.GetLowerBound(0); i <= a.GetUpperBound(0); i += 2)
            sum += a[i, a.GetLowerBound(1)];
        return sum;
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void BoundedLE_UpperBoundIsMaxValue_Throws()
    {
        // The IV wraps past int.MaxValue instead of exiting; the next access must throw.
        var a = MakeBounded2D(1, 2, int.MaxValue, 0);
        Assert.Throws<IndexOutOfRangeException>(() => Sum2DGetUpperBoundLE(a));
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void BoundedLEStride2_IVOverflow_Throws()
    {
        var a = MakeBounded2D(2, 1, int.MaxValue - 1, 0);
        Assert.Throws<IndexOutOfRangeException>(() => Sum1DGetUpperBoundLEStride2(a));
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void BoundedLEStride2_ReadsCorrectElements()
    {
        var a = MakeBounded2D(5, 1, 10, 20);
        Assert.Equal(1 + 201 + 401, Sum1DGetUpperBoundLEStride2(a));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum1DNotEqualLength(int[,] a)
    {
        int sum = 0;
        for (int i = 0; i != a.GetLength(0); i++)
            sum += a[i, 0];
        return sum;
    }

    [Fact]
    public static void NotEqualLength_ReadsCorrectElements()
    {
        var a = Make2D(5, 3);
        int expected = 0;
        for (int i = 0; i < 5; i++)
            expected += a[i, 0];
        Assert.Equal(expected, Sum1DNotEqualLength(a));
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void NotEqualLength_NonZeroLowerBound_Throws()
    {
        var a = MakeBounded2D(5, 3, 10, 20);
        Assert.Throws<IndexOutOfRangeException>(() => Sum1DNotEqualLength(a));
    }

    [Fact]
    public static void NullArray_ZeroTrip_DoesNotThrow()
    {
        Assert.Equal(0, Sum2DUserLimit(null!, 0, 0));
    }

    // ======================================================================
    // Index shapes other than a plain IV per dimension.
    // ======================================================================

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int Sum2DOffsetIndex(int[,] a, int limit0)
    {
        int sum = 0;
        for (int i = 0; i < limit0; i++)
            for (int j = 0; j < a.GetLength(1); j++)
                sum += a[i + 1, j];
        return sum;
    }

    [Fact]
    public static void OffsetIndex_InBounds()
    {
        var a = Make2D(4, 3);
        Assert.Equal(Sum2DSlow(a, 4, 3) - Sum2DSlow(a, 1, 3), Sum2DOffsetIndex(a, 3));
    }

    [Fact]
    public static void OffsetIndex_LastRowPlusOne_Throws()
    {
        var a = Make2D(4, 3);
        Assert.Throws<IndexOutOfRangeException>(() => Sum2DOffsetIndex(a, 4));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumDiagonal(int[,] a)
    {
        int sum = 0;
        for (int i = 0; i < a.GetLength(0); i++)
            sum += a[i, i];
        return sum;
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(2, 3)]
    public static void Diagonal_InBounds(int rows, int cols)
    {
        var a    = Make2D(rows, cols);
        int want = 0;
        for (int i = 0; i < rows; i++)
            want += (i * cols) + i;
        Assert.Equal(want, SumDiagonal(a));
    }

    [Fact]
    public static void Diagonal_MoreRowsThanCols_Throws()
    {
        var a = Make2D(3, 2);
        Assert.Throws<IndexOutOfRangeException>(() => SumDiagonal(a));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumDim0ByDim1Length(int[,] a)
    {
        int sum = 0;
        for (int i = 0; i < a.GetLength(1); i++)
            sum += a[i, 0];
        return sum;
    }

    [Theory]
    [InlineData(4, 3)]
    [InlineData(3, 3)]
    public static void Dim0ByDim1Length_InBounds(int rows, int cols)
    {
        var a = Make2D(rows, cols);
        int want = 0;
        for (int i = 0; i < cols; i++)
            want += i * cols;
        Assert.Equal(want, SumDim0ByDim1Length(a));
    }

    [Fact]
    public static void Dim0ByDim1Length_MoreColsThanRows_Throws()
    {
        var a = Make2D(3, 4);
        Assert.Throws<IndexOutOfRangeException>(() => SumDim0ByDim1Length(a));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumDim0ByDim1BoundedRange(int[,] a)
    {
        int sum = 0;
        for (int i = a.GetLowerBound(1); i <= a.GetUpperBound(1); i++)
            sum += a[i, a.GetLowerBound(1)];
        return sum;
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void Dim0ByDim1BoundedRange_SameLowerBounds_InBounds()
    {
        var a = MakeBounded2D(4, 3, 5, 5);
        Assert.Equal(1 + 101 + 201, SumDim0ByDim1BoundedRange(a));
    }

    [Theory]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    [InlineData(4, 3, 10, 5)]  // dim 1's range is below dim 0's lower bound
    [InlineData(3, 4, 5, 5)]   // dim 1 is longer than dim 0
    public static void Dim0ByDim1BoundedRange_Throws(int len0, int len1, int lb0, int lb1)
    {
        var a = MakeBounded2D(len0, len1, lb0, lb1);
        Assert.Throws<IndexOutOfRangeException>(() => SumDim0ByDim1BoundedRange(a));
    }

    // ======================================================================
    // Other loop shapes.
    // ======================================================================

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumArrayReassignedInLoop(int[,] a, int[,] b, int switchAt)
    {
        int n   = a.GetLength(0);
        int sum = 0;
        for (int i = 0; i < n; i++)
        {
            if (i == switchAt)
                a = b;
            sum += a[i, 0];
        }
        return sum;
    }

    [Fact]
    public static void ArrayReassignedInLoop_SameShape()
    {
        var a = Make2D(5, 2);
        var b = Make2D(5, 2);
        b[3, 0] = 1000;
        b[4, 0] = 2000;
        Assert.Equal(0 + 2 + 4 + 1000 + 2000, SumArrayReassignedInLoop(a, b, 3));
    }

    [Fact]
    public static void ArrayReassignedInLoop_Smaller_Throws()
    {
        var a = Make2D(5, 2);
        var b = Make2D(3, 2);
        Assert.Throws<IndexOutOfRangeException>(() => SumArrayReassignedInLoop(a, b, 2));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static void Fill2DBoundedRange(int[,] a)
    {
        for (int i = a.GetLowerBound(0); i <= a.GetUpperBound(0); i++)
            for (int j = a.GetLowerBound(1); j <= a.GetUpperBound(1); j++)
                a[i, j] = (i * 1000) + j;
    }

    static void CheckStore_BoundedRange_WritesEveryElement(int lb0, int lb1)
    {
        var a = (int[,])Array.CreateInstance(typeof(int), new int[] { 3, 4 }, new int[] { lb0, lb1 });
        Fill2DBoundedRange(a);
        for (int i = lb0; i < lb0 + 3; i++)
            for (int j = lb1; j < lb1 + 4; j++)
                Assert.Equal((i * 1000) + j, a[i, j]);
    }

    [Fact]
    public static void Store_BoundedRange_WritesEveryElement_ZeroLowerBounds()
    {
        CheckStore_BoundedRange_WritesEveryElement(0, 0);
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void Store_BoundedRange_WritesEveryElement_NonZeroLowerBounds()
    {
        CheckStore_BoundedRange_WritesEveryElement(10, -20);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(5, 0)]
    public static void EmptyDimension_DimLimits_ReturnsZero(int rows, int cols)
    {
        Assert.Equal(0, Sum2DDimLimits(new int[rows, cols]));
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void EmptyDimension_BoundedRange_ReturnsZero()
    {
        Assert.Equal(0, Sum2DGetUpperBoundLE(MakeBounded2D(0, 4, 10, 20)));
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void EmptyDimension_MinValueLowerBound_Throws()
    {
        // GetUpperBound wraps to int.MaxValue, so the loop runs and the first access must throw.
        var a = MakeBounded2D(0, 4, int.MinValue, 0);
        Assert.Equal(int.MaxValue, a.GetUpperBound(0));
        Assert.Throws<IndexOutOfRangeException>(() => Sum2DGetUpperBoundLE(a));
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void EmptyDimension_MinValueLowerBound_LT_Throws()
    {
        var a = MakeBounded2D(0, 1, int.MinValue, 0);
        Assert.Throws<IndexOutOfRangeException>(() => Sum1DOfDim0_GetUpperBound(a));
    }

    // ======================================================================
    // The array local is reassigned outside the loop, after the init or the
    // zero-trip test that the cloning proof relies on.
    // ======================================================================

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumReassignedAfterLowerBound(int[,] a, int[,] b)
    {
        int i = a.GetLowerBound(0);
        a = b;
        int sum = 0;
        for (; i <= a.GetUpperBound(0); i++)
            sum += a[i, 0];
        return sum;
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void ReassignedAfterLowerBound_Throws()
    {
        var a = MakeBounded2D(2, 1, 0, 0);
        var b = MakeBounded2D(2, 1, 10, 0);
        Assert.Throws<IndexOutOfRangeException>(() => SumReassignedAfterLowerBound(a, b));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumReassignedAfterZeroTripTest(int[,] a, int[,] b, int i)
    {
        int sum = 0;
        if (i < a.GetLength(0))
        {
            a = b;
            do
            {
                sum += a[i, 0];
                i++;
            } while (i < a.GetLength(0));
        }
        return sum;
    }

    [Fact]
    public static void ReassignedAfterZeroTripTest_Throws()
    {
        Assert.Throws<IndexOutOfRangeException>(() => SumReassignedAfterZeroTripTest(new int[10, 1], new int[2, 1], 5));
    }

    // ======================================================================
    // Unsigned loop tests and negative limit offsets.
    // ======================================================================

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumUnsignedBoundedRange(int[,] a)
    {
        int sum = 0;
        for (int i = a.GetLowerBound(0); (uint)i <= (uint)a.GetUpperBound(0); i++)
            sum += a[i, 0];
        return sum;
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/69919", typeof(PlatformDetection), nameof(PlatformDetection.IsNonZeroLowerBoundArrayNotSupported))]
    public static void UnsignedBoundedRange_NegativeBounds_Throws()
    {
        Assert.Throws<IndexOutOfRangeException>(() => SumUnsignedBoundedRange(MakeBounded2D(3, 1, -3, 0)));
    }

    [Fact]
    public static void UnsignedBoundedRange_Empty_Throws()
    {
        Assert.Throws<IndexOutOfRangeException>(() => SumUnsignedBoundedRange(new int[0, 4]));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumUnsignedLengthMinus1(int[,] a)
    {
        int sum = 0;
        for (uint i = 0; i < (uint)(a.GetLength(0) - 1); i++)
            sum += a[(int)i, 0];
        return sum;
    }

    [Fact]
    public static void UnsignedLengthMinus1_Empty_Throws()
    {
        Assert.Throws<IndexOutOfRangeException>(() => SumUnsignedLengthMinus1(new int[0, 4]));
    }

    [Fact]
    public static void UnsignedLengthMinus1_InBounds()
    {
        var a = Make2D(4, 2);
        Assert.Equal(0 + 2 + 4, SumUnsignedLengthMinus1(a));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static int SumDecreasingToLengthMinus5(int[,] a)
    {
        int sum = 0;
        for (int i = a.GetLength(0) - 1; i > a.GetLength(0) - 5; i--)
            sum += a[i, 0];
        return sum;
    }

    [Fact]
    public static void DecreasingToNegativeLimit_Throws()
    {
        Assert.Throws<IndexOutOfRangeException>(() => SumDecreasingToLengthMinus5(Make2D(2, 1)));
    }

    [Fact]
    public static void DecreasingToLengthMinus5_InBounds()
    {
        var a = Make2D(6, 1);
        Assert.Equal(5 + 4 + 3 + 2, SumDecreasingToLengthMinus5(a));
    }

    // ======================================================================
    // A null limit array must throw after the first iteration's side effects.
    // ======================================================================

    static int s_seen;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static void DoWhileNullLimit(int[,] data, int[,] bounds)
    {
        int i = 0;
        do
        {
            s_seen += data[i, 0];
            i++;
        } while (i < bounds.GetLength(0));
    }

    [Fact]
    public static void DoWhileNullLimit_ThrowsAfterFirstIteration()
    {
        s_seen = 0;
        Assert.Throws<NullReferenceException>(() => DoWhileNullLimit(new int[,] { { 1 } }, null!));
        Assert.Equal(1, s_seen);
    }
}
