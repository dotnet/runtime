// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Runtime.Versioning;

namespace System.Threading.Tasks
{
    /// <summary>Provides a set of static methods for configuring <see cref="Task"/>-related behaviors on asynchronous enumerables and disposables.</summary>
    public static partial class TaskAsyncEnumerableExtensions
    {
        /// <summary>
        /// Converts an <see cref="IAsyncEnumerable{T}"/> instance into an <see cref="IEnumerable{T}"/> that enumerates elements in a blocking manner.
        /// </summary>
        /// <typeparam name="T">The type of the objects being iterated.</typeparam>
        /// <param name="source">The source enumerable being iterated.</param>
        /// <param name="cancellationToken">The <see cref="CancellationToken"/> to use.</param>
        /// <returns>An <see cref="IEnumerable{T}"/> instance that enumerates the source <see cref="IAsyncEnumerable{T}"/> in a blocking manner.</returns>
        /// <remarks>
        /// The underlying <see cref="IAsyncEnumerable{T}"/> is not accessed until the first call to
        /// <see cref="System.Collections.IEnumerator.MoveNext"/>, which calls the source's
        /// <see cref="IAsyncEnumerator{T}.MoveNextAsync"/> at most once per advance.
        ///
        /// On single-threaded runtimes, advancing and disposing the enumerator must complete synchronously;
        /// otherwise, the corresponding call throws <see cref="PlatformNotSupportedException"/>.
        /// A pending operation may finish after the exception is thrown. If an advance is pending,
        /// the adapter waits asynchronously for it to finish before attempting to dispose the source enumerator.
        /// </remarks>
        [UnsupportedOSPlatform("browser")]
        public static IEnumerable<T> ToBlockingEnumerable<T>(this IAsyncEnumerable<T> source, CancellationToken cancellationToken = default) =>
            ToBlockingEnumerableCore(source, cancellationToken);
    }
}
