// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Threading;

namespace Profiler.Tests
{
    // ReJIT is not supported for methods with a collectible lifetime, the runtime must keep using the original IL for them. The
    // methods take part in tiered compilation, so there are different versions of their native code.
    public class RejitCollectible
    {
        private static readonly Guid ProfilerGuid = new("D2A3B0C5-6E0B-4C52-9B53-0F6E2E8B7A41");

        public struct Value { }
        public struct ValueUsedAfterReJIT { }

        // Returns 2 when rejitted by the profiler
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Target() => 1;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int TargetGeneric<T>() => 1;

        // Enough calls for tier 1
        public static int CallTarget()
        {
            int result = Target();
            for (int i = 0; i < 100; i++)
            {
                if (Target() != result)
                    return -1;
            }
            return result;
        }

        public static int CallTargetGeneric<T>()
        {
            int result = TargetGeneric<T>();
            for (int i = 0; i < 100; i++)
            {
                if (TargetGeneric<T>() != result)
                    return -1;
            }
            return result;
        }

        [DllImport("Profiler")]
        private static extern int RequestReJITOfTargets();

        private static Func<int> GetCollectible(Type type, string name) => type.GetMethod(name).CreateDelegate<Func<int>>();

        private static Func<int> GetGeneric(Type typeArgument) =>
            typeof(RejitCollectible).GetMethod(nameof(CallTargetGeneric)).MakeGenericMethod(typeArgument).CreateDelegate<Func<int>>();

        private static void Check(string name, int expected, int actual)
        {
            if (expected != actual)
                throw new Exception($"{name}: expected {expected}, got {actual}");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference RequestReJITAndUnload(bool isFirst)
        {
            var context = new AssemblyLoadContext("rejitcollectible", isCollectible: true);
            Type collectible = context.LoadFromAssemblyPath(Assembly.GetExecutingAssembly().Location).GetType(typeof(RejitCollectible).FullName);

            Func<int> target = GetCollectible(collectible, nameof(CallTarget));
            Func<int> genericOverCollectible = GetGeneric(collectible.GetNestedType(nameof(Value)));
            Check("collectible method before ReJIT", 1, target());
            Check("instantiation over a collectible type before ReJIT", 1, genericOverCollectible());
            Check("not collectible method before ReJIT", isFirst ? 1 : 2, CallTarget());
            Check("not collectible instantiation before ReJIT", isFirst ? 1 : 2, CallTargetGeneric<Value>());

            Check("RequestReJIT", 0, RequestReJITOfTargets());

            for (int i = 0; i < 4; i++)
            {
                Check("collectible method", 1, target());
                Check("instantiation over a collectible type", 1, genericOverCollectible());
                Check("not collectible method", 2, CallTarget());
                Check("not collectible instantiation", 2, CallTargetGeneric<Value>());

                // Let the background thread promote the methods to tier 1
                Thread.Sleep(150);
            }

            Check("new instantiation over a collectible type", 1, GetGeneric(collectible.GetNestedType(nameof(ValueUsedAfterReJIT)))());

            context.Unload();
            return new WeakReference(context, trackResurrection: true);
        }

        private static int RunTest()
        {
            for (int i = 0; i < 3; i++)
            {
                WeakReference context = RequestReJITAndUnload(isFirst: i == 0);
                for (int j = 0; context.IsAlive && j < 100; j++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    Thread.Sleep(10);
                }
                Check("contexts alive", 0, context.IsAlive ? 1 : 0);
            }
            return 100;
        }

        public static int Main(string[] args)
        {
            if (args.Length > 0 && args[0].Equals("RunTest", StringComparison.OrdinalIgnoreCase))
                return RunTest();

            return ProfilerTestRunner.Run(profileePath: Assembly.GetExecutingAssembly().Location,
                                          testName: "ReJITCollectible",
                                          profilerClsid: ProfilerGuid);
        }
    }
}
