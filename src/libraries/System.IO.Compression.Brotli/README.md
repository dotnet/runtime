# System.IO.Compression.Brotli
Contains the source and tests of assembly System.IO.Compression.Brotli, which includes types used to compress and decompress stream and streamless data using the Brotli algorithm.

## Contribution Bar
- [x] [We consider new features, new APIs and performance changes](../../libraries/README.md#primary-bar)
- [x] [We consider PRs that target this library for new source code analyzers](../../libraries/README.md#secondary-bars)

See the [Help Wanted](https://github.com/dotnet/runtime/issues?q=is%3Aopen+is%3Aissue+label%3Aarea-System.IO.Compression+label%3A%22help+wanted%22) issues. We don't have a specific label for Brotli issues so you will need to read through the list and see if something is available.

## Deployment
`System.IO.Compression.Brotli` is included in the shared framework since .NET Core 2.1 and .NET standard 2.1.

## Opt-in parallel compression
The `System.IO.Compression.Brotli.EnableParallelCompression` AppContext switch is off by default. Set it at startup. Parallel encoding requires quality 11, window 22, native Brotli with stream-offset support, and a 64-bit runtime with at least two processors. Browser and WASI are excluded.

- `BrotliStream` can start in parallel on a first nonempty synchronous write of at least 8 MiB, with no preceding flush. Batches are at most 32 MiB, with two chunks below 16 MiB and four otherwise. There is no total input cap. A nonempty write that does not take the parallel path switches the rest of the stream to serial encoding.
- `BrotliEncoder.TryCompress` can use parallel encoding for 16–128 MiB of input with a nonempty destination that does not overlap the input. It falls back to serial encoding if parallel encoding is unavailable or the output does not fit. `GetMaxCompressedLength` is unchanged.

One operation at a time per process uses up to four workers, including the caller. Chunks are written in order as one Brotli stream. Chunk boundaries do not depend on worker count, but parallel output can be larger than serial output.

## See also
 - [`System.IO.Compression`](../System.IO.Compression#readme)
