// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Threading
{
    internal readonly struct ThreadPoolCallbackWrapper
    {
        public Thread CurrentThread { get; private init; }

        public static ThreadPoolCallbackWrapper Enter()
        {
            Thread currentThread = Thread.CurrentThread;
            if (!currentThread.IsThreadPoolThread)
            {
                currentThread.IsThreadPoolThread = true;
#if TARGET_WINDOWS
                // when using the Windows Threadpool, this is needed to increment the ThreadCount
                ThreadPool.InitializeForThreadPoolThread();
#endif
            }
            return new ThreadPoolCallbackWrapper
            {
                CurrentThread = currentThread,
            };
        }

        public void Exit(bool resetThread = true)
        {
            if (resetThread)
            {
                CurrentThread.ResetThreadPoolThread();
            }
        }
    }
}
