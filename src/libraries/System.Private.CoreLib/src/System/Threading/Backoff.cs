// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace System.Threading
{
    internal static class Backoff
    {
        // We will use exponential backoff in rare cases when we need to change state atomically and cannot
        // make progress due to concurrent state changes by other threads.
        // While we cannot know the ideal amount of wait needed before making a successful attempt,
        // the exponential backoff will generally be not more than 2X worse than the perfect guess and
        // will do a lot less attempts than a simple retry. On multiprocessor machine fruitless attempts
        // will cause unnecessary sharing of the contended state which may make modifying the state more expensive.
        // To protect against degenerate cases we will cap the per-iteration wait to 2.2–4.4 microseconds.
        private const uint MaxExponentialBackoffBits = 7;

        internal static unsafe int Exponential(uint attempt)
        {
            if (attempt > 0)
            {
                attempt = Math.Min(attempt, MaxExponentialBackoffBits);
                // Hash the stack address for cheap jitter without maintaining random state.
                uint rand = (uint)&attempt * 2654435769u;
                // Set the high bit so the spin count falls in [2^(attempt - 1), 2^attempt).
                rand |= (1u << 31);
                uint spins = rand >> (byte)(32 - attempt);
                Thread.SpinWait((int)spins);
                return (int)spins;
            }

            return 0;
        }

        // Attempt 0 does not spin. Starting at attempt 1, the exclusive spin limit doubles from 2
        // until it reaches maxSpinsExclusive or the global cap, whichever is smaller.
        internal static unsafe int Exponential(uint attempt, uint maxSpinsExclusive)
        {
            Debug.Assert(maxSpinsExclusive >= 2);

            if (attempt > 0)
            {
                // Advance the stack-based seed on every attempt so the jitter varies even at the cap.
                uint rand = ((uint)&attempt + attempt) * 2654435769u;
                uint limit = Math.Min(1u << (int)Math.Min(attempt, MaxExponentialBackoffBits), maxSpinsExclusive);

                // Setting the high bit before scaling keeps the jittered spin count in [limit / 2, limit).
                int spins = (int)(((ulong)(rand | (1u << 31)) * limit) >> 32);
                Thread.SpinWait(spins);
                return spins;
            }

            return 0;
        }
    }
}
