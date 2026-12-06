// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Xunit;

public class Test138591
{
    [Fact]
    public static void FailedTypeInitializationDoesNotRootCollectibleCallers()
    {
        AssertUnloaded(LoadInvokeAndUnload(0)); // Control: collectible code does not touch the failed type.
        AssertUnloaded(LoadInvokeAndUnload(1)); // Each access gets a new wrapper with the same inner exception.
        AssertUnloaded(LoadInvokeAndUnload(2)); // The wrapper is not cached; the original inner exception is preserved.
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadInvokeAndUnload(int mode)
    {
        Assembly sharedHelper = typeof(FailingType<>).Assembly;
        string testAssemblyPath = Assembly.GetExecutingAssembly().Location;

        var context = new SharedHelperLoadContext(sharedHelper);
        Assembly collectibleAssembly = context.LoadFromAssemblyPath(testAssemblyPath);
        Type callerType = collectibleAssembly.GetType(nameof(CollectibleCaller), throwOnError: true);
        MethodInfo run = callerType.GetMethod(nameof(CollectibleCaller.Run), BindingFlags.Public | BindingFlags.Static);
        int result = (int)run.Invoke(null, new object[] { mode });
        Assert.Equal(mode, result);

        var contextReference = new WeakReference(context, trackResurrection: true);
        context.Unload();
        return contextReference;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AssertUnloaded(WeakReference contextReference)
    {
        const int MaxCollections = 20;
        for (int i = 0; contextReference.IsAlive && i < MaxCollections; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        Assert.False(contextReference.IsAlive,
            $"Collectible AssemblyLoadContext remained alive after {MaxCollections} forced gen2 collections.");
    }

    private sealed class SharedHelperLoadContext : AssemblyLoadContext
    {
        private readonly Assembly _sharedHelper;

        public SharedHelperLoadContext(Assembly sharedHelper)
            : base(isCollectible: true)
        {
            _sharedHelper = sharedHelper;
        }

        protected override Assembly Load(AssemblyName assemblyName)
        {
            return assemblyName.Name == _sharedHelper.GetName().Name ? _sharedHelper : null;
        }
    }

    // This type is loaded from the test assembly inside the collectible ALC.
    // Its only non-framework dependency is explicitly shared from the default ALC.
    public static class CollectibleCaller
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Run(int mode)
        {
            if (mode == 0)
                return 0;

            if (mode == 1)
            {
                TypeInitializationException first = CaptureException();
                TypeInitializationException second = CaptureException();
                return HasExpectedInner(first) && HasExpectedInner(second) &&
                    !ReferenceEquals(first, second) &&
                    ReferenceEquals(first.InnerException, second.InnerException) ? 1 : 101;
            }

            if (mode == 2)
            {
                WeakReference[] weakReferences = CaptureExceptionAndInnerWeakly();
                WeakReference weakWrapper = weakReferences[0];
                WeakReference weakInner = weakReferences[1];

                ForceCollectionUntilDead(weakWrapper);
                if (weakWrapper.IsAlive)
                    return 102;

                object inner = weakInner.Target;
                if (inner == null)
                    return 103;

                TypeInitializationException recreated = CaptureException();
                return HasExpectedInner(recreated) &&
                    ReferenceEquals(inner, recreated.InnerException) ? 2 : 104;
            }

            return 105;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static TypeInitializationException CaptureException()
        {
            try
            {
                FailingType<int>.Touch();
            }
            catch (TypeInitializationException exception)
            {
                return exception;
            }

            throw new InvalidOperationException("The failing type unexpectedly initialized.");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference[] CaptureExceptionAndInnerWeakly()
        {
            TypeInitializationException exception = CaptureException();
            return new[]
            {
                new WeakReference(exception),
                new WeakReference(exception.InnerException)
            };
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ForceCollectionUntilDead(WeakReference weakReference)
        {
            const int MaxCollections = 20;
            for (int i = 0; weakReference.IsAlive && i < MaxCollections; i++)
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
            }
        }

        private static bool HasExpectedInner(TypeInitializationException exception)
        {
            return exception.InnerException is InvalidOperationException inner &&
                inner.InnerException is ArgumentException &&
                !string.IsNullOrEmpty(inner.StackTrace);
        }
    }
}
