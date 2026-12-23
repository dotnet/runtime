// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using TestLibrary;
using Xunit;

public static class TlsFieldTest
{
    private unsafe delegate int* GetAddress();

    public static bool IsSupportedRuntime => PlatformDetection.IsCoreCLR &&
        RuntimeInformation.ProcessArchitecture is Architecture.X86 or Architecture.X64 or Architecture.Arm64;

    [Theory]
    [InlineData("X86", Machine.I386, PEMagic.PE32)]
    [InlineData("X64", Machine.Amd64, PEMagic.PE32Plus)]
    [InlineData("Arm64", Machine.Arm64, PEMagic.PE32Plus)]
    public static void FixtureHasExpectedArchitecture(string architecture, Machine machine, PEMagic magic)
    {
        string name = $"TlsFieldLibrary{architecture}";
        using FileStream stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, name + ".dll"));
        using PEReader reader = new PEReader(stream);
        Assert.Equal(machine, reader.PEHeaders.CoffHeader.Machine);
        Assert.Equal(magic, reader.PEHeaders.PEHeader.Magic);
        Assert.NotEqual(0, reader.PEHeaders.PEHeader.ThreadLocalStorageTableDirectory.RelativeVirtualAddress);
        Assert.NotEqual(0, reader.PEHeaders.PEHeader.ThreadLocalStorageTableDirectory.Size);
        MetadataReader metadata = reader.GetMetadataReader();
        Assert.Equal(name, metadata.GetString(metadata.GetAssemblyDefinition().Name));
    }

    [ConditionalFact(nameof(IsSupportedRuntime))]
    [PlatformSpecific(TestPlatforms.Windows)]
    public static unsafe void ReadWriteAcrossMultipleThreads()
    {
        const int ThreadCount = 4;
        Thread[] threads = new Thread[ThreadCount * 2];
        ExceptionDispatchInfo[] exceptions = new ExceptionDispatchInfo[threads.Length];
        using Barrier loadBarrier = new Barrier(ThreadCount + 1);
        using Barrier firstWaveAccessBarrier = new Barrier(ThreadCount);
        using Barrier secondWaveAccessBarrier = new Barrier(ThreadCount);
        Func<int> read = null;
        Action<int> write = null;
        GetAddress getAddress = null;

        for (int i = 0; i < ThreadCount; i++)
        {
            int threadIndex = i;
            threads[i] = new Thread(() =>
            {
                try
                {
                    loadBarrier.SignalAndWait();
                    loadBarrier.SignalAndWait();
                    RunTest(threadIndex, 0);
                }
                catch (Exception ex)
                {
                    exceptions[threadIndex] = ExceptionDispatchInfo.Capture(ex);
                }
                finally
                {
                    loadBarrier.RemoveParticipant();
                    firstWaveAccessBarrier.RemoveParticipant();
                }
            });
            threads[i].Start();
        }

        loadBarrier.SignalAndWait();

        ExceptionDispatchInfo loadException = null;
        try
        {
            string name = $"TlsFieldLibrary{RuntimeInformation.ProcessArchitecture}";
            Assembly assembly = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, name + ".dll"));
            Assert.Equal(name, assembly.GetName().Name);
            Type type = assembly.GetType("TlsField", throwOnError: true);
            read = type.GetMethod("Read").CreateDelegate<Func<int>>();
            write = type.GetMethod("Write").CreateDelegate<Action<int>>();
            getAddress = type.GetMethod("GetAddress").CreateDelegate<GetAddress>();
        }
        catch (Exception ex)
        {
            loadException = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            loadBarrier.SignalAndWait();
        }

        if (loadException is null)
        {
            for (int i = 0; i < ThreadCount; i++)
            {
                int threadIndex = i;
                int exceptionIndex = ThreadCount + i;
                threads[exceptionIndex] = new Thread(() =>
                {
                    try
                    {
                        RunTest(threadIndex, 1);
                    }
                    catch (Exception ex)
                    {
                        exceptions[exceptionIndex] = ExceptionDispatchInfo.Capture(ex);
                    }
                    finally
                    {
                        secondWaveAccessBarrier.RemoveParticipant();
                    }
                });
                threads[exceptionIndex].Start();
            }
        }

        foreach (Thread thread in threads)
        {
            thread?.Join();
        }

        loadException?.Throw();

        foreach (ExceptionDispatchInfo exception in exceptions)
        {
            exception?.Throw();
        }

        void RunTest(int threadIndex, int wave)
        {
            Barrier accessBarrier = wave == 0 ? firstWaveAccessBarrier : secondWaveAccessBarrier;
            Assert.Equal(42, read());

            int firstValue = 123 + (wave * ThreadCount) + threadIndex;
            int secondValue = 456 + (wave * ThreadCount) + threadIndex;
            int thirdValue = 789 + (wave * ThreadCount) + threadIndex;

            write(firstValue);
            accessBarrier.SignalAndWait();
            Assert.Equal(firstValue, read());

            int* address = getAddress();
            Assert.Equal(firstValue, *address);

            *address = secondValue;
            accessBarrier.SignalAndWait();
            Assert.Equal(secondValue, read());

            write(thirdValue);
            accessBarrier.SignalAndWait();
            Assert.Equal(thirdValue, *address);
        }
    }
}
