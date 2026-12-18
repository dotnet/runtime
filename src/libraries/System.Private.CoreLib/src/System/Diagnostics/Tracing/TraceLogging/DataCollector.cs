// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace System.Diagnostics.Tracing
{
    /// <summary>
    /// TraceLogging: This is the implementation of the DataCollector
    /// functionality. To enable safe access to the DataCollector from
    /// untrusted code, there is one thread-local instance of this structure
    /// per thread. The instance must be Enabled before any data is written to
    /// it. The instance must be Finished before the data is passed to
    /// EventWrite. The instance must be Disabled before the arrays referenced
    /// by the pointers are freed or unpinned.
    /// </summary>
    internal struct DataCollector
    {
        [ThreadStatic]
        internal static DataCollector ThreadInstance;

        private unsafe byte* scratchEnd;
        private unsafe EventSource.EventData* datasEnd;
        private unsafe GCHandle* pinsEnd;
        private unsafe EventSource.EventData* datasStart;
        private unsafe byte* scratch;
        private unsafe EventSource.EventData* datas;
        private unsafe GCHandle* pins;
        private byte[]? buffer;
        private int bufferPos;
        private int bufferNesting;          // We may merge many fields int a single blob.   If we are doing this we increment this.
        private bool writingScalars;

        internal unsafe void Enable(
            byte* scratch,
            int scratchSize,
            EventSource.EventData* datas,
            int dataCount,
            GCHandle* pins,
            int pinCount)
        {
            // SAFETY: To be audited
            unsafe
            {
                this.datasStart = datas;
                this.scratchEnd = scratch + scratchSize;
                this.datasEnd = datas + dataCount;
                this.pinsEnd = pins + pinCount;
                this.scratch = scratch;
                this.datas = datas;
                this.pins = pins;
            }
            this.writingScalars = false;
        }

        internal void Disable()
        {
            this = default;
        }

        /// <summary>
        /// Completes the list of scalars. Finish must be called before the data
        /// descriptor array is passed to EventWrite.
        /// </summary>
        /// <returns>
        /// A pointer to the next unused data descriptor, or datasEnd if they were
        /// all used. (Descriptors may be unused if a string or array was null.)
        /// </returns>
        internal unsafe EventSource.EventData* Finish()
        {
            this.ScalarsEnd();
            // SAFETY: To be audited
            unsafe
            {
                return this.datas;
            }
        }

        internal unsafe void AddScalar(void* value, int size)
        {
            var pb = (byte*)value;
            if (this.bufferNesting == 0)
            {
                byte* scratchOld;
                // SAFETY: To be audited
                unsafe
                {
                    scratchOld = this.scratch;
                }
                byte* scratchNew = scratchOld + size;
                // SAFETY: To be audited
                unsafe
                {
                    if (this.scratchEnd < scratchNew)
                    {
                        throw new IndexOutOfRangeException(SR.EventSource_AddScalarOutOfRange);
                    }
                }

                this.ScalarsBegin();
                // SAFETY: To be audited
                unsafe
                {
                    this.scratch = scratchNew;
                }

                for (int i = 0; i != size; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        scratchOld[i] = pb[i];
                    }
                }
            }
            else
            {
                int oldPos = this.bufferPos;
                this.bufferPos = checked(this.bufferPos + size);
                this.EnsureBuffer();
                Debug.Assert(buffer != null);

                for (int i = 0; i != size; i++, oldPos++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        this.buffer[oldPos] = pb[i];
                    }
                }
            }
        }

        internal void AddBinary(string? value, int size)
        {
            if (size > ushort.MaxValue)
            {
                size = ushort.MaxValue - 1;
            }

            if (this.bufferNesting != 0)
            {
                this.EnsureBuffer(size + 2);
            }

            // SAFETY: To be audited
            unsafe
            {
                this.AddScalar(&size, 2);
            }

            if (size != 0)
            {
                if (this.bufferNesting == 0)
                {
                    this.ScalarsEnd();
                    this.PinArray(value, size);
                }
                else
                {
                    int oldPos = this.bufferPos;
                    this.bufferPos = checked(this.bufferPos + size);
                    this.EnsureBuffer();
                    Debug.Assert(buffer != null);

                    fixed (void* p = value)
                    {
                        Marshal.Copy((IntPtr)p, buffer, oldPos, size);
                    }
                }
            }
        }

        internal void AddNullTerminatedString(string? value)
        {
            // Treat null strings as empty strings.
            value ??= string.Empty;

            // Calculate the size of the string including the trailing NULL char.
            // Don't use value.Length here because string allows for embedded NULL characters.
            int nullCharIndex = value.IndexOf((char)0);
            if (nullCharIndex < 0)
            {
                nullCharIndex = value.Length;
            }
            int size = (nullCharIndex + 1) * 2;

            if (this.bufferNesting != 0)
            {
                this.EnsureBuffer(size);
            }

            if (this.bufferNesting == 0)
            {
                this.ScalarsEnd();
                this.PinArray(value, size);
            }
            else
            {
                int oldPos = this.bufferPos;
                this.bufferPos = checked(this.bufferPos + size);
                this.EnsureBuffer();
                Debug.Assert(buffer != null);

                fixed (void* p = value)
                {
                    Marshal.Copy((IntPtr)p, buffer, oldPos, size);
                }
            }
        }

        internal void AddBinary(Array value, int size)
        {
            this.AddArray(value, size, 1);
        }

        internal void AddArray(Array? value, int length, int itemSize)
        {
            if (length > ushort.MaxValue)
            {
                length = ushort.MaxValue;
            }

            int size = checked(length * itemSize);
            if (this.bufferNesting != 0)
            {
                this.EnsureBuffer(size + 2);
            }

            // SAFETY: To be audited
            unsafe
            {
                this.AddScalar(&length, 2);
            }

            if (length != 0)
            {
                if (this.bufferNesting == 0)
                {
                    this.ScalarsEnd();
                    this.PinArray(value, size);
                }
                else
                {
                    int oldPos = this.bufferPos;
                    this.bufferPos = checked(this.bufferPos + size);
                    this.EnsureBuffer();
                    Debug.Assert(value != null && buffer != null);
                    Buffer.BlockCopy(value, 0, this.buffer, oldPos, size);
                }
            }
        }

        /// <summary>
        /// Marks the start of a non-blittable array or enumerable.
        /// </summary>
        /// <returns>Bookmark to be passed to EndBufferedArray.</returns>
        internal int BeginBufferedArray()
        {
            this.BeginBuffered();
            this.bufferPos += 2; // Reserve space for the array length (filled in by EndEnumerable)
            return this.bufferPos;
        }

        /// <summary>
        /// Marks the end of a non-blittable array or enumerable.
        /// </summary>
        /// <param name="bookmark">The value returned by BeginBufferedArray.</param>
        /// <param name="count">The number of items in the array.</param>
        internal void EndBufferedArray(int bookmark, int count)
        {
            this.EnsureBuffer();
            Debug.Assert(buffer != null);
            this.buffer[bookmark - 2] = unchecked((byte)count);
            this.buffer[bookmark - 1] = unchecked((byte)(count >> 8));
            this.EndBuffered();
        }

        /// <summary>
        /// Marks the start of dynamically-buffered data.
        /// </summary>
        internal void BeginBuffered()
        {
            this.ScalarsEnd();
            this.bufferNesting++;
        }

        /// <summary>
        /// Marks the end of dynamically-buffered data.
        /// </summary>
        internal void EndBuffered()
        {
            this.bufferNesting--;

            if (this.bufferNesting == 0)
            {
                /*
                TODO (perf): consider coalescing adjacent buffered regions into a
                single buffer, similar to what we're already doing for adjacent
                scalars. In addition, if a type contains a buffered region adjacent
                to a blittable array, and the blittable array is small, it would be
                more efficient to buffer the array instead of pinning it.
                */

                this.EnsureBuffer();
                Debug.Assert(buffer != null);
                this.PinArray(this.buffer, this.bufferPos);
                this.buffer = null;
                this.bufferPos = 0;
            }
        }

        private void EnsureBuffer()
        {
            int required = this.bufferPos;
            if (this.buffer == null || this.buffer.Length < required)
            {
                this.GrowBuffer(required);
            }
        }

        private void EnsureBuffer(int additionalSize)
        {
            int required = this.bufferPos + additionalSize;
            if (this.buffer == null || this.buffer.Length < required)
            {
                this.GrowBuffer(required);
            }
        }

        private void GrowBuffer(int required)
        {
            int newSize = this.buffer == null ? 64 : this.buffer.Length;

            do
            {
                newSize *= 2;
            }
            while (newSize < required);

            Array.Resize(ref this.buffer, newSize);
        }

        private void PinArray(object? value, int size)
        {
            GCHandle* pinsTemp;
            // SAFETY: To be audited
            unsafe
            {
                pinsTemp = this.pins;
            }
            // SAFETY: To be audited
            unsafe
            {
                if (this.pinsEnd <= pinsTemp)
                {
                    throw new IndexOutOfRangeException(SR.EventSource_PinArrayOutOfRange);
                }
            }

            EventSource.EventData* datasTemp;
            // SAFETY: To be audited
            unsafe
            {
                datasTemp = this.datas;
            }
            // SAFETY: To be audited
            unsafe
            {
                if (this.datasEnd <= datasTemp)
                {
                    throw new IndexOutOfRangeException(SR.EventSource_DataDescriptorsOutOfRange);
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                this.pins = pinsTemp + 1;
                this.datas = datasTemp + 1;

                *pinsTemp = GCHandle.Alloc(value, GCHandleType.Pinned);
                datasTemp->DataPointer = pinsTemp->AddrOfPinnedObject();
                datasTemp->m_Size = size;
            }
        }

        private void ScalarsBegin()
        {
            if (!this.writingScalars)
            {
                EventSource.EventData* datasTemp;
                // SAFETY: To be audited
                unsafe
                {
                    datasTemp = this.datas;
                }
                // SAFETY: To be audited
                unsafe
                {
                    if (this.datasEnd <= datasTemp)
                    {
                        throw new IndexOutOfRangeException(SR.EventSource_DataDescriptorsOutOfRange);
                    }
                }

                // SAFETY: To be audited
                unsafe
                {
                    datasTemp->DataPointer = (IntPtr)this.scratch;
                }
                this.writingScalars = true;
            }
        }

        private void ScalarsEnd()
        {
            if (this.writingScalars)
            {
                // SAFETY: To be audited
                unsafe
                {
                    EventSource.EventData* datasTemp = this.datas;
                    datasTemp->m_Size = checked((int)(this.scratch - (byte*)datasTemp->m_Ptr));
                    this.datas = datasTemp + 1;
                }
                this.writingScalars = false;
            }
        }
    }
}
