using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.NoEmit;
using Perfolizer.Horology;

[assembly: SupportedOSPlatform("windows")]

namespace SoaPrototype
{
    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class SoaAttribute : Attribute;

    internal static class Program
    {
        internal static nint Affinity;
        internal static string Mode = "";

        public static void Main(string[] args)
        {
            if (args.Length < 2 || args[1] is not ("main-aos" or "pr-aos" or "pr-soa1" or "pr-soa2" or "pr-soa3"))
                throw new ArgumentException("Usage: <P-core-mask-hex> main-aos|pr-aos|pr-soa1|pr-soa2|pr-soa3 [BenchmarkDotNet arguments]");

            Affinity = (nint)long.Parse(args[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            Mode = args[1];
            using var process = Process.GetCurrentProcess();
            process.ProcessorAffinity = Affinity;
            VerifyAffinity();
            Console.WriteLine($"Affinity: 0x{Affinity:X}");
            AppContext.SetSwitch("System.Collections.ExperimentalPriorityQueueColumns", Mode == "pr-soa3");

            var config = ManualConfig.Create(DefaultConfig.Instance)
                .WithArtifactsPath(System.IO.Path.Combine("BenchmarkDotNet.Artifacts", Mode))
                .AddJob(Job.ShortRun.WithId(Mode).WithToolchain(InProcessNoEmitToolchain.Default)
                    .WithWarmupCount(3).WithIterationCount(7).WithIterationTime(TimeInterval.FromMilliseconds(100)));
            Type[] benchmarks = Mode switch
            {
                "pr-soa1" => [typeof(ColumnOperations<TicketSoa1>)],
                "pr-soa2" => [typeof(ColumnOperations<TicketSoa2>)],
                "pr-soa3" => [typeof(ColumnOperations<TicketSoa3>), typeof(QueueOperations)],
                _ => [typeof(OrdinaryCode), typeof(ColumnOperations<TicketAos>), typeof(QueueOperations)],
            };
            BenchmarkSwitcher.FromTypes(benchmarks).Run(args[2..], config);
        }

        internal static void VerifyAffinity()
        {
            using var process = Process.GetCurrentProcess();
            if (Affinity == 0 || process.ProcessorAffinity != Affinity)
                throw new InvalidOperationException("The effective processor affinity differs from the requested P-core mask.");
        }
    }

    [MemoryDiagnoser]
    public class OrdinaryCode
    {
        private int[] _source = null!;
        private int[] _target = null!;
        private int[] _probes = null!;
        private int[] _sorted = null!;
        private int[] _equal = null!;
        private List<int> _list = null!;

        [GlobalSetup]
        public void Setup()
        {
            Program.VerifyAffinity();
            _source = Enumerable.Range(0, 32768).ToArray();
            _target = new int[_source.Length];
            _sorted = new int[1024];
            _equal = (int[])_source.Clone();
            _list = new List<int>(1024);
            var random = new Random(123);
            _probes = Enumerable.Range(0, 512).Select(_ => random.Next(_source.Length)).ToArray();
        }

        [Benchmark]
        public int ArrayCopy()
        {
            Array.Copy(_source, _target, _source.Length);
            return _target[^1];
        }

        [Benchmark]
        public int ArrayBinarySearch()
        {
            int result = 0;
            foreach (int key in _probes)
                result += Array.BinarySearch(_source, key);
            return result;
        }

        [Benchmark]
        public int LinqCount() => _source.Count(static value => value > 16384);

        [Benchmark]
        public int SpanCopy()
        {
            _source.AsSpan().CopyTo(_target);
            return _target[^1];
        }
        [Benchmark]
        public int SpanSort()
        {
            for (int i = 0; i < _sorted.Length; i++)
                _sorted[i] = (i * 7919) & (_sorted.Length - 1);
            _sorted.AsSpan().Sort();
            return _sorted[^1];
        }

        [Benchmark]
        public bool SequenceEqual() => _source.AsSpan().SequenceEqual(_equal);

        [Benchmark]
        public int ListAddAndClear()
        {
            for (int i = 0; i < 1024; i++)
                _list.Add(_source[i]);
            int value = _list[^1];
            _list.Clear();
            return value;
        }

        [Benchmark]
        public int RefUpdates()
        {
            int total = 0;
            for (int i = 0; i < 1024; i++)
            {
                ref int value = ref _target[i];
                total += ++value;
            }
            return total;
        }

        [Benchmark]
        public void ArrayClear() => Array.Clear(_target);

    }

    public interface ITicket<T> : IComparable<T> where T : struct, ITicket<T>
    {
        static abstract T Create(int index, decimal cost);
        static abstract Func<T, long> DistanceSelector { get; }
        static abstract Func<T, bool> DistancePredicate { get; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TicketAos : ITicket<TicketAos>
    {
        public long Id;
        public int Station;
        public long Distance;
        public decimal Cost;

        public static TicketAos Create(int index, decimal cost) =>
            new() { Id = index, Station = index & 127, Distance = index, Cost = cost };
        public static Func<TicketAos, long> DistanceSelector => static row => row.Distance;
        public static Func<TicketAos, bool> DistancePredicate => static row => row.Distance > 131072L;
        public readonly int CompareTo(TicketAos other) => Cost.CompareTo(other.Cost);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TicketSoa1 : ITicket<TicketSoa1>
    {
        public long Id;
        public int Station;
        public decimal Cost;
        [Soa] public long Distance;

        public static TicketSoa1 Create(int index, decimal cost) =>
            new() { Id = index, Station = index & 127, Distance = index, Cost = cost };
        public static Func<TicketSoa1, long> DistanceSelector => static row => row.Distance;
        public static Func<TicketSoa1, bool> DistancePredicate => static row => row.Distance > 131072L;
        public readonly int CompareTo(TicketSoa1 other) => Cost.CompareTo(other.Cost);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TicketSoa2 : ITicket<TicketSoa2>
    {
        public long Id;
        public int Station;
        [Soa] public long Distance;
        [Soa] public decimal Cost;

        public static TicketSoa2 Create(int index, decimal cost) =>
            new() { Id = index, Station = index & 127, Distance = index, Cost = cost };
        public static Func<TicketSoa2, long> DistanceSelector => static row => row.Distance;
        public static Func<TicketSoa2, bool> DistancePredicate => static row => row.Distance > 131072L;
        public readonly int CompareTo(TicketSoa2 other) => Cost.CompareTo(other.Cost);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TicketSoa3 : ITicket<TicketSoa3>
    {
        public long Id;
        [Soa] public int Station;
        [Soa] public long Distance;
        [Soa] public decimal Cost;

        public static TicketSoa3 Create(int index, decimal cost) =>
            new() { Id = index, Station = index & 127, Distance = index, Cost = cost };
        public static Func<TicketSoa3, long> DistanceSelector => static row => row.Distance;
        public static Func<TicketSoa3, bool> DistancePredicate => static row => row.Distance > 131072L;
        public readonly int CompareTo(TicketSoa3 other) => Cost.CompareTo(other.Cost);
    }

    [MemoryDiagnoser]
    public class ColumnOperations<T> where T : struct, ITicket<T>
    {
        private T[] _source = null!;
        private T[] _target = null!;
        private T[] _probes = null!;
        private Func<T, long> _distance = null!;
        private Func<T, bool> _isLong = null!;

        [GlobalSetup]
        public void Setup()
        {
            Program.VerifyAffinity();
            const int length = 262144;
            _source = new T[length];
            _target = new T[length];
            _distance = T.DistanceSelector;
            _isLong = T.DistancePredicate;
            for (int i = 0; i < length; i++)
                _source[i] = T.Create(i, 2 * i);

            var random = new Random(123);
            _probes = new T[512];
            for (int i = 0; i < _probes.Length; i++)
            {
                int index = random.Next(length);
                _probes[i] = T.Create(index, 2 * index + (i & 1));
                int expected = (i & 1) == 0 ? index : ~(index + 1);
                if (Array.BinarySearch(_source, _probes[i]) != expected)
                    throw new InvalidOperationException("Unexpected binary search result.");
            }

            MethodInfo? hasSoaLayout = typeof(Array).GetMethod("HasSoaLayout",
                BindingFlags.NonPublic | BindingFlags.Static, null, [typeof(Array)], null);
            bool isSoa = hasSoaLayout?.Invoke(null, [_source]) is true;
            if (isSoa != Program.Mode.StartsWith("pr-soa", StringComparison.Ordinal))
                throw new InvalidOperationException("The array layout differs from the requested benchmark mode.");
        }

        [Benchmark]
        public long LinqSum() => _source.Sum(_distance);

        [Benchmark]
        public int LinqCount() => _source.Count(_isLong);

        [Benchmark]
        public int ArrayBinarySearch()
        {
            int result = 0;
            foreach (T key in _probes)
                result += Array.BinarySearch(_source, key);
            return result;
        }

        [Benchmark]
        public long SpanCopy()
        {
            _source.AsSpan().CopyTo(_target);
            return _distance(_target[^1]);
        }
    }

    [MemoryDiagnoser]
    public class QueueOperations
    {
        private (int Element, int Priority)[] _items = null!;
        private PriorityQueue<int, int> _queue = null!;

        [GlobalSetup]
        public void Setup()
        {
            Program.VerifyAffinity();
            var random = new Random(123);
            _items = new (int, int)[8192];
            for (int i = 0; i < _items.Length; i++)
                _items[i] = (i, random.Next());
            _queue = new PriorityQueue<int, int>(_items.Length);
        }

        [Benchmark]
        public long EnqueueRangeAndDrain()
        {
            _queue.EnqueueRange(_items);
            long result = 0;
            while (_queue.TryDequeue(out _, out int priority))
                result += priority;
            return result;
        }
    }
}
