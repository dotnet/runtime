// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Threading;
using Microsoft.DotNet.RemoteExecutor;
using Xunit;

namespace System.Buffers.ArrayPool.Tests
{
    public class CollectionTests : ArrayPoolTest
    {
        [OuterLoop("This is a long running test (over 2 minutes)")]
        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void BuffersAreCollectedWhenStale()
        {
            RemoteInvokeWithTrimming(() =>
            {
                const int BufferCount = 8;
                const int BufferSize = 1025;

                List<int[]> rentedBuffers = new List<int[]>();

                // Rent and return a set of buffers
                for (int i = 0; i < BufferCount; i++)
                {
                    rentedBuffers.Add(ArrayPool<int>.Shared.Rent(BufferSize));
                }
                for (int i = 0; i < BufferCount; i++)
                {
                    ArrayPool<int>.Shared.Return(rentedBuffers[i]);
                }

                // Rent what we returned and ensure they are the same
                for (int i = 0; i < BufferCount; i++)
                {
                    var buffer = ArrayPool<int>.Shared.Rent(BufferSize);
                    Assert.Contains(rentedBuffers, item => ReferenceEquals(item, buffer));
                }
                for (int i = 0; i < BufferCount; i++)
                {
                    ArrayPool<int>.Shared.Return(rentedBuffers[i]);
                }

                // Trigger a few Gen2 GCs to make sure the pool has appropriately time stamped buffers.
                for (int i = 0; i < 2; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                // Now wait a little over a minute and force a GC to get some buffers returned
                Console.WriteLine("Waiting a minute for buffers to go stale...");
                Thread.Sleep(61 * 1000);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                bool foundNewBuffer = false;
                for (int i = 0; i < BufferCount; i++)
                {
                    var buffer = ArrayPool<int>.Shared.Rent(BufferSize);
                    if (!rentedBuffers.Any(item => ReferenceEquals(item, buffer)))
                    {
                        foundNewBuffer = true;
                    }
                }

                Assert.True(foundNewBuffer);
            }, 3 * 60 * 1000); // This test has to wait for the buffers to go stale (give it three minutes)
        }

        private static bool IsStressModeEnabledAndRemoteExecutorSupported => TestEnvironment.IsStressModeEnabled && RemoteExecutor.IsSupported;

        private MethodInfo? PressureMethod =>
            Type.GetType("System.Buffers.Utilities, System.Private.CoreLib", throwOnError: true)
                .GetMethod("GetMemoryPressure", BindingFlags.Static | BindingFlags.NonPublic, Type.EmptyTypes);

        // ThreadLocalIsCollectedUnderHighPressure only runs under DOTNET_TEST_STRESS=1, so without
        // this, the private API it reflects on could change without anyone noticing.
        [Fact]
        public void MemoryPressureHelperIsAvailable()
        {
            Assert.NotNull(PressureMethod);
        }

        // This test can cause problems for other tests run in parallel (from other assemblies) as
        // it pushes the physical memory usage above 80% temporarily.
        [ConditionalFact(typeof(CollectionTests), nameof(IsStressModeEnabledAndRemoteExecutorSupported))]
        public unsafe void ThreadLocalIsCollectedUnderHighPressure()
        {
            RemoteInvokeWithTrimming(() =>
            {
                // Create our buffer, return it, re-rent it and ensure we have the same one
                const int BufferSize = 4097;
                byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
                ArrayPool<byte>.Shared.Return(buffer);
                Assert.Same(buffer, ArrayPool<byte>.Shared.Rent(BufferSize));

                // Return it and put memory pressure on to get it cleared
                ArrayPool<byte>.Shared.Return(buffer);

                const int AllocSize = 1024 * 1024 * 64;
                int PageSize = Environment.SystemPageSize;

                MethodInfo pressureMethod = PressureMethod;
                object highPressure = Enum.Parse(pressureMethod.ReturnType, "High");

                do
                {
                    Span<byte> native;
                    // SAFETY: To be audited
                    unsafe
                    {
                        native = new Span<byte>(Marshal.AllocHGlobal(AllocSize).ToPointer(), AllocSize);
                    }

                    // Touch the pages to bring them into physical memory
                    for (int i = 0; i < native.Length; i += PageSize)
                    {
                        native[i] = 0xEF;
                    }

                    GC.Collect(2);
                } while (!highPressure.Equals(pressureMethod.Invoke(null, null)));

                GC.WaitForPendingFinalizers();

                // Should have a new buffer now
                Assert.NotSame(buffer, ArrayPool<byte>.Shared.Rent(BufferSize));
            });
        }

        // This test can cause problems for other tests run in parallel (from other assemblies) as
        // it pushes the physical memory usage above 80% temporarily.
        [OuterLoop("This is a long running test (over 2 minutes)")]
        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public unsafe void ThreadLocalIsCollectedUnderNormalPressure()
        {
            RemoteInvokeWithTrimming(() =>
            {
                // Create our buffer, return it, re-rent it and ensure we have the same one
                const int BufferSize = 4097;
                byte[] buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
                ArrayPool<byte>.Shared.Return(buffer);
                Assert.Same(buffer, ArrayPool<byte>.Shared.Rent(BufferSize));

                // Return it and put memory pressure on to get it cleared
                ArrayPool<byte>.Shared.Return(buffer);

                // Make sure buffer gets time stamped
                for (int i = 0; i < 2; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                // Now wait for enough time to pass and force a GC to get buffers dropped
                Console.WriteLine("Waiting a minute for buffers to go stale...");
                Thread.Sleep(61 * 1000);
                GC.Collect();
                GC.WaitForPendingFinalizers();

                // Should have a new buffer now
                Assert.NotSame(buffer, ArrayPool<byte>.Shared.Rent(BufferSize));
            }, 3 * 60 * 1000); // This test has to wait for the buffers to go stale (give it three minutes)
        }

        private static bool IsPreciseGcSupportedAndRemoteExecutorSupported => PlatformDetection.IsPreciseGcSupported && RemoteExecutor.IsSupported;

        [ConditionalFact(typeof(CollectionTests), nameof(IsPreciseGcSupportedAndRemoteExecutorSupported))]
        public void PollingEventFires()
        {
            RemoteInvokeWithTrimming(() =>
            {
                // The listener callback fires on the finalizer thread (Trim runs from a
                // Gen2GcCallback), so access the flag with Volatile to observe it reliably.
                StrongBox<bool> pollEventFired = new(false);
                float[] buffer = ArrayPool<float>.Shared.Rent(10);

                // Polling doesn't start until the thread locals are created for a pool.
                // Try before the return then after.

                RunWithListener(() =>
                {
                    GC.Collect(2);
                    GC.WaitForPendingFinalizers();
                },
                EventLevel.Informational,
                e =>
                {
                    if (e.EventId == EventIds.BufferTrimPoll)
                        Volatile.Write(ref pollEventFired.Value, true);
                });

                Assert.False(Volatile.Read(ref pollEventFired.Value), "collection isn't hooked up until the first item is returned");
                ArrayPool<float>.Shared.Return(buffer);

                // The poll event is emitted from a Gen2GcCallback finalizer, so a single gen2
                // collection isn't guaranteed to run it. Retry until it fires or we give up.
                RunWithListener(() =>
                {
                    for (int i = 0; i < 10 && !Volatile.Read(ref pollEventFired.Value); i++)
                    {
                        GC.Collect(2);
                        GC.WaitForPendingFinalizers();
                    }
                },
                EventLevel.Informational,
                e =>
                {
                    if (e.EventId == EventIds.BufferTrimPoll)
                        Volatile.Write(ref pollEventFired.Value, true);
                });

                // Polling events should only fire when trimming is enabled
                Assert.True(Volatile.Read(ref pollEventFired.Value));
            });
        }

        private static bool IsCollectibleUnloadAndRemoteExecutorSupported =>
            PlatformDetection.IsPreciseGcSupported &&
            PlatformDetection.IsAssemblyLoadingSupported &&
            RemoteExecutor.IsSupported;

        private interface ICollectiblePoolRunner
        {
            void Run(bool rentAndReturn);
        }

        private sealed class CollectiblePoolRunner<T> : ICollectiblePoolRunner
        {
            public void Run(bool rentAndReturn)
            {
                if (rentAndReturn)
                {
                    T[] buffer = ArrayPool<T>.Shared.Rent(16);
                    ArrayPool<T>.Shared.Return(buffer);
                }
                else
                {
                    ArrayPool<T>.Shared.Return(Array.Empty<T>());
                }
            }
        }

        [ConditionalFact(typeof(CollectionTests), nameof(IsCollectibleUnloadAndRemoteExecutorSupported))]
        public void CollectibleElementType_NotResurrectedByTrimCallbackOnUnload()
        {
            RemoteInvokeWithTrimming(() =>
            {
                byte[] fixturePe = BuildCollectibleFixtureAssembly();

                foreach (bool useStruct in new[] { false, true })
                {
                    foreach (bool rentAndReturn in new[] { false, true })
                    {
                        (WeakReference alcLongWeak, WeakReference typeLongWeak) =
                            ExecuteInCollectibleContext(fixturePe, useStruct, rentAndReturn);

                        // Retry GC and finalizer passes so an overlapping automatic or stress GC
                        // running Gen2GcCallback.Trim() cannot cause a spurious failure, while an
                        // immortal delegate root cycle will still keep both targets alive.
                        for (int attempt = 0; attempt < 10 && (typeLongWeak.IsAlive || alcLongWeak.IsAlive); attempt++)
                        {
                            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                            GC.WaitForPendingFinalizers();
                        }

                        Assert.False(typeLongWeak.IsAlive);
                        Assert.False(alcLongWeak.IsAlive);
                    }
                }
            });
        }

        private static byte[] BuildCollectibleFixtureAssembly()
        {
            var ab = new PersistedAssemblyBuilder(
                new AssemblyName("SharedArrayPoolCollectibleFixture"),
                typeof(object).Assembly);
            ModuleBuilder mb = ab.DefineDynamicModule("SharedArrayPoolCollectibleFixture");

            TypeBuilder classType = mb.DefineType(
                "CollectibleClass",
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class);
            classType.DefineField("Id", typeof(int), FieldAttributes.Public);
            classType.CreateType();

            TypeBuilder structType = mb.DefineType(
                "CollectibleStruct",
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout,
                typeof(ValueType));
            structType.DefineField("A", typeof(int), FieldAttributes.Public);
            structType.DefineField("B", typeof(long), FieldAttributes.Public);
            structType.CreateType();

            using var stream = new MemoryStream();
            ab.Save(stream);
            return stream.ToArray();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (WeakReference AlcLongWeak, WeakReference TypeLongWeak) ExecuteInCollectibleContext(
            byte[] fixturePe,
            bool useStruct,
            bool rentAndReturn)
        {
            var alc = new AssemblyLoadContext($"SharedArrayPoolUnload-{useStruct}-{rentAndReturn}", isCollectible: true);
            try
            {
                using var stream = new MemoryStream(fixturePe);
                Assembly assembly = alc.LoadFromStream(stream);
                Type elementType = assembly.GetType(useStruct ? "CollectibleStruct" : "CollectibleClass", throwOnError: true)!;

                // Use a non-generic interface dispatch to avoid reflection invoker caches affecting GC observations.
                var runner = (ICollectiblePoolRunner)Activator.CreateInstance(
                    typeof(CollectiblePoolRunner<>).MakeGenericType(elementType))!;
                runner.Run(rentAndReturn);

                return (
                    new WeakReference(alc, trackResurrection: true),
                    new WeakReference(elementType, trackResurrection: true));
            }
            finally
            {
                alc.Unload();
            }
        }
    }
}
