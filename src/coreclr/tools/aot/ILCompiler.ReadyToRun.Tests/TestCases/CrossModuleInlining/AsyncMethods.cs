// Test: Cross-module inlining behavior for async methods
// Validates that TestAsyncInline is not cross-module inlined while a sync
// method from the same library remains cross-module inlineable.
using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

public static class AsyncMethods
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<int> TestAsyncInline()
    {
        return await AsyncInlineableLib.GetValueAsync();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<string> TestAsyncStringInline()
    {
        return await AsyncInlineableLib.GetStringAsync();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int TestSyncFromAsyncLib()
    {
        return AsyncInlineableLib.GetValueSync();
    }
}
