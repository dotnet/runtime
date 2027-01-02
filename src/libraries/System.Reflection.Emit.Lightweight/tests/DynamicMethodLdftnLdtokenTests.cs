// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using Xunit;

namespace System.Reflection.Emit.Tests
{
    // ldftn and ldtoken of a DynamicMethod, emitted into another DynamicMethod.
    public class DynamicMethodLdftnLdtokenTests
    {
        private static DynamicMethod CreateAdd(Type? owner = null)
        {
            DynamicMethod add = owner is null
                ? new DynamicMethod("Add", typeof(int), [typeof(int), typeof(int)])
                : new DynamicMethod("Add", typeof(int), [typeof(int), typeof(int)], owner);
            ILGenerator il = add.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Ret);
            return add;
        }

        // Returns new TDelegate(firstArgument, ldftn target), built in a DynamicMethod.
        private static TDelegate CreateWithLdftn<TDelegate>(DynamicMethod target, string? firstArgument = null) where TDelegate : Delegate
        {
            var maker = new DynamicMethod("Make", typeof(TDelegate), Type.EmptyTypes);
            ILGenerator il = maker.GetILGenerator();
            if (firstArgument is null)
            {
                il.Emit(OpCodes.Ldnull);
            }
            else
            {
                il.Emit(OpCodes.Ldstr, firstArgument);
            }
            il.Emit(OpCodes.Ldftn, target);
            il.Emit(OpCodes.Newobj, typeof(TDelegate).GetConstructor([typeof(object), typeof(IntPtr)])!);
            il.Emit(OpCodes.Ret);
            return maker.CreateDelegate<Func<TDelegate>>()();
        }

        private static RuntimeMethodHandle LdtokenOf(DynamicMethod target)
        {
            var maker = new DynamicMethod("GetHandle", typeof(RuntimeMethodHandle), Type.EmptyTypes);
            ILGenerator il = maker.GetILGenerator();
            il.Emit(OpCodes.Ldtoken, target);
            il.Emit(OpCodes.Ret);
            return maker.CreateDelegate<Func<RuntimeMethodHandle>>()();
        }

        [Fact]
        public void Ldftn_OpenStatic()
        {
            DynamicMethod add = CreateAdd();
            Func<int, int, int> d = CreateWithLdftn<Func<int, int, int>>(add);

            Assert.Equal(42, d(40, 2));
            Assert.Null(d.Target);
            Assert.Same(add, d.Method);
        }

        [Fact]
        public void Ldftn_OpenStatic_WithOwner()
        {
            DynamicMethod add = CreateAdd(typeof(DynamicMethodLdftnLdtokenTests));
            Func<int, int, int> d = CreateWithLdftn<Func<int, int, int>>(add);

            Assert.Equal(42, d(40, 2));
            Assert.Same(add, d.Method);
        }

        [Fact]
        public void Ldftn_ClosedOverFirstArgument()
        {
            var length = new DynamicMethod("LengthPlus", typeof(int), [typeof(string), typeof(int)]);
            ILGenerator il = length.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Callvirt, typeof(string).GetProperty(nameof(string.Length))!.GetMethod!);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Ret);

            Func<int, int> d = CreateWithLdftn<Func<int, int>>(length, "abc");

            Assert.Equal(4, d(1));
            Assert.Equal("abc", d.Target);
            Assert.Same(length, d.Method);
        }

        [Fact]
        public void Ldftn_FloatingPointArguments()
        {
            var divide = new DynamicMethod("Divide", typeof(double), [typeof(double), typeof(double)]);
            ILGenerator il = divide.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Div);
            il.Emit(OpCodes.Ret);

            Func<double, double, double> d = CreateWithLdftn<Func<double, double, double>>(divide);

            Assert.Equal(2.5, d(5.0, 2.0));
        }

        [Fact]
        public void Ldftn_ArgumentsOnTheStack()
        {
            Type[] parameters = [typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int)];
            var sum = new DynamicMethod("Sum", typeof(int), parameters);
            ILGenerator il = sum.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            for (short i = 1; i < parameters.Length; i++)
            {
                il.Emit(OpCodes.Ldarg, i);
                il.Emit(OpCodes.Ldc_I4, 1 << i);
                il.Emit(OpCodes.Mul);
                il.Emit(OpCodes.Add);
            }
            il.Emit(OpCodes.Ret);

            Func<int, int, int, int, int, int, int, int, int, int, int> d =
                CreateWithLdftn<Func<int, int, int, int, int, int, int, int, int, int, int>>(sum);

            Assert.Equal(1 + 2 + 4 + 8 + 16 + 32 + 64 + 128 + 256 + 512, d(1, 1, 1, 1, 1, 1, 1, 1, 1, 1));
            Assert.Equal(9 * 512, d(0, 0, 0, 0, 0, 0, 0, 0, 0, 9));
        }

        [Fact]
        public void Ldftn_NotFollowedByNewobj()
        {
            DynamicMethod add = CreateAdd();
            var maker = new DynamicMethod("Make", typeof(Func<int, int, int>), Type.EmptyTypes);
            ILGenerator il = maker.GetILGenerator();
            LocalBuilder pointer = il.DeclareLocal(typeof(IntPtr));
            il.Emit(OpCodes.Ldftn, add);
            il.Emit(OpCodes.Stloc, pointer);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ldloc, pointer);
            il.Emit(OpCodes.Newobj, typeof(Func<int, int, int>).GetConstructor([typeof(object), typeof(IntPtr)])!);
            il.Emit(OpCodes.Ret);

            Func<int, int, int> d = maker.CreateDelegate<Func<Func<int, int, int>>>()();

            Assert.Equal(42, d(40, 2));
            Assert.Same(add, d.Method);
        }

        [Fact]
        public void Ldvirtftn_IsNotRejectedByILGenerator()
        {
            // ILGenerator doesn't check the IL. DynamicMethods are static, so this is invalid IL and fails when it runs.
            var maker = new DynamicMethod("Make", typeof(IntPtr), Type.EmptyTypes);
            ILGenerator il = maker.GetILGenerator();
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ldvirtftn, CreateAdd());
            il.Emit(OpCodes.Ret);

            Func<IntPtr> make = maker.CreateDelegate<Func<IntPtr>>();
            Assert.ThrowsAny<Exception>(() => make());
        }

        [Fact]
        public void Ldtoken_HandleIsUsable()
        {
            DynamicMethod add = CreateAdd();
            RuntimeMethodHandle handle = LdtokenOf(add);

            Assert.NotEqual(IntPtr.Zero, handle.Value);
            Assert.Equal(handle, LdtokenOf(add));

            unsafe
            {
                var pointer = (delegate*<int, int, int>)handle.GetFunctionPointer();
                Assert.Equal(42, pointer(40, 2));
            }

            MethodBase? method = MethodBase.GetMethodFromHandle(handle);
            Assert.Same(add, method);
            Assert.Equal(42, method!.Invoke(null, [40, 2]));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (Func<int, int, int> Delegate, WeakReference Target) CreateDelegateToCollectibleTarget()
        {
            DynamicMethod add = CreateAdd();
            return (CreateWithLdftn<Func<int, int, int>>(add), new WeakReference(add));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (RuntimeMethodHandle Handle, WeakReference Target) CreateHandleToCollectibleTarget()
        {
            DynamicMethod add = CreateAdd();
            return (LdtokenOf(add), new WeakReference(add));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference CreateAndReleaseDelegate()
        {
            (Func<int, int, int> d, WeakReference target) = CreateDelegateToCollectibleTarget();
            Assert.Equal(42, d(40, 2));
            return target;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference CreateAndReleaseHandle()
        {
            (RuntimeMethodHandle handle, WeakReference target) = CreateHandleToCollectibleTarget();
            Assert.NotNull(MethodBase.GetMethodFromHandle(handle));
            return target;
        }

        // A collected DynamicMethod's MethodDesc goes back on a free list, so create some more to reuse it.
        private static void CollectAndCreateDynamicMethods()
        {
            for (int round = 0; round < 3; round++)
            {
                for (int i = 0; i < 4; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                for (int i = 0; i < 100; i++)
                {
                    var multiply = new DynamicMethod("Multiply", typeof(int), [typeof(int), typeof(int)]);
                    ILGenerator il = multiply.GetILGenerator();
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Ldarg_1);
                    il.Emit(OpCodes.Mul);
                    il.Emit(OpCodes.Ret);
                    Assert.Equal(2 * i, multiply.CreateDelegate<Func<int, int, int>>()(i, 2));
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported))]
        public void Ldftn_DelegateKeepsTargetAlive()
        {
            (Func<int, int, int> d, WeakReference target) = CreateDelegateToCollectibleTarget();

            CollectAndCreateDynamicMethods();

            Assert.True(target.IsAlive);
            Assert.Equal(42, d(40, 2));
            Assert.Same(target.Target, d.Method);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported))]
        public void Ldftn_TargetIsCollectedWithTheDelegate()
        {
            WeakReference target = CreateAndReleaseDelegate();

            CollectAndCreateDynamicMethods();

            Assert.False(target.IsAlive);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported))]
        public void Ldtoken_HandleKeepsTargetAlive()
        {
            (RuntimeMethodHandle handle, WeakReference target) = CreateHandleToCollectibleTarget();

            CollectAndCreateDynamicMethods();

            Assert.True(target.IsAlive);
            Assert.Same(target.Target, MethodBase.GetMethodFromHandle(handle));
            unsafe
            {
                Assert.Equal(42, ((delegate*<int, int, int>)handle.GetFunctionPointer())(40, 2));
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported))]
        public void Ldtoken_TargetIsCollectedWithTheHandle()
        {
            WeakReference target = CreateAndReleaseHandle();

            CollectAndCreateDynamicMethods();

            Assert.False(target.IsAlive);
        }
    }
}
