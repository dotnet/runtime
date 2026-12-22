// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.


#ifndef TwoWayPipe_H
#define TwoWayPipe_H

#include "processdescriptor.h"

#ifdef HOST_UNIX
#define INVALID_PIPE -1
#else
#define INVALID_PIPE INVALID_HANDLE_VALUE
#endif

// This file contains definition of a simple IPC mechanism - bidirectional named pipe.
// It is implemented on top of two one-directional names pipes (fifos on UNIX)

// One Windows it is possible to ask OS to create a bidirectional pipe, but it is not the case on UNIX.
// In order to unify implementation we use two pipes on all systems.

// This all methods of this class are *NOT* thread safe: it is assumed the caller provides synchronization at a higher level.
class TwoWayPipe
{
public:
    enum State
    {
        NotInitialized,   // Object didn't create or connect to any pipes.
        Created,          // Server side of the pipe has been created, but didn't bind it to a client.
        ServerConnected,  // Server side of the pipe is connected to a client
        ClientConnected,  // Client side of the pipe is connected to a server.
    };

    TwoWayPipe()
        :m_state(NotInitialized),
        m_inboundPipe(INVALID_PIPE),
        m_outboundPipe(INVALID_PIPE)
#ifdef HOST_UNIX
        , m_clientLock(INVALID_PIPE)
        , m_publishLock(INVALID_PIPE)
        , m_targetPid(ProcessDescriptor::UNINITIALIZED_PID)
        , m_pendingInboundByte(-1)
#endif // HOST_UNIX
    {}


    ~TwoWayPipe()
    {
        Disconnect();
#ifdef HOST_UNIX
        CloseHandles();
#endif // HOST_UNIX
    }

    // Creates a server side of the pipe.
    // pd is used to create pipes names and uniquely identify the pipe on the machine.
    // true - success, false - failure (use GetLastError() for more details)
    bool CreateServer(const ProcessDescriptor& pd);

    // Connects to a previously opened server side of the pipe.
    // pd is used to locate the pipe on the machine.
    // true - success, false - failure (use GetLastError() for more details)
#ifdef HOST_UNIX
    bool Connect(const ProcessDescriptor& pd, bool (*shouldAbort)(void*), void* abortContext);
#else
    bool Connect(const ProcessDescriptor& pd);
#endif // HOST_UNIX

#ifdef HOST_UNIX
    // Initializes the target names without opening the pipes. Used to retain cleanup information after the
    // target exits, when its process descriptor can no longer be used to calculate the pipe names.
    bool SetTargetProcess(const ProcessDescriptor& pd);
#endif // HOST_UNIX

    // Waits for incoming client connections, assumes GetState() == Created
    // true - success, false - failure (use GetLastError() for more details)
    bool WaitForConnection();

    // Reads data from pipe. Returns number of bytes read or a negative number in case of an error.
    // use GetLastError() for more details
    int Read(void *buffer, DWORD bufferSize);

    // Writes data to pipe. Returns number of bytes written or a negative number in case of an error.
    // use GetLastError() for more details
    int Write(const void *data, DWORD dataSize);

    // Disconnects server or client side of the pipe.
    // true - success, false - failure (use GetLastError() for more details)
    bool Disconnect();

    State GetState()
    {
        return m_state;
    }

    // Used by debugger side (RS) to cleanup the target (LS) named pipes
    // and semaphores when the debugger detects the debuggee process  exited.
#ifdef HOST_UNIX
    bool CleanupTargetProcess(bool onlyIfSynchronized);

    // Forgets the FIFO descriptors without closing them, so the peer never observes EOF.
    void LeaveHandlesOpen()
    {
        m_inboundPipe = INVALID_PIPE;
        m_outboundPipe = INVALID_PIPE;
    }
#else
    void CleanupTargetProcess();
#endif // HOST_UNIX

private:

    State m_state;

#ifdef HOST_UNIX
    // Closes FIFO descriptors so the peer observes EOF. Disconnect() may run on another thread while the
    // owner is blocked on them, so it leaves the descriptors open; this helper is used on failed connects
    // and when the owning channel is destroyed.
    void CloseHandles();
    bool AcquireClientLock(bool *missing);
    bool AcquirePublishLock();
    bool IsClientConnectedToPublishedPipes() const;
    bool IsServerConnectedToPublishedPipes() const;

    int m_inboundPipe, m_outboundPipe, m_clientLock, m_publishLock; // FIFO descriptors and per-target locks
    DWORD m_targetPid;
    int m_pendingInboundByte; // byte read while probing a legacy server for a writer, or -1
    char m_inPipeName[MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH];   // filename of the inbound pipe
    char m_outPipeName[MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH];  // filename of the outbound pipe
    char m_clientLockName[MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH];
    char m_publishLockName[MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH];

#else
    // Connects to a one sided pipe previously created by CreateOneWayPipe.
    // In order to successfully connect id and inbound flag should be the same.
    HANDLE OpenOneWayPipe(DWORD id, bool inbound);

    // Creates a one way pipe, id and inboud flag are used for naming.
    // Created pipe is supposed to be connected to by OpenOneWayPipe.
    HANDLE CreateOneWayPipe(DWORD id, bool inbound);

    HANDLE m_inboundPipe, m_outboundPipe; //two one sided pipes used for communication
#endif //HOST_UNIX
};

#endif //TwoWayPipe_H
