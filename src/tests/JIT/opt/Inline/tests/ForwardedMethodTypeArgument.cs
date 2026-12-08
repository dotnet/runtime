// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;

public class ForwardedMethodTypeArgument
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Type Inner<X>() => typeof(X);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Outer<T, U>(bool first) where T : class where U : class
        => first ? Inner<T>() : Inner<U>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Type Mixed<X>(bool array) => array ? typeof(X[]) : typeof(X);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type OuterMixed<T, U>(bool array) => Mixed<U>(array);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type OuterArray<T, U>() => Inner<U[]>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Type Middle<A, B>() => Inner<B>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Swapped<T, U>() => Middle<U, T>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Type Pick<A, B, C>(bool first) => first ? typeof(A) : Inner<C>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Type Repeat<A, B>(bool first) => Pick<B, B, A>(first);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type ThreeLevels<T, U>(bool first) => Repeat<U, T>(first);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Constructed<T, U>() => Middle<U, T[]>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Kept<X>() => typeof(X);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Type MiddleKept<A, B>() => Kept<B>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type NestedKept<T, U>() => MiddleKept<U, T>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Recursive<T, U>(int depth) => depth == 0 ? typeof(U) : Recursive<T, U>(depth - 1);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Type ArrayOfSecond<A, B>() => Inner<B[]>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type NestedArray<T, U>() => ArrayOfSecond<U, T>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Jagged<T, U>(bool wrap) => Mixed<U[]>(wrap);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Rectangular<T, U>() => Inner<U[,]>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type GenericWrapper<T, U>() => Inner<List<U[]>>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Pair<T, U>() => ArrayOfSecond<T, Dictionary<U, T>>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Type Compose<A, B>() => Inner<KeyValuePair<B, List<A[]>>>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Named<T, U>() => Compose<U, T>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Compound<T>() => Inner<Dictionary<string, T[]>>();

    private class PairType<T, U> { }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type CrossModule<T, U>() => ForwardedArgumentBridge.Wrap<PairType<T, U>>();

    private class Owner<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type Forward<U>(bool owner) => owner ? Inner<T>() : Inner<U>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type Both<U>() => Inner<Dictionary<T, U>>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type Swap<U>() => CalleeOwner<U>.Pair<T>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type Nested<U>() => CalleeOwner<U>.Relay<T>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public Type InstanceElement() => Inner<T>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public Type InstanceOwner() => Inner<Owner<T>>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type FromClassContext() => Inner<List<T[]>>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public Type KeptFromThis() => Kept<T[]>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public Type OwnerOnly() => CalleeOwner<List<T>>.Get();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type OwnerRelay() => CalleeOwner<List<T>>.GetArray();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type OwnerKept() => CalleeOwner<List<T>>.GetKept();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type Initialized() => InitializedOwner<T>.Get();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int ReadCache() => CalleeOwner<List<T>>.ReadCache();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void WriteCache(int value) => CalleeOwner<List<T>>.WriteCache(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static ref int CacheAddress() => ref CalleeOwner<List<T>>.CacheAddress();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type CacheTag() => CalleeOwner<List<T>>.CacheTag();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static object Allocate() => CalleeOwner<List<T>>.Allocate();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Array Vector(int length) => CalleeOwner<List<T>>.Vector(length);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Array DirectVector(int length) => new List<T>[length];

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Array Jagged(int length) => CalleeOwner<T[]>.Vector(length);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool Test(object value) => CalleeOwner<Box<List<T>>>.Test(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool TestNullable(object value) => CalleeOwner<KeyValuePair<T, int>?>.Test(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static object CheckedCast(object value) => CalleeOwner<List<T>>.CheckedCast(value);
    }

    private sealed class DerivedOwner<P, Q> : Owner<Q> { }

    private interface IContext<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        Type GetContext() => Inner<List<T[]>>();
    }

    private sealed class TwoContexts : IContext<string>, IContext<object> { }

    private struct ValueOwner<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public Type Instance() => Inner<List<T[]>>();
    }

    private static int s_typeInitializers;

    private class InitializedOwner<T>
    {
        static InitializedOwner() => s_typeInitializers++;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Type Get() => typeof(T);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type NamedMethodContext<T>() => ForwardedArgumentBridge.Named<List<T>>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Type FixedArgument<A>() => MethodOwner<TimeSpan>.Kept<KeyValuePair<A, int>>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type FixedOwner<T>() => FixedArgument<List<T>>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type KeptPair<A, B>() => typeof(KeyValuePair<A, B>);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Type MixedArguments<A>() => KeptPair<A, int>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type FixedPrimitive<T>() => MixedArguments<T[]>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Func<Type> MethodEntry<A, B>() => new Func<Type>(MethodOwner<A>.Kept<B>);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<Type> NestedEntry<T, U>() => MethodEntry<U[], List<T>>();

    private class MethodOwner<A>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type Kept<B>() => typeof(Dictionary<A, B>);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Type Relay<B>() => MethodOwner<B[]>.Kept<List<A>>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type Outer<B>() => MethodOwner<B>.Relay<A>();
    }

    private struct MethodValueOwner<A>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public Type Kept<B>() => typeof(Dictionary<A, B>);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Type Relay<B>() => Kept<B[]>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type StructMethodContext<T, U>() => default(MethodValueOwner<U>).Relay<T>();

    private static int s_cacheInitializers;

    private static class Cache<A>
    {
        public static int Value;
        public static Type Tag;

        static Cache()
        {
            s_cacheInitializers++;
            Value = 17;
            Tag = typeof(A);
        }
    }

    private class CalleeOwner<A>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ReadCache() => Cache<A>.Value;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteCache(int value) => Cache<A>.Value = value;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ref int CacheAddress() => ref Cache<A>.Value;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Type CacheTag() => Cache<A>.Tag;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Type Get() => typeof(A);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Type GetArray() => Inner<A[]>();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static object Allocate() => new Box<A>();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Array Vector(int length) => new A[length];

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Test(object value) => value is A;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static object CheckedCast(object value) => (Box<A>)value;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Type GetKept() => typeof(A);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Type Pair<B>() => typeof(Dictionary<A, B>);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Type Relay<B>() => CalleeOwner<List<B[]>>.Pair<A>();
    }

    private static class DeferredChecks<A>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool SameType<B>() => typeof(List<A>) == typeof(List<B>);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Ignore(object value, bool test) => 1;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Check(object value) => Ignore(null, value is List<A>);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Cast(object value) => Ignore((List<A>)value, false);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object CountEvaluation(object value, ref int count)
    {
        count++;
        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DiscardTest<T>(object value, ref int count) =>
        DeferredChecks<T[]>.Check(CountEvaluation(value, ref count));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DiscardCast<T>(object value) => DeferredChecks<T[]>.Cast(value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CompareChecks<T, U>() => DeferredChecks<T[]>.SameType<U[]>();

    private struct IndexedValue<T>
    {
        internal T Value;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal T Item(int index) => Value;
    }

    private sealed class FieldReceiver<T>
    {
        internal IndexedValue<T> Field;
        internal KeyValuePair<T, int>[] Pairs;
        internal int Index;

        internal FieldReceiver<T> Target;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private int Read<U>(int argument) => Index + argument;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private int Replace(FieldReceiver<T> next)
        {
            Target = next;
            return 1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal int ReadThenReplace<U>(FieldReceiver<T> next) => Target.Read<U>(Replace(next));

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal int ReadWithContext(bool fail, ref int evaluations) =>
            Target.Read<T[]>(EvaluateIndex(fail, ref evaluations));

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal T Key() => Pairs[Index].Key;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int EvaluateIndex(bool fail, ref int evaluations)
    {
        evaluations++;
        if (fail)
            throw new InvalidOperationException();
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T ReadField<T>(FieldReceiver<T> receiver, bool fail, ref int evaluations) =>
        receiver.Field.Item(EvaluateIndex(fail, ref evaluations));

    private sealed class Box<T>
    {
        public Box() => s_constructions++;
    }

    private static int s_constructions;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object Make<T>() => new Box<T>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsBox<U>(object value) => value is Box<U>;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Same<T>() => IsBox<T>(Make<T>());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Other<T, U>() => IsBox<U>(Make<T>());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Observe(object value) => GC.KeepAlive(value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Copied<T>()
    {
        object value = Make<T>();
        Observe(value);
        return IsBox<T>(value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Choose<T, U>(bool first) => IsBox<T>(first ? Make<T>() : Make<U>());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Clear(ref object value) => value = null;

    // The GC local makes the inlinee spill its return. The caller has already spilled
    // the same value to evaluate the second argument, so the inliner reuses that temp.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object MakeWithGcLocal<T>()
    {
        object local = null;
        Clear(ref local);
        return new Box<T>();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CheckSpilledBox<T>(object value, Type tag) => value is Box<T> && tag == typeof(T);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool SharedReturnSpill<T>() => CheckSpilledBox<T>(MakeWithGcLocal<T>(), Cache<T>.Tag ?? typeof(T));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Cleared<T>()
    {
        object value = Make<T>();
        Clear(ref value);
        return IsBox<T>(value);
    }

    private sealed class Plain { }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object MakePlain() => new Plain();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Opaque(int value) => value;

    // A dynamic stackalloc cannot become a fixed local, and its callsite below sits
    // in a loop, where inlining a localloc can never become legal. The inline
    // therefore fails only during importation, after the allocations have already
    // recorded facts for a run of consecutive local numbers.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AbortedFacts<T>()
    {
        GC.KeepAlive(new Box<T>());
        GC.KeepAlive(new Box<T>());
        GC.KeepAlive(new Box<T>());
        GC.KeepAlive(new Box<T>());
        Span<byte> scratch = stackalloc byte[Opaque(8)];
        scratch[0] = 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TestLocal<U>()
    {
        object value = MakePlain();
        Observe(value);
        return value is Box<U>;
    }

    // The rolled back inline must take its facts with it. The next inlines reuse
    // those local numbers for a value whose allocation the jit cannot see, so
    // only a stale fact could fold this test to true.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool FailedInlineThenReuse<T>()
    {
        for (int i = Opaque(2); i > 0; i--)
        {
            AbortedFacts<T>();
        }
        return TestLocal<T>();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Box<T> Cast<T>(object value) => (Box<T>)value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object SiblingCast<T, U>() => Cast<U>(Make<T>());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool RootTest<T>() => Make<T>() is Box<T>;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object RootCast<T>() => (Box<T>)Make<T>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object MakeOther<T>() { s_constructions++; return new Box<T>(); }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Agree<T>(bool first) => IsBox<T>(first ? Make<T>() : MakeOther<T>());

    private class Receiver<A, B>
    {
        internal readonly Type Constructed;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Receiver() => Constructed = typeof(KeyValuePair<A, B>);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Type Read() => Kept<List<B>>();

        public virtual Type Select<K>() => typeof(Tuple<A, B, K>);
    }

    private sealed class SwappedReceiver<A, B> : Receiver<B, B>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override Type Select<K>() => typeof(Tuple<A, B, K>);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type FromReceiver<T>(Receiver<int, T> value) => value.Read();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type FromConstructor<T>() => new Receiver<int, T>().Constructed;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type FromOverride<T>(SwappedReceiver<int, long> value) => value.Select<T[]>();

    private interface IDispatch<T>
    {
        int First();
        int Second();
    }

    private sealed class Both : IDispatch<string[]>, IDispatch<object[]>
    {
        int IDispatch<string[]>.First() => 1;
        int IDispatch<string[]>.Second() => 2;
        int IDispatch<object[]>.First() => 3;
        int IDispatch<object[]>.Second() => 4;
    }

    private sealed class OtherDispatch<T> : IDispatch<T>
    {
        public int First() => 5;
        public int Second() => 6;
    }

    private static class Dispatch<T>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int Invoke(IDispatch<T> receiver, bool first) => first ? receiver.First() : receiver.Second();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int NestedDispatch<T>(IDispatch<T[]> receiver, bool first) => Dispatch<T[]>.Invoke(receiver, first);

    private interface IGenericCall
    {
        Type Select<K>();
    }

    private sealed class GenericCall<A> : IGenericCall
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public Type Direct<K>() => typeof(Tuple<A, K>);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        Type IGenericCall.Select<K>() => typeof(Tuple<K, A>);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Type DirectRelay<K>(GenericCall<int> receiver) => receiver.Direct<K>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type DirectCallVirt<T>(GenericCall<int> receiver) => DirectRelay<T[]>(receiver);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type InterfaceCall<T>(GenericCall<int> receiver) => ((IGenericCall)receiver).Select<T[]>();

    private class Reader<T> { public virtual int Read() => 37; }
    private sealed class OtherReader<T> : Reader<T> { public override int Read() => 13; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object MakeReader<T>() => new Reader<T>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Read<T>(object value) => ((Reader<T>)value).Read();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int KnownReceiver<T>() => Read<T>(MakeReader<T>());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int UnknownReceiver<T>(object value) => Read<T>(value);

    private class LocalPickerBase
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public virtual Type Pick<K>() => typeof(K[]);
    }

    private sealed class LocalPicker : LocalPickerBase
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override Type Pick<K>() => typeof(K);
    }

    // The relay and its call site live in the bridge module while the root does not.
    // The override sits on a non-generic class, so the devirtualized method arguments
    // bind in the root without copying any declaring-type handles across modules.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type CrossModulePick<T>(ForwardedArgumentPicker picker) =>
        ForwardedArgumentBridge.PickRelay<T>(picker);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type SameModulePick<T>(LocalPicker picker) => picker.Pick<T[]>();

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Equal(typeof(string[]), CrossModulePick<string>(new ForwardedArgumentPicker()));
        Assert.Equal(typeof(object[]), CrossModulePick<object>(new ForwardedArgumentPicker()));
        Assert.Throws<NullReferenceException>(() => CrossModulePick<string>(null));
        Assert.Equal(typeof(string[]), SameModulePick<string>(new LocalPicker()));
        Assert.Equal(typeof(object[]), SameModulePick<object>(new LocalPicker()));
        Assert.Equal(typeof(List<string>), FromReceiver(new Receiver<int, string>()));
        Assert.Equal(typeof(List<object>), FromReceiver(new Receiver<int, object>()));
        Assert.Throws<NullReferenceException>(() => FromReceiver<string>(null));
        Assert.Equal(typeof(KeyValuePair<int, string>), FromConstructor<string>());
        Assert.Equal(typeof(Tuple<int, long, string[]>), FromOverride<string>(new SwappedReceiver<int, long>()));
        Assert.Equal(typeof(Tuple<int, long, object[]>), FromOverride<object>(new SwappedReceiver<int, long>()));
        var both = new Both();
        Assert.Equal(1, NestedDispatch<string>(both, true));
        Assert.Equal(2, NestedDispatch<string>(both, false));
        Assert.Equal(3, NestedDispatch<object>(both, true));
        Assert.Equal(4, NestedDispatch<object>(both, false));
        Assert.Equal(5, NestedDispatch<string>(new OtherDispatch<string[]>(), true));
        Assert.Throws<NullReferenceException>(() => NestedDispatch<object>(null, false));
        var receiver = new GenericCall<int>();
        Assert.Equal(typeof(Tuple<int, string[]>), DirectCallVirt<string>(receiver));
        Assert.Throws<NullReferenceException>(() => DirectCallVirt<object>(null));
        Assert.Equal(typeof(Tuple<string[], int>), InterfaceCall<string>(receiver));
        Assert.Equal(typeof(Tuple<object[], int>), InterfaceCall<object>(receiver));
        Assert.Throws<NullReferenceException>(() => InterfaceCall<string>(null));
        var firstEntry = NestedEntry<string, object>();
        var secondEntry = NestedEntry<object, string>();
        Assert.Equal(typeof(Dictionary<object[], List<string>>), firstEntry());
        Assert.Equal(typeof(Dictionary<string[], List<object>>), secondEntry());
        Assert.Equal(typeof(Dictionary<object[], List<string>>), firstEntry());
        Assert.Equal(typeof(Dictionary<TimeSpan, KeyValuePair<List<string>, int>>), FixedOwner<string>());
        Assert.Equal(typeof(Dictionary<TimeSpan, KeyValuePair<List<object>, int>>), FixedOwner<object>());
        Assert.Equal(typeof(KeyValuePair<string[], int>), FixedPrimitive<string>());
        Assert.Equal(typeof(Action<List<string>, TimeSpan, ForwardedArgumentMode, ForwardedArgumentTag>), NamedMethodContext<string>());
        Assert.Equal(typeof(Action<List<object>, TimeSpan, ForwardedArgumentMode, ForwardedArgumentTag>), NamedMethodContext<object>());
        Assert.Equal(typeof(Dictionary<string[], List<object>>), MethodOwner<string>.Outer<object>());
        Assert.Equal(typeof(Dictionary<object[], List<string>>), MethodOwner<object>.Outer<string>());
        Assert.Equal(typeof(Dictionary<object, string[]>), StructMethodContext<string, object>());
        Assert.Equal(typeof(Dictionary<string, object[]>), StructMethodContext<object, string>());

        int before = s_constructions;
        Assert.True(Same<string>());
        Assert.True(Copied<string>());
        Assert.True(Other<string, string>());
        Assert.False(Other<string, object>());
        Assert.True(Choose<string, object>(true));
        Assert.False(Choose<string, object>(false));
        Assert.False(Cleared<string>());
        Assert.False(FailedInlineThenReuse<string>());
        Assert.Equal(before + 15, s_constructions);

        Assert.True(RootTest<string>());
        Assert.True(RootCast<string>() is Box<string>);
        Assert.True(SiblingCast<string, string>() is Box<string>);
        Assert.Throws<InvalidCastException>(() => SiblingCast<string, object>());
        Assert.True(Agree<string>(true));
        Assert.True(Agree<string>(false));
        Assert.Equal(before + 22, s_constructions);
        Assert.Equal(37, KnownReceiver<string>());
        Assert.Equal(13, UnknownReceiver<string>(new OtherReader<string>()));

        Assert.Equal(typeof(string), Outer<string, object>(true));
        Assert.Equal(typeof(object), Outer<string, object>(false));
        Assert.Equal(typeof(object), Outer<object, string>(true));
        Assert.Equal(typeof(string), Outer<object, string>(false));
        Assert.Equal(typeof(object), OuterMixed<string, object>(false));
        Assert.Equal(typeof(object[]), OuterMixed<string, object>(true));
        Assert.Equal(typeof(int), OuterMixed<string, int>(false));
        Assert.Equal(typeof(string[]), OuterArray<object, string>());
        Assert.Equal(typeof(string), Swapped<string, object>());
        Assert.Equal(typeof(object), Swapped<object, string>());
        Assert.Equal(typeof(string), ThreeLevels<string, object>(true));
        Assert.Equal(typeof(object), ThreeLevels<string, object>(false));
        Assert.Equal(typeof(int), ThreeLevels<int, string>(true));
        Assert.Equal(typeof(string), ThreeLevels<int, string>(false));
        Assert.Equal(typeof(object[]), Constructed<object, string>());
        Assert.Equal(typeof(object), NestedKept<object, string>());
        Assert.Equal(typeof(string), NestedKept<string, object>());
        Assert.Equal(typeof(string), Recursive<object, string>(2));
        Assert.Equal(typeof(string[]), NestedArray<string, object>());
        Assert.Equal(typeof(object[]), NestedArray<object, string>());
        Assert.Equal(typeof(int[]), NestedArray<int, string>());
        Assert.Equal(typeof(string[]), Jagged<object, string>(false));
        Assert.Equal(typeof(string[][]), Jagged<object, string>(true));
        Assert.Equal(typeof(int[][]), Jagged<string, int>(true));
        Assert.Equal(typeof(string[,]), Rectangular<object, string>());
        Assert.Equal(typeof(List<string[]>), GenericWrapper<object, string>());
        Assert.Equal(typeof(Dictionary<string, object>[]), Pair<object, string>());
        Assert.Equal(typeof(KeyValuePair<string, List<object[]>>), Named<string, object>());
        Assert.Equal(typeof(KeyValuePair<object, List<string[]>>), Named<object, string>());
        Assert.Equal(typeof(Dictionary<string, int[]>), Compound<int>());
        Assert.Equal(typeof(ForwardedArgumentBox<PairType<string, object>>), CrossModule<string, object>());
        Assert.Equal(typeof(ForwardedArgumentBox<PairType<object, string>>), CrossModule<object, string>());
        object box = Owner<string>.Allocate();
        Assert.Equal(typeof(Box<List<string>>), box.GetType());
        Assert.True(Owner<string>.Test(box));
        Assert.False(Owner<object>.Test(box));
        Assert.False(Owner<string>.Test(null));
        Assert.True(ReferenceEquals(box, Owner<string>.CheckedCast(box)));
        Assert.True(Owner<string>.CheckedCast(null) == null);
        Assert.Throws<InvalidCastException>(() => Owner<object>.CheckedCast(box));
        Assert.True(Owner<string>.TestNullable(new KeyValuePair<string, int>()));
        Assert.False(Owner<object>.TestNullable(new KeyValuePair<string, int>()));
        Assert.Equal(typeof(List<string>[]), Owner<string>.Vector(2).GetType());
        Assert.Equal(typeof(object[][]), Owner<object>.Jagged(2).GetType());
        Assert.Equal(Record.Exception(() => { Owner<string>.DirectVector(-1); }).GetType(),
                     Record.Exception(() => { Owner<string>.Vector(-1); }).GetType());

        Assert.Equal(17, Owner<string>.ReadCache());
        Assert.Equal(17, Owner<object>.ReadCache());
        Owner<string>.WriteCache(53);
        Owner<object>.CacheAddress() = 92;
        Assert.Equal(53, Owner<string>.ReadCache());
        Assert.Equal(92, Owner<object>.ReadCache());
        Assert.Equal(typeof(List<string>), Owner<string>.CacheTag());
        Assert.Equal(typeof(List<object>), Owner<object>.CacheTag());
        Assert.Equal(2, s_cacheInitializers);
        Owner<string>.WriteCache(17);
        Owner<object>.WriteCache(17);

        var derived = new DerivedOwner<object, string>();
        Assert.Equal(typeof(List<string>), derived.OwnerOnly());
        Assert.Equal(typeof(List<object>), new DerivedOwner<string, object>().OwnerOnly());
        Assert.Equal(typeof(List<string>[]), Owner<string>.OwnerRelay());
        Assert.Equal(typeof(List<object>), Owner<object>.OwnerKept());
        Assert.Equal(typeof(string), Owner<string>.Initialized());
        Assert.Equal(typeof(string), Owner<string>.Initialized());
        Assert.Equal(typeof(object), Owner<object>.Initialized());
        Assert.Equal(2, s_typeInitializers);
        Assert.Equal(typeof(string), derived.InstanceElement());
        Assert.Equal(typeof(object), new DerivedOwner<string, object>().InstanceElement());
        Assert.Equal(typeof(Owner<string>), derived.InstanceOwner());
        var twoContexts = new TwoContexts();
        Assert.Equal(typeof(List<string[]>), ((IContext<string>)twoContexts).GetContext());
        Assert.Equal(typeof(List<object[]>), ((IContext<object>)twoContexts).GetContext());
        Assert.Equal(typeof(string[]), derived.KeptFromThis());
        Assert.Equal(typeof(List<string[]>), Owner<string>.FromClassContext());
        Assert.Equal(typeof(List<object[]>), default(ValueOwner<object>).Instance());
        Assert.Equal(typeof(Dictionary<object, string>), Owner<string>.Swap<object>());
        Assert.Equal(typeof(Dictionary<string, object>), Owner<object>.Swap<string>());
        Assert.Equal(typeof(Dictionary<List<string[]>, object>), Owner<string>.Nested<object>());
        Assert.Equal(typeof(Dictionary<string, object>), Owner<string>.Both<object>());
        Assert.Equal(typeof(Dictionary<object, string>), Owner<object>.Both<string>());
        Assert.Equal(typeof(string), Owner<string>.Forward<object>(true));
        Assert.Equal(typeof(object), Owner<string>.Forward<object>(false));
        int evaluations = 0;
        Assert.Equal(1, DiscardTest<string>(new object(), ref evaluations));
        Assert.Equal(1, evaluations);
        Assert.Equal(1, DiscardCast<string>(new List<string[]>()));
        Assert.Throws<InvalidCastException>(() => DiscardCast<string>(new List<object[]>()));
        Assert.True(CompareChecks<string, string>());
        Assert.False(CompareChecks<string, object>());
        var fields = new FieldReceiver<string> { Field = new IndexedValue<string> { Value = "field" } };
        int indices = 0;
        Assert.Equal("field", ReadField(fields, false, ref indices));
        Assert.Throws<InvalidOperationException>(() => ReadField(fields, true, ref indices));
        Assert.Throws<NullReferenceException>(() => ReadField<string>(null, true, ref indices));
        Assert.Equal(2, indices);
        var next = new FieldReceiver<string> { Index = 20 };
        fields.Target = new FieldReceiver<string> { Index = 10 };
        Assert.Equal(11, fields.ReadThenReplace<object>(next));
        Assert.Equal(21, fields.ReadThenReplace<string>(null));
        Assert.Throws<NullReferenceException>(() => fields.ReadThenReplace<object>(next));
        Assert.Same(next, fields.Target);
        int contextEvaluations = 0;
        Assert.Equal(20, fields.ReadWithContext(false, ref contextEvaluations));
        fields.Target = null;
        Assert.Throws<InvalidOperationException>(() => fields.ReadWithContext(true, ref contextEvaluations));
        Assert.Throws<NullReferenceException>(() => fields.ReadWithContext(false, ref contextEvaluations));
        Assert.Equal(3, contextEvaluations);
        Assert.Throws<NullReferenceException>(() => fields.Key());
        fields.Pairs = new[] { new KeyValuePair<string, int>("key", 1) };
        Assert.Equal("key", fields.Key());
        fields.Index = 1;
        Assert.Throws<IndexOutOfRangeException>(() => fields.Key());
        Assert.True(SharedReturnSpill<string>());
    }
}
