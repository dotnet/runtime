// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;

namespace System.Threading.Tasks;

public static partial class TaskAsyncEnumerableExtensions
{
    [UnsupportedOSPlatform("browser")]
    private static IEnumerable<T> ToBlockingEnumerableCore<T>(IAsyncEnumerable<T> source, CancellationToken cancellationToken)
    {
        IAsyncEnumerator<T> enumerator = source.GetAsyncEnumerator(cancellationToken);
        bool disposeOnExit = true;

        try
        {
            while (true)
            {
#pragma warning disable CA2012 // Use ValueTasks correctly
                ValueTask<bool> moveNextTask = enumerator.MoveNextAsync();
#pragma warning restore CA2012

                if (!moveNextTask.IsCompleted)
                {
                    // Disposal must wait for the in-flight MoveNextAsync to finish.
                    disposeOnExit = false;
                    _ = ObserveAsync(DisposeAfterMoveNextAsync(enumerator, moveNextTask.AsTask()));
                    RuntimeFeature.ThrowIfBlockingIsNotSupported();
                }

                if (!moveNextTask.Result)
                {
                    yield break;
                }

                yield return enumerator.Current;
            }
        }
        finally
        {
            if (disposeOnExit)
            {
                ValueTask disposeTask = enumerator.DisposeAsync();
                if (!disposeTask.IsCompleted)
                {
                    _ = ObserveAsync(disposeTask.AsTask());
                    RuntimeFeature.ThrowIfBlockingIsNotSupported();
                }

                disposeTask.GetAwaiter().GetResult();
            }
        }

        static async Task DisposeAfterMoveNextAsync(IAsyncEnumerator<T> enumerator, Task moveNextTask)
        {
            await moveNextTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }

        // The synchronous caller gets a PlatformNotSupportedException; observe any later failure.
        static async Task ObserveAsync(Task task) =>
            await task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
