// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;

public class Async2Delegates
{
    [Fact]
    public static async Task TestEntryPoint()
    {
        var p = new Async2Delegates();
        Assert.Equal(30, await RunAsync(p.AddCompilerAsync));
        Assert.Equal(30, await RunAsync(p.AddRuntimeAsync));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static async Task<int> RunAsync(AddTwo del)
    {
        return await del(10, 20);
    }

    delegate Task<int> AddTwo(int x, int y);

    [RuntimeAsyncMethodGeneration(false)]
    async Task<int> AddCompilerAsync(int x, int y) => x + y;
    [RuntimeAsyncMethodGeneration(true)]
    async Task<int> AddRuntimeAsync(int x, int y) => x + y;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static async Task DelegateShapes(bool suspend)
    {
        var target = new Target(suspend);
        Func<int, Task<int>> closed = target.Instance;
        Func<int, Task<int>> openStatic = Static;
        Func<Target, int, Task<int>> openInstance =
            typeof(Target).GetMethod(nameof(Target.Instance)).CreateDelegate<Func<Target, int, Task<int>>>();
        Func<Target, int, Task<int>> openVirtual =
            typeof(Target).GetMethod(nameof(Target.Virtual)).CreateDelegate<Func<Target, int, Task<int>>>();
        VirtualCall closedStatic =
            typeof(Async2Delegates).GetMethod(nameof(ClosedStatic), BindingFlags.Static | BindingFlags.NonPublic)
                .CreateDelegate<VirtualCall>(target);
        Func<int, Task<int>> reflectionClosed =
            typeof(Target).GetMethod(nameof(Target.Instance)).CreateDelegate<Func<int, Task<int>>>(target);
        VirtualCall reflectionVirtual =
            typeof(Target).GetMethod(nameof(Target.Virtual)).CreateDelegate<VirtualCall>(new DerivedTarget(suspend));

        Assert.Equal(42, await closed(41));
        Assert.Equal(42, await openStatic(41));
        Assert.Equal(42, await openInstance(target, 41));
        Assert.Equal(43, await openVirtual(new DerivedTarget(suspend), 41));
        Assert.Equal(42, await closedStatic(41));
        Assert.Equal(42, await reflectionClosed(41));
        Assert.Equal(43, await reflectionVirtual(41));
        Assert.Equal(42, await ((Func<int, Task<int>>)closed.Clone())(41));
        Assert.Equal(42, await (Task<int>)closed.DynamicInvoke(41));

        Func<Task<int>> shared = CreateShared(Task.FromResult(42));
        Func<object> nonAsyncShared = CreateShared<object>(target);
        Assert.Equal(42, await shared());
        Assert.Same(target, nonAsyncShared());
        Assert.Equal("value", await CreateShared(Task.FromResult("value"))());
        Assert.Equal(42, await CreateInvariant(Task.FromResult(42))());
        Assert.Equal("value", await InvokeGeneric(Task.FromResult("value")));
        Assert.Equal(42, await InvokeGeneric(Task.FromResult(42)));
        Assert.Equal("value", await CreateSharedTask(Task.FromResult("value"))());
        Assert.Equal("value", CreateSharedList("value")()[0]);
        int[] array = { 42 };
        Assert.Same(array, CreateShared(array)());

        Func<Task> task = target.NoResult;
        Func<ValueTask> valueTask = target.NoValueTaskResult;
        Func<ValueTask<int>> valueTaskOfInt = target.ValueTaskResult;
        Func<ValueTask<(long, long, long)>> valueTaskOfStruct = target.StructResult;
        Assert.Equal(42, await valueTaskOfInt());
        Assert.Equal((1L, 2L, 3L), await valueTaskOfStruct());
        await task();
        await valueTask();
        await CreateShared(new ValueTask(Task.CompletedTask))();
        Assert.Equal(42, await CreateShared(new ValueTask<int>(42))());

        var valueTarget = new ValueTarget();
        Func<Task<int>> boxed = valueTarget.Invoke;
        Assert.Equal(42, await boxed());

        Task completion = Task.CompletedTask;
        Func<Task> variantReturn = () => Task.FromResult(42);
        await variantReturn();
        Func<Task> genericTarget = () => Identity(completion);
        await genericTarget();
        Func<Task<string>> original = target.StringResult;
        Func<Task> covariant = original;
        await covariant();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.Equal(42, await closed(41));
        Assert.Equal(42, await shared());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static async Task Multicast(bool suspend)
    {
        var target = new Target(suspend);
        Func<int, Task<int>> first = target.Instance;
        Func<int, Task<int>> second = Static;
        Func<int, Task<int>> combined = first + second;
        Assert.Equal(42, await combined(41));
        Assert.Equal(1, target.Calls);
        combined += first;
        Assert.Equal(43, await combined(42));
        Assert.Equal(3, target.Calls);
        combined -= first;
        Assert.Equal(42, await combined(41));
        Assert.Equal(4, target.Calls);
        combined -= second;
        Assert.Equal(42, await combined(41));
        Assert.Equal(5, target.Calls);

        Func<ValueTask<int>> valueTask = target.ValueTaskResult;
        valueTask += target.ValueTaskResult;
        Assert.Equal(42, await valueTask());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static async Task ShuffleArguments(bool suspend)
    {
        var target = new Target(suspend);
        ManyArguments closed = target.Many;
        ManyArguments open = Many;
        OpenValueTarget openValue = typeof(ValueTarget).GetMethod(nameof(ValueTarget.Invoke))
            .CreateDelegate<OpenValueTarget>();
        Func<ValueTask<(long, long, long)>> closedStatic =
            typeof(Async2Delegates).GetMethod(nameof(CompilerStructResult), BindingFlags.Static | BindingFlags.NonPublic)
                .CreateDelegate<Func<ValueTask<(long, long, long)>>>(target);

        Assert.Equal(136, await closed(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16));
        Assert.Equal(136, await open(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16));
        var value = new ValueTarget();
        Assert.Equal(42, await openValue(ref value));
        Assert.Equal((1L, 2L, 3L), await closedStatic());

        await Assert.ThrowsAsync<InvalidOperationException>(target.Throw);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(target.Cancel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static async Task SharedGenericTargets(bool suspend)
    {
        var target = new Target(suspend);
        var genericTarget = new GenericTarget<string>("value", suspend);
        Assert.Equal("value", await CreateSharedInstance(genericTarget)());
        Assert.Equal("value", await CreateSharedGenericMethod(target, "value")("value"));
        Assert.Equal("value", await CreateSharedStatic<string>()("value"));
        Assert.Equal("value", await CreateSharedNonGenericStatic<string>()("value"));
        Assert.Equal("value", await CreateSharedConstrained<string, GenericTarget<string>>(genericTarget)());
        Assert.Equal("value", await CreateSharedConstrained<string, ValueGetter<string>>(new ValueGetter<string>("value"))());
        Assert.Equal("class", await CreateSharedStaticVirtual<string, ClassStaticGetter>()());
        Assert.Equal("struct", await CreateSharedStaticVirtual<string, StructStaticGetter>()());
        Assert.Equal("class", await CreateSharedNonGenericStaticVirtual<ClassStaticGetter>()());
        Assert.Equal("struct", await CreateSharedNonGenericStaticVirtual<StructStaticGetter>()());
        Assert.Equal(42, await CreateSharedStaticVirtual<int, IntStaticGetter>()());

        Func<Task> covariant = CreateSharedInstance(genericTarget);
        await covariant();

        Assert.Equal("derived", await CreateSharedVirtual(new DerivedVirtualTarget<string>("base", "derived", suspend))());
        Assert.Equal("base", await CreateSharedVirtual(new VirtualTarget<string>("base", "derived", suspend))());
        Assert.Equal(2, await CreateSharedVirtual(new DerivedVirtualTarget<int>(1, 2, suspend))());
        Assert.Equal("derived", await CreateSharedVirtualExact<object>(new DerivedVirtualTarget<string>("base", "derived", suspend))());
        Assert.Equal("value", await CreateSharedValueTarget(new ValueGetter<string>("value"))());
        Assert.Equal(42, await CreateSharedValueTarget(new ValueGetter<int>(42))());

        Func<Task<string>> exactGenericClass = genericTarget.Get;
        Assert.Equal("value", await exactGenericClass());
        Target derived = new DerivedTarget(suspend);
        Func<int, Task<int>> exactVirtual = derived.Virtual;
        Assert.Equal(43, await exactVirtual(41));

        var counted = new GenericTarget<string>("value", suspend);
        Func<Task<string>> multicast = CreateSharedInstance(counted);
        multicast += CreateSharedStaticVirtual<string, StructStaticGetter>();
        multicast += CreateSharedInstance(counted);
        Assert.Equal("value", await multicast());
        Assert.Equal(2, counted.Calls);
        multicast -= CreateSharedInstance(counted);
        Assert.Equal("struct", await multicast());
        Assert.Equal(3, counted.Calls);
        Func<string, Task<string>> genericMulticast = CreateSharedGenericMethod(target, "value");
        genericMulticast += CreateSharedNonGenericStatic<string>();
        Assert.Equal("value", await genericMulticast("value"));

        var throwing = new GenericTarget<string>(null, suspend);
        await Assert.ThrowsAsync<InvalidOperationException>(CreateSharedInstance(throwing));
        await Assert.ThrowsAsync<InvalidOperationException>(CreateSharedConstrained<string, GenericTarget<string>>(throwing));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<Task<T>> CreateSharedInstance<T>(GenericTarget<T> target) => target.Get;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<Task<T>> CreateSharedVirtual<T>(VirtualTarget<T> target) => target.Get;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<Task<string>> CreateSharedVirtualExact<T>(VirtualTarget<string> target) => target.Get;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<Task<T>> CreateSharedValueTarget<T>(ValueGetter<T> target) => target.Get;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<T, Task<T>> CreateSharedGenericMethod<T>(Target target, T unused) => target.Echo<T>;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<T, Task<T>> CreateSharedStatic<T>() => StaticEcho<T>;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<T, Task<string>> CreateSharedNonGenericStatic<T>() where T : class => StaticDescribe;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<Task<T>> CreateSharedConstrained<T, TGetter>(TGetter getter) where TGetter : IGetter<T> => getter.Get;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<Task<T>> CreateSharedStaticVirtual<T, TGetter>() where TGetter : IStaticGetter<T> => TGetter.Get;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<Task<string>> CreateSharedNonGenericStaticVirtual<TGetter>() where TGetter : IStaticStringGetter => TGetter.Get;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<T> StaticEcho<T>(T value)
    {
        await Task.Yield();

        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<string> StaticDescribe(object value) => value.ToString();

    private interface IGetter<T>
    {
        Task<T> Get();
    }

    private interface IStaticGetter<T>
    {
        static abstract Task<T> Get();
    }

    private interface IStaticStringGetter
    {
        static abstract Task<string> Get();
    }

    private sealed class GenericTarget<T> : IGetter<T>
    {
        private readonly T _value;
        private readonly bool _suspend;
        public int Calls;

        public GenericTarget(T value, bool suspend)
        {
            _value = value;
            _suspend = suspend;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public async Task<T> Get()
        {
            Calls++;
            if (_suspend)
                await Task.Yield();

            if (_value is null)
                throw new InvalidOperationException();

            return _value;
        }
    }

    private class VirtualTarget<T>
    {
        private readonly T _value;
        protected readonly T _derivedValue;
        protected readonly bool _suspend;

        public VirtualTarget(T value, T derivedValue, bool suspend)
        {
            _value = value;
            _derivedValue = derivedValue;
            _suspend = suspend;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public virtual async Task<T> Get()
        {
            if (_suspend)
                await Task.Yield();

            return _value;
        }
    }

    private sealed class DerivedVirtualTarget<T> : VirtualTarget<T>
    {
        public DerivedVirtualTarget(T value, T derivedValue, bool suspend) : base(value, derivedValue, suspend)
        {
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public override async Task<T> Get()
        {
            if (_suspend)
                await Task.Yield();

            return _derivedValue;
        }
    }

    private readonly struct ValueGetter<T> : IGetter<T>
    {
        private readonly T _value;

        public ValueGetter(T value) => _value = value;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public async Task<T> Get() => _value;
    }

    private sealed class ClassStaticGetter : IStaticGetter<string>, IStaticStringGetter
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static async Task<string> Get()
        {
            await Task.Yield();

            return "class";
        }
    }

    private struct StructStaticGetter : IStaticGetter<string>, IStaticStringGetter
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static async Task<string> Get() => "struct";
    }

    private struct IntStaticGetter : IStaticGetter<int>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static async Task<int> Get()
        {
            await Task.Yield();

            return 42;
        }
    }

    [Fact]
    public static async Task DynamicTargets()
    {
        for (int i = 0; i < 32; i++)
        {
            await InvokeDynamicTarget(i);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Delegate[] holder = new Delegate[2];
        WeakReference collectible = await InvokeCollectibleTarget(holder);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.True(collectible.IsAlive);
        await InvokeCollectibleDelegates(holder);

        holder[0] = null;
        holder[1] = null;
        for (int i = 0; i < 10 && collectible.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(collectible.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task InvokeCollectibleDelegates(Delegate[] holder)
    {
        Assert.Equal(42, await ((Func<Task<int>>)holder[0])());
        if (holder[1] is not null)
            Assert.Equal("Target", await ((Func<Task<string>>)holder[1])());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task InvokeDynamicTarget(int value)
    {
        var method = new DynamicMethod("DynamicTarget", typeof(Task<int>), new[] { typeof(object), typeof(int) });
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Unbox_Any, typeof(int));
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ldc_I4, value);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Call, typeof(Task).GetMethod(nameof(Task.FromResult)).MakeGenericMethod(typeof(int)));
        il.Emit(OpCodes.Ret);
        var del = method.CreateDelegate<VirtualCall>(value);
        Assert.Equal(2 * value + 1, await del(1));
    }

    // Creates delegates to async targets whose loader allocator is collectible: one from code in the
    // collectible assembly, and one from shared generic code instantiated over a collectible type. The
    // delegates must keep their targets alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> InvokeCollectibleTarget(Delegate[] holder)
    {
        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("CollectibleAsyncDelegate"), AssemblyBuilderAccess.RunAndCollect);
        TypeBuilder type = assembly.DefineDynamicModule("Module").DefineType("Target");
        MethodBuilder method = type.DefineMethod("Invoke", MethodAttributes.Public | MethodAttributes.Static,
            typeof(Task<int>), Type.EmptyTypes);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4, 42);
        il.Emit(OpCodes.Call, typeof(Task).GetMethod(nameof(Task.FromResult)).MakeGenericMethod(typeof(int)));
        il.Emit(OpCodes.Ret);
        MethodBuilder create = type.DefineMethod("Create", MethodAttributes.Public | MethodAttributes.Static,
            typeof(Func<Task<int>>), Type.EmptyTypes);
        il = create.GetILGenerator();
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ldftn, method);
        il.Emit(OpCodes.Newobj, typeof(Func<Task<int>>).GetConstructors()[0]);
        il.Emit(OpCodes.Ret);
        Type created = type.CreateType();
        var del = created.GetMethod("Invoke").CreateDelegate<NoArguments>();
        Assert.Equal(42, await del());

        holder[0] = (Delegate)created.GetMethod("Create").Invoke(null, null);
        // The interpreter can't run async code instantiated over a type from a collectible dynamic
        // assembly, regardless of how it is called.
        if (!TestLibrary.Utilities.IsCoreClrInterpreter)
        {
            holder[1] = (Delegate)typeof(Async2Delegates).GetMethod(nameof(CreateSharedHolder), BindingFlags.Static | BindingFlags.NonPublic)
                .MakeGenericMethod(created).Invoke(null, null);
        }

        return new WeakReference(created);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<Task<string>> CreateSharedHolder<T>() => AsyncHolder<T>.Name;

    private static class AsyncHolder<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static async Task<string> Name()
        {
            await Task.Yield();

            return typeof(T).Name;
        }
    }

    private delegate Task<double> ManyArguments(
        int a, int b, int c, int d, int e, int f, int g, int h,
        double i, double j, double k, double l, double m, double n, double o, double p);

    private delegate Task<int> OpenValueTarget(ref ValueTarget target);
    private delegate Task<int> VirtualCall(int value);
    private delegate Task<int> NoArguments();
    private delegate T Invariant<T>();
    private delegate Task<T> GenericTask<T>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<double> Many(
        int a, int b, int c, int d, int e, int f, int g, int h,
        double i, double j, double k, double l, double m, double n, double o, double p)
    {
        await Task.Yield();

        return a + b + c + d + e + f + g + h + i + j + k + l + m + n + o + p;
    }

    [RuntimeAsyncMethodGeneration(false)]
    private static async ValueTask<(long, long, long)> CompilerStructResult(Target target) => await target.StructResult();

    [Fact]
    [SkipOnCoreClr("GC stress can allocate while the allocation size is measured.", RuntimeTestModes.AnyGCStress)]
    [RuntimeAsyncMethodGeneration(false)]
    public static void AsyncDelegateAllocationSize()
    {
        var target = new Target(false);
        for (int i = 0; i < 10; i++)
        {
            AllocateTaskDelegate(target);
            AllocateObjectDelegate(target);
        }

        long start = GC.GetAllocatedBytesForCurrentThread();
        Delegate normal = AllocateObjectDelegate(target);
        long normalSize = GC.GetAllocatedBytesForCurrentThread() - start;
        start = GC.GetAllocatedBytesForCurrentThread();
        Delegate task = AllocateTaskDelegate(target);
        long taskSize = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(normalSize + 2 * IntPtr.Size, taskSize);
        GC.KeepAlive(normal);
        GC.KeepAlive(task);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Delegate AllocateTaskDelegate(Target target) => new Func<int, Task<int>>(target.Instance);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Delegate AllocateObjectDelegate(Target target) => new Func<object>(target.ObjectResult);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<T> CreateShared<T>(T value) => () => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<Task<T>> CreateSharedTask<T>(Task<T> task) => () => task;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Func<List<T>> CreateSharedList<T>(T value) => () => new List<T> { value };

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Invariant<T> CreateInvariant<T>(T value) => () => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<T> InvokeGeneric<T>(Task<T> task)
    {
        GenericTask<T> del = () => task;

        return await del();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T Identity<T>(T value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> Static(int value) => value + 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<int> ClosedStatic(Target target, int value) => await target.Instance(value);

    private class Target
    {
        private readonly bool _suspend;
        public int Calls;

        public Target(bool suspend) => _suspend = suspend;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public async Task<int> Instance(int value)
        {
            Calls++;
            if (_suspend)
                await Task.Yield();

            return value + 1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public virtual async Task<int> Virtual(int value) => await Instance(value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public async Task NoResult()
        {
            if (_suspend)
                await Task.Yield();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public async ValueTask NoValueTaskResult()
        {
            if (_suspend)
                await Task.Yield();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public async ValueTask<int> ValueTaskResult()
        {
            if (_suspend)
                await Task.Yield();

            return 42;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public async ValueTask<(long, long, long)> StructResult()
        {
            if (_suspend)
                await Task.Yield();

            return (1, 2, 3);
        }

        public async Task<string> StringResult()
        {
            if (_suspend)
                await Task.Yield();

            return "value";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public async Task<double> Many(
            int a, int b, int c, int d, int e, int f, int g, int h,
            double i, double j, double k, double l, double m, double n, double o, double p)
        {
            if (_suspend)
                await Task.Yield();

            return a + b + c + d + e + f + g + h + i + j + k + l + m + n + o + p;
        }

        public async Task Throw()
        {
            if (_suspend)
                await Task.Yield();

            throw new InvalidOperationException();
        }

        public async Task Cancel()
        {
            if (_suspend)
                await Task.Yield();

            await Task.FromCanceled(new System.Threading.CancellationToken(true));
        }

        public object ObjectResult() => this;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public async Task<T> Echo<T>(T value)
        {
            if (_suspend)
                await Task.Yield();

            return value;
        }
    }

    private sealed class DerivedTarget : Target
    {
        public DerivedTarget(bool suspend) : base(suspend) { }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public override async Task<int> Virtual(int value) => await Instance(value + 1);
    }

    private struct ValueTarget
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public async Task<int> Invoke() => 42;
    }
}
