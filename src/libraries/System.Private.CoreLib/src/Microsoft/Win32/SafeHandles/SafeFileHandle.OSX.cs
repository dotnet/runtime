// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;

namespace Microsoft.Win32.SafeHandles
{
    public sealed partial class SafeFileHandle
    {
        // not using bool? as it's not thread safe
        private NullableBool _isFifo /* = NullableBool.Undefined */;

        // On macOS, kqueue doesn't signal end-of-file for a fifo: when all writers have closed
        // the fifo and no data remains buffered, no readiness event is delivered.  A read
        // operation on such a fifo waits for an event that never arrives.  We perform fifo
        // operations on the ThreadPool instead, so that EOF is discovered by performing the read.
        private bool IsMacOSFifo
        {
            get
            {
                if (Type != FileHandleType.Pipe)
                {
                    return false;
                }

                NullableBool isFifo = _isFifo;
                if (isFifo == NullableBool.Undefined)
                {
                    if (Interop.Sys.Fcntl.PipeIsFifo(this, out bool fifo) != 0)
                    {
                        throw Interop.GetExceptionForIoErrno(Interop.Sys.GetLastErrorInfo());
                    }

                    _isFifo = isFifo = fifo ? NullableBool.True : NullableBool.False;
                }

                return isFifo == NullableBool.True;
            }
        }
    }
}
