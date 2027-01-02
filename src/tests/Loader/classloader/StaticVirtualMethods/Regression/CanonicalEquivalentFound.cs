// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;

namespace CanonicalEquivalentFound
{
    // Tests the canonicalEquivalentFound code path in TryResolveConstraintMethodApprox.
    // When a generic class implements IFoo<T> (which canonicalizes to IFoo<__Canon>),
    // calling through shared generic code with different concrete type arguments exercises
    // the canonical handling where the compiler must determine whether to resolve statically
    // or defer to a runtime lookup.

    interface IProcessor<T>
    {
        static abstract string Process();
    }

    // This class implements IProcessor<T> (becomes IProcessor<__Canon> in shared code)
    // which is the canonical equivalent of IProcessor<string>.
    class GenericProcessor<T> : IProcessor<T>
    {
        public static string Process() => typeof(T).Name;
    }

    struct GenericStructProcessor<T> : IProcessor<T>
    {
        public static string Process() => typeof(T).Name;
    }

    // Non-generic class implementing a specific instantiation
    class StringProcessor : IProcessor<string>
    {
        public static string Process() => "ExplicitString";
    }

    // Generic class implementing a fixed interface instantiation (not its own T)
    class MismatchProcessor<T> : IProcessor<string>
    {
        public static string Process() => $"Mismatch<{typeof(T).Name}>";
    }

    interface IProducer<out T>
    {
        static virtual Type Produce() => typeof(T);
    }

    interface IConsumer<in T>
    {
        static virtual Type Consume() => typeof(T);
    }

    class ArrayProcessor<T> : IProducer<T[]>, IProducer<List<string>>, IConsumer<T[]>, IConsumer<Array>
    {
        static Type IProducer<T[]>.Produce() => typeof(T[]);
        static Type IConsumer<T[]>.Consume() => typeof(T[]);
    }

    public class Tests
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Type Produce<T>() where T : IProducer<IEnumerable<string>> => T.Produce();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Type Consume<T>() where T : IConsumer<string[]> => T.Consume();

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CheckArrayVariance<T>(Type producer, Type consumer)
        {
            // Whether the T[] implementation applies depends on the exact element type.
            Assert.Equal(producer, Produce<ArrayProcessor<T>>());
            Assert.Equal(consumer, Consume<ArrayProcessor<T>>());
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static string CallProcess<TImpl, T>() where TImpl : IProcessor<T>
            => TImpl.Process();

        [Fact]
        public static void TestEntryPoint()
        {
            CheckArrayVariance<string>(typeof(string[]), typeof(string[]));
            CheckArrayVariance<object>(typeof(List<string>), typeof(object[]));
            CheckArrayVariance<Uri>(typeof(List<string>), typeof(Array));

            // Generic class through shared generic constrained call with different type args.
            // Each call uses the same shared code but different concrete types.
            Assert.Equal("Int32", CallProcess<GenericProcessor<int>, int>());
            Assert.Equal("String", CallProcess<GenericProcessor<string>, string>());
            Assert.Equal("Object", CallProcess<GenericProcessor<object>, object>());

            // Generic struct through same path
            Assert.Equal("Int32", CallProcess<GenericStructProcessor<int>, int>());
            Assert.Equal("String", CallProcess<GenericStructProcessor<string>, string>());

            // Non-generic class implementing specific instantiation
            Assert.Equal("ExplicitString", CallProcess<StringProcessor, string>());

            // Generic class implementing a fixed interface instantiation
            Assert.Equal("Mismatch<Int32>", CallProcess<MismatchProcessor<int>, string>());
            Assert.Equal("Mismatch<Object>", CallProcess<MismatchProcessor<object>, string>());
        }
    }
}
