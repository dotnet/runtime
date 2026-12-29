// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <pal.h>
#include "volatile.h"
#include <stdio.h>
#include <string.h>
#include <unistd.h>
#include <fcntl.h>
#ifndef TARGET_WASI
#include <sys/file.h>
#endif // !TARGET_WASI
#include <sys/types.h>
#include <sys/stat.h>
#include <signal.h>
#include <limits.h>
#include <minipal/time.h>
#include <pal_assert.h>
#include "twowaypipe.h"

#ifdef TARGET_WASI
static inline int mkfifo(const char *path, mode_t mode) { (void)path; (void)mode; errno = ENOTSUP; return -1; }
#endif

// The server publishes the next FIFO pair by renaming temporary FIFOs into place. Replacing the names
// without unlinking them first keeps "-in" available during normal handoff for dbgshim's startup check.
// Clients that honor the transport locks cannot select a mixed pair during publication. Older clients
// don't take those locks and can still race with a handoff.

static constexpr char TempPipeSuffix[] = ".next";
static constexpr size_t TempPipeNameLength = MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH + sizeof(TempPipeSuffix) - 1;

// Pipe names stored for use in AbortPipeServerImpl() and for publishing new pairs.
static char s_serverInPipeName[MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH];
static char s_serverOutPipeName[MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH];
static char s_serverInPipeTempName[TempPipeNameLength];
static char s_serverOutPipeTempName[TempPipeNameLength];
static char s_serverClientLockName[MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH];
static char s_serverPublishLockName[MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH];
static int s_serverPublishLock = INVALID_PIPE;
static sig_atomic_t s_serverAbortRequested = 0;

// Identity of the FIFOs published under the pipe names, while no client has connected to them. Only accessed
// by the thread that creates and connects the server pipe.
static bool s_publishedInValid = false;
static bool s_publishedOutValid = false;
static dev_t s_publishedInDev, s_publishedOutDev;
static ino_t s_publishedInIno, s_publishedOutIno;

static void UnlinkServerPipeNames()
{
    unlink(s_serverInPipeName);
    unlink(s_serverOutPipeName);
    unlink(s_serverInPipeTempName);
    unlink(s_serverOutPipeTempName);
    unlink(s_serverClientLockName);
    unlink(s_serverPublishLockName);
}

// Cleans up the named pipe connection so no tmp files are left behind. Does only
// the minimum and must be safe to call at any time. Called during PAL ExitProcess,
// TerminateProcess and for unhandled native exceptions and asserts.
static void AbortPipeServerImpl()
{
    // IMPORTANT NOTE: This function must not call any signal unsafe functions
    // since it is called from signal handlers.
    // That includes ASSERT and TRACE macros.
    VolatileStore(&s_serverAbortRequested, (sig_atomic_t)1);
    // Remove the FIFO names before the lock files so a client cannot mistake a stopped server for a
    // legacy server and connect to a still-published FIFO.
    UnlinkServerPipeNames();
}

// Defined here and extern-declared in dbgtransportsession.h for use by Debugger::CleanupTransportSocket().
void (*g_pfnAbortTransportCallback)(void) = nullptr;

static bool GetTempPipeName(char (&tempName)[TempPipeNameLength], const char *name)
{
    int length = snprintf(tempName, sizeof(tempName), "%s%s", name, TempPipeSuffix);
    return length > 0 && static_cast<size_t>(length) < sizeof(tempName);
}

static bool GetPipeNameFromBase(char *name, const char *base, const char *suffix)
{
    int length = snprintf(name, MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH, "%s%s", base, suffix);
    return length > 0 && static_cast<size_t>(length) < MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH;
}

static bool CreateFifo(const char *name, struct stat *fifoStat)
{
    unlink(name);
    if (mkfifo(name, S_IRWXU) == -1)
    {
        return false;
    }

    if (lstat(name, fifoStat) == -1)
    {
        unlink(name);
        return false;
    }

    return true;
}

static bool IsPublishedFifo(const char *name, dev_t dev, ino_t ino)
{
    struct stat fifoStat;
    return lstat(name, &fifoStat) == 0 && S_ISFIFO(fifoStat.st_mode) && fifoStat.st_dev == dev && fifoStat.st_ino == ino;
}

static bool IsSameNamedFifo(int fd, const char *name)
{
    struct stat fdStat, nameStat;
    bool matches = fstat(fd, &fdStat) == 0 && S_ISFIFO(fdStat.st_mode) &&
        lstat(name, &nameStat) == 0 && S_ISFIFO(nameStat.st_mode) &&
        fdStat.st_dev == nameStat.st_dev && fdStat.st_ino == nameStat.st_ino;
    return matches;
}

static bool IsDifferentNamedFifo(int fd, const char *name)
{
    struct stat fdStat, nameStat;
    return fstat(fd, &fdStat) == 0 && S_ISFIFO(fdStat.st_mode) &&
        lstat(name, &nameStat) == 0 && S_ISFIFO(nameStat.st_mode) &&
        (fdStat.st_dev != nameStat.st_dev || fdStat.st_ino != nameStat.st_ino);
}

static bool IsSameNamedLockFile(int fd, const char *name)
{
    struct stat fdStat, nameStat;
    return fstat(fd, &fdStat) == 0 && S_ISREG(fdStat.st_mode) &&
        lstat(name, &nameStat) == 0 && S_ISREG(nameStat.st_mode) &&
        fdStat.st_dev == nameStat.st_dev && fdStat.st_ino == nameStat.st_ino;
}

// A legacy server in resync sends its first message as soon as it connects, so the probe can read real
// data. That also proves a writer exists; the byte is returned in pendingByte for TwoWayPipe::Read().
static bool WaitForPipeWriter(int fd, bool (*shouldAbort)(void*), void* abortContext, int *pendingByte)
{
    for (uint32_t waitedMilliseconds = 0; waitedMilliseconds < 5000; waitedMilliseconds += 10)
    {
        if (shouldAbort != nullptr && shouldAbort(abortContext))
            return false;

        unsigned char byte;
        ssize_t result = read(fd, &byte, 1);
        if (result == -1 && (errno == EAGAIN || errno == EWOULDBLOCK))
            return true;
        if (result == 1)
        {
            *pendingByte = byte;
            return true;
        }
        if (result != 0 && !(result == -1 && errno == EINTR))
            return false;

        minipal_sleep(10);
    }

    return false;
}

static int InitializeServerLockFile(const char *name)
{
#ifdef TARGET_WASI
    (void)name;
    return INVALID_PIPE;
#else
    int flags = O_CREAT | O_EXCL | O_RDWR | O_CLOEXEC;
#ifdef O_NOFOLLOW
    flags |= O_NOFOLLOW;
#endif
    int fd = open(name, flags, S_IRUSR | S_IWUSR);
    if (fd == INVALID_PIPE && errno == EEXIST)
    {
        flags = O_RDWR | O_CLOEXEC;
#ifdef O_NOFOLLOW
        flags |= O_NOFOLLOW;
#endif
        fd = open(name, flags);
    }
    if (fd == INVALID_PIPE)
        return INVALID_PIPE;

    struct stat fdStat, pathStat;
    if (fstat(fd, &fdStat) != 0 || lstat(name, &pathStat) != 0 ||
        !S_ISREG(fdStat.st_mode) || !S_ISREG(pathStat.st_mode) ||
        fdStat.st_dev != pathStat.st_dev || fdStat.st_ino != pathStat.st_ino ||
        fdStat.st_uid != geteuid() || fchmod(fd, S_IRUSR | S_IWUSR) != 0)
    {
        close(fd);
        return INVALID_PIPE;
    }

    return fd;
#endif // TARGET_WASI
}

static int OpenLockFile(const char *name, bool *missing)
{
    if (missing != nullptr)
        *missing = false;
#ifdef TARGET_WASI
    (void)name;
    errno = ENOTSUP;
    return INVALID_PIPE;
#else
    int flags = O_RDWR | O_CLOEXEC;
#ifdef O_NOFOLLOW
    flags |= O_NOFOLLOW;
#endif
    int fd = open(name, flags);
    if (fd == INVALID_PIPE)
    {
        if (missing != nullptr && errno == ENOENT)
            *missing = true;
        return INVALID_PIPE;
    }

    struct stat fdStat, pathStat;
    if (fstat(fd, &fdStat) != 0 || lstat(name, &pathStat) != 0 ||
        !S_ISREG(fdStat.st_mode) || !S_ISREG(pathStat.st_mode) ||
        fdStat.st_dev != pathStat.st_dev || fdStat.st_ino != pathStat.st_ino)
    {
        close(fd);
        return INVALID_PIPE;
    }

    return fd;
#endif // TARGET_WASI
}

static int OpenLockedFile(const char *name, int operation, bool *missing = nullptr)
{
#ifdef TARGET_WASI
    (void)name;
    (void)operation;
    if (missing != nullptr)
        *missing = false;
    errno = ENOTSUP;
    return INVALID_PIPE;
#else
    int fd = OpenLockFile(name, missing);
    if (fd == INVALID_PIPE)
        return INVALID_PIPE;

    struct stat pathStat;
    struct stat fdStat;
    if (flock(fd, operation) != 0 || fstat(fd, &fdStat) != 0 || lstat(name, &pathStat) != 0 ||
        fdStat.st_dev != pathStat.st_dev || fdStat.st_ino != pathStat.st_ino)
    {
        close(fd);
        return INVALID_PIPE;
    }

    return fd;
#endif // TARGET_WASI
}

// Builds a new FIFO under the temporary name and atomically replaces the pipe name with it.
static bool PublishFifo(const char *tempName, const char *name, dev_t *dev, ino_t *ino)
{
    struct stat fifoStat;
    if (!CreateFifo(tempName, &fifoStat))
    {
        return false;
    }

    if (rename(tempName, name) == -1)
    {
        unlink(tempName);
        return false;
    }

    *dev = fifoStat.st_dev;
    *ino = fifoStat.st_ino;
    return true;
}

// Makes the pipe names refer to FIFOs that no client has connected to, publishing new ones where needed.
// The caller holds the publication lock so clients cannot open a mixed pair during the two renames.
static bool PublishServerPipesLocked()
{
    if (VolatileLoad(&s_serverAbortRequested))
    {
        return false;
    }

    if (!s_publishedInValid || !IsPublishedFifo(s_serverInPipeName, s_publishedInDev, s_publishedInIno))
    {
        // "-out" must belong to the same generation as "-in".
        s_publishedInValid = false;
        s_publishedOutValid = false;

        // Publish "-in" first. Clients open "-in" first and block until the server opens it, which only
        // happens after "-out" has been published as well.
        if (!PublishFifo(s_serverInPipeTempName, s_serverInPipeName, &s_publishedInDev, &s_publishedInIno))
        {
            return false;
        }

        s_publishedInValid = true;
    }

    if (!s_publishedOutValid || !IsPublishedFifo(s_serverOutPipeName, s_publishedOutDev, s_publishedOutIno))
    {
        s_publishedOutValid = false;
        if (!PublishFifo(s_serverOutPipeTempName, s_serverOutPipeName, &s_publishedOutDev, &s_publishedOutIno))
        {
            return false;
        }

        s_publishedOutValid = true;
    }

    return true;
}

static bool PublishServerPipes()
{
#ifdef TARGET_WASI
    return false;
#else
    while (!VolatileLoad(&s_serverAbortRequested))
    {
        if (s_serverPublishLock == INVALID_PIPE)
        {
            s_serverPublishLock = InitializeServerLockFile(s_serverPublishLockName);
            if (s_serverPublishLock == INVALID_PIPE)
                break;
        }

        uint32_t delayMilliseconds = 10;
        while (flock(s_serverPublishLock, LOCK_EX | LOCK_NB) != 0)
        {
            if (VolatileLoad(&s_serverAbortRequested))
            {
                UnlinkServerPipeNames();
                close(s_serverPublishLock);
                s_serverPublishLock = INVALID_PIPE;
                return false;
            }
            if (errno != EWOULDBLOCK && errno != EAGAIN && errno != EINTR)
                return false;

            minipal_sleep(delayMilliseconds);
            if (delayMilliseconds < 250)
                delayMilliseconds = delayMilliseconds > 125 ? 250 : delayMilliseconds * 2;
        }

        // A dead target's debugger may have unlinked the lock after this process opened it. Never publish
        // under an orphaned lock inode; reopen the named lock and recreate the client lock before publishing.
        if (!IsSameNamedLockFile(s_serverPublishLock, s_serverPublishLockName))
        {
            (void)flock(s_serverPublishLock, LOCK_UN);
            close(s_serverPublishLock);
            s_serverPublishLock = INVALID_PIPE;
            continue;
        }

        int clientLock = INVALID_PIPE;
        if (!VolatileLoad(&s_serverAbortRequested))
            clientLock = InitializeServerLockFile(s_serverClientLockName);
        if (clientLock != INVALID_PIPE)
            close(clientLock);

        bool published = !VolatileLoad(&s_serverAbortRequested) && clientLock != INVALID_PIPE && PublishServerPipesLocked();
        if (VolatileLoad(&s_serverAbortRequested))
        {
            UnlinkServerPipeNames();
            s_publishedInValid = false;
            s_publishedOutValid = false;
            published = false;
        }

        bool unlocked = flock(s_serverPublishLock, LOCK_UN) == 0;
        if (VolatileLoad(&s_serverAbortRequested))
        {
            close(s_serverPublishLock);
            s_serverPublishLock = INVALID_PIPE;
        }
        return published && unlocked;
    }

    if (VolatileLoad(&s_serverAbortRequested))
    {
        UnlinkServerPipeNames();
        if (s_serverPublishLock != INVALID_PIPE)
        {
            close(s_serverPublishLock);
            s_serverPublishLock = INVALID_PIPE;
        }
    }
    return false;
#endif // TARGET_WASI
}

// Creates a server side of the pipe.
// Id is used to create pipes names and uniquely identify the pipe on the machine.
// true - success, false - failure (use GetLastError() for more details)
bool TwoWayPipe::CreateServer(const ProcessDescriptor& pd)
{
    _ASSERTE(m_state == NotInitialized);
    if (m_state != NotInitialized)
        return false;

    // Keep a static copy so AbortPipeServerImpl() can unlink them without going through
    // the TwoWayPipe instance, which may be concurrently updated by the worker thread.
    // Only do this the first time CreateServer() is called; subsequent calls use the
    // same names, so the static buffers remain valid.
    if (g_pfnAbortTransportCallback == nullptr)
    {
        char baseName[MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH];
        if (!GetTransportPipeName(baseName, pd.m_Pid, pd.m_ApplicationGroupId, "") ||
            !GetPipeNameFromBase(m_inPipeName, baseName, "in") ||
            !GetPipeNameFromBase(m_outPipeName, baseName, "out") ||
            !GetPipeNameFromBase(s_serverPublishLockName, baseName, "pg") ||
            !GetPipeNameFromBase(s_serverClientLockName, baseName, "lk") ||
            !GetTempPipeName(s_serverInPipeTempName, m_inPipeName) ||
            !GetTempPipeName(s_serverOutPipeTempName, m_outPipeName))
        {
            return false;
        }

        s_serverPublishLock = InitializeServerLockFile(s_serverPublishLockName);
        if (s_serverPublishLock == INVALID_PIPE)
        {
            return false;
        }

        int clientLock = InitializeServerLockFile(s_serverClientLockName);
        if (clientLock == INVALID_PIPE)
        {
            close(s_serverPublishLock);
            s_serverPublishLock = INVALID_PIPE;
            return false;
        }
        close(clientLock);

        memcpy(s_serverInPipeName, m_inPipeName, sizeof(s_serverInPipeName));
        memcpy(s_serverOutPipeName, m_outPipeName, sizeof(s_serverOutPipeName));
        VolatileStore(&g_pfnAbortTransportCallback, static_cast<void(*)(void)>(AbortPipeServerImpl));
    }
    else
    {
        memcpy(m_inPipeName, s_serverInPipeName, sizeof(m_inPipeName));
        memcpy(m_outPipeName, s_serverOutPipeName, sizeof(m_outPipeName));
    }

    // Listen on the FIFOs published by an earlier call or connection if they are still in place, since a
    // client may already be waiting on them. Otherwise publish new ones.
    if (!PublishServerPipes())
    {
        return false;
    }

    m_state = Created;
    return true;
}

// Connects to a previously opened server side of the pipe.
// Id is used to locate the pipe on the machine.
// true - success, false - failure (use GetLastError() for more details)
bool TwoWayPipe::Connect(const ProcessDescriptor& pd, bool (*shouldAbort)(void*), void* abortContext)
{
    _ASSERTE(m_state == NotInitialized);
    if (m_state != NotInitialized)
        return false;

    if (!SetTargetProcess(pd))
    {
        return false;
    }
    bool legacyServer = false;
    bool clientLockMissing = false;
    if (!AcquireClientLock(&clientLockMissing))
    {
        if (!clientLockMissing)
            return false;

        struct stat publishLockStat;
        if (lstat(m_publishLockName, &publishLockStat) == 0 || errno != ENOENT)
            return false;

        // Older runtimes don't publish lock files or rotate their FIFOs after accepting a client.
        legacyServer = true;
    }
    if (!legacyServer && !AcquirePublishLock())
    {
        CloseHandles();
        return false;
    }
    if (!legacyServer && !IsSameNamedLockFile(m_clientLock, m_clientLockName))
    {
        CloseHandles();
        return false;
    }

    // Open nonblocking so an exited target or generation change cannot strand the transport thread.
    // Open the target's "-in" first, as the server does, then its "-out".
    m_outboundPipe = open(m_outPipeName, O_WRONLY | O_NONBLOCK | O_CLOEXEC);
    if (m_outboundPipe == INVALID_PIPE)
    {
        CloseHandles();
        return false;
    }

    m_inboundPipe = open(m_inPipeName, O_RDONLY | O_NONBLOCK | O_CLOEXEC);
    if (m_inboundPipe == INVALID_PIPE)
    {
        CloseHandles();
        return false;
    }

    if (legacyServer)
    {
        struct stat lockStat;
        if (lstat(m_clientLockName, &lockStat) == 0 || errno != ENOENT ||
            lstat(m_publishLockName, &lockStat) == 0 || errno != ENOENT)
        {
            CloseHandles();
            return false;
        }
    }

    // The two FIFO names are replaced separately. Reject a mixed-generation pair instead of keeping one end
    // of an old generation while the other end waits for the server to service a different generation.
    if (!IsClientConnectedToPublishedPipes())
    {
        CloseHandles();
        return false;
    }

    // A nonblocking read returns EOF until the server opens its writer. Unlike poll(), an EAGAIN
    // result proves that a writer exists even on platforms which don't report an initial POLLHUP.
    if (legacyServer && !WaitForPipeWriter(m_inboundPipe, shouldAbort, abortContext, &m_pendingInboundByte))
    {
        CloseHandles();
        return false;
    }

    int flags = fcntl(m_outboundPipe, F_GETFL);
    if (flags == -1 || fcntl(m_outboundPipe, F_SETFL, flags & ~O_NONBLOCK) == -1)
    {
        CloseHandles();
        return false;
    }

    flags = fcntl(m_inboundPipe, F_GETFL);
    if (flags == -1 || fcntl(m_inboundPipe, F_SETFL, flags & ~O_NONBLOCK) == -1)
    {
        CloseHandles();
        return false;
    }

    if (legacyServer)
    {
        m_state = ClientConnected;
        return true;
    }

    close(m_publishLock);
    m_publishLock = INVALID_PIPE;

    // The server publishes the next FIFO generation after it has opened both ends of this connection.
    // Keep this client exclusive until both replacement FIFOs are visible under the publication lock.
    bool nextGenerationPublished = false;
    for (uint32_t waitedMilliseconds = 0; waitedMilliseconds < 5000; waitedMilliseconds += 10)
    {
        if (shouldAbort != nullptr && shouldAbort(abortContext))
            break;

        if (AcquirePublishLock())
        {
            if (!IsSameNamedLockFile(m_clientLock, m_clientLockName))
            {
                CloseHandles();
                return false;
            }
            nextGenerationPublished = IsDifferentNamedFifo(m_outboundPipe, m_outPipeName) &&
                IsDifferentNamedFifo(m_inboundPipe, m_inPipeName);
            close(m_publishLock);
            m_publishLock = INVALID_PIPE;
            if (nextGenerationPublished)
                break;
        }

        minipal_sleep(10);
    }

    if (!nextGenerationPublished)
    {
        CloseHandles();
        return false;
    }

    close(m_clientLock);
    m_clientLock = INVALID_PIPE;
    m_state = ClientConnected;
    return true;

}

bool TwoWayPipe::SetTargetProcess(const ProcessDescriptor& pd)
{
    _ASSERTE(m_state == NotInitialized);
    if (m_state != NotInitialized)
        return false;

    char baseName[MAX_DEBUGGER_TRANSPORT_PIPE_NAME_LENGTH];
    if (!GetTransportPipeName(baseName, pd.m_Pid, pd.m_ApplicationGroupId, ""))
        return false;

    m_targetPid = pd.m_Pid;
    // "in" and "out" are switched deliberately, because we're on the client.
    return GetPipeNameFromBase(m_inPipeName, baseName, "out") &&
        GetPipeNameFromBase(m_outPipeName, baseName, "in") &&
        GetPipeNameFromBase(m_clientLockName, baseName, "lk") &&
        GetPipeNameFromBase(m_publishLockName, baseName, "pg");
}

bool TwoWayPipe::AcquireClientLock(bool *missing)
{
#ifdef TARGET_WASI
    *missing = false;
    errno = ENOTSUP;
    return false;
#else
    // The lock file remains in place while the server is alive. Unlinking it earlier could let two clients
    // lock different inodes for the same target.
    m_clientLock = OpenLockedFile(m_clientLockName, LOCK_EX | LOCK_NB, missing);
    return m_clientLock != INVALID_PIPE;
#endif // TARGET_WASI
}

bool TwoWayPipe::AcquirePublishLock()
{
#ifdef TARGET_WASI
    return false;
#else
    m_publishLock = OpenLockedFile(m_publishLockName, LOCK_SH | LOCK_NB);
    return m_publishLock != INVALID_PIPE;
#endif // TARGET_WASI
}

bool TwoWayPipe::IsClientConnectedToPublishedPipes() const
{
    // On the client, the in/out member names are deliberately swapped.
    return IsSameNamedFifo(m_outboundPipe, m_outPipeName) &&
        IsSameNamedFifo(m_inboundPipe, m_inPipeName);
}

bool TwoWayPipe::IsServerConnectedToPublishedPipes() const
{
    return IsSameNamedFifo(m_inboundPipe, m_inPipeName) &&
        IsSameNamedFifo(m_outboundPipe, m_outPipeName);
}

// Waits for incoming client connections, assumes GetState() == Created
// true - success, false - failure (use GetLastError() for more details)
bool TwoWayPipe::WaitForConnection()
{
    _ASSERTE(m_state == Created);
    if (m_state != Created)
        return false;

    m_inboundPipe = open(m_inPipeName, O_RDONLY | O_NONBLOCK | O_CLOEXEC);
    if (m_inboundPipe == INVALID_PIPE)
    {
        return false;
    }

    uint32_t retryDelayMilliseconds = 10;
    while (!VolatileLoad(&s_serverAbortRequested))
    {
        m_outboundPipe = open(m_outPipeName, O_WRONLY | O_NONBLOCK | O_CLOEXEC);
        if (m_outboundPipe != INVALID_PIPE)
            break;

        if (errno != ENXIO && errno != EINTR)
        {
            CloseHandles();
            return false;
        }

        minipal_sleep(retryDelayMilliseconds);
        if (retryDelayMilliseconds < 250)
        {
            retryDelayMilliseconds = retryDelayMilliseconds > 125 ? 250 : retryDelayMilliseconds * 2;
        }
    }

    if (VolatileLoad(&s_serverAbortRequested) || m_outboundPipe == INVALID_PIPE ||
        !IsServerConnectedToPublishedPipes())
    {
        CloseHandles();
        return false;
    }

    int flags = fcntl(m_inboundPipe, F_GETFL);
    if (flags == -1 || fcntl(m_inboundPipe, F_SETFL, flags & ~O_NONBLOCK) == -1)
    {
        CloseHandles();
        return false;
    }

    flags = fcntl(m_outboundPipe, F_GETFL);
    if (flags == -1 || fcntl(m_outboundPipe, F_SETFL, flags & ~O_NONBLOCK) == -1)
    {
        CloseHandles();
        return false;
    }

    // A client is connected to the published FIFOs, so publish new ones for the next client.
    dev_t connectedInDev = s_publishedInDev, connectedOutDev = s_publishedOutDev;
    ino_t connectedInIno = s_publishedInIno, connectedOutIno = s_publishedOutIno;
    s_publishedInValid = false;
    s_publishedOutValid = false;
    if (!PublishServerPipes())
    {
        // Don't leave this connection's FIFOs reachable, where a new client would never be serviced. The next
        // CreateServer() publishes the missing ones.
        if (IsPublishedFifo(m_inPipeName, connectedInDev, connectedInIno))
            unlink(m_inPipeName);
        if (IsPublishedFifo(m_outPipeName, connectedOutDev, connectedOutIno))
            unlink(m_outPipeName);
    }

    m_state = ServerConnected;
    return true;
}

// Reads data from pipe. Returns number of bytes read or a negative number in case of an error.
// use GetLastError() for more details
// UNIXTODO - mjm 9/6/15 - does not set last error on failure
int TwoWayPipe::Read(void *buffer, DWORD bufferSize)
{
    _ASSERTE(m_state == ServerConnected || m_state == ClientConnected);

    int totalBytesRead = 0;
    int bytesRead = 0;
    int cb = bufferSize;

    if (m_pendingInboundByte != -1 && cb > 0)
    {
        *(unsigned char*)buffer = (unsigned char)m_pendingInboundByte;
        m_pendingInboundByte = -1;
        totalBytesRead = 1;
        buffer = (char*)buffer + 1;
        cb--;
        if (cb == 0)
            return totalBytesRead;
    }

    while ((bytesRead = (int)read(m_inboundPipe, buffer, cb)) > 0)
    {
        totalBytesRead += bytesRead;
        _ASSERTE(totalBytesRead <= (int)bufferSize);
        if (totalBytesRead >= (int)bufferSize)
        {
            break;
        }

        buffer = (char*)buffer + bytesRead;
        cb -= bytesRead;
    }

    return bytesRead == -1 ? -1 : totalBytesRead;
}

// Writes data to pipe. Returns number of bytes written or a negative number in case of an error.
// use GetLastError() for more details
// UNIXTODO - mjm 9/6/15 - does not set last error on failure
int TwoWayPipe::Write(const void *data, DWORD dataSize)
{
    _ASSERTE(m_state == ServerConnected || m_state == ClientConnected);

    int totalBytesWritten = 0;
    int bytesWritten;
    int cb = dataSize;

    while ((bytesWritten = (int)write(m_outboundPipe, data, cb)) > 0)
    {
        totalBytesWritten += bytesWritten;
        _ASSERTE(totalBytesWritten <= (int)dataSize);
        if (totalBytesWritten >= (int)dataSize)
        {
            break;
        }

        data = (char*)data + bytesWritten;
        cb -= bytesWritten;
    }

    return bytesWritten == -1 ? -1 : totalBytesWritten;
}

// Disconnect server or client side of the pipe.
// true - success, false - failure (use GetLastError() for more details)
bool TwoWayPipe::Disconnect()
{
    // The worker can still be using the channel, so leave its state and descriptors alone until destruction.
    // The server's pipe names belong to the next client; signal-time cleanup goes through AbortPipeServerImpl().
    return true;
}

void TwoWayPipe::CloseHandles()
{
    m_pendingInboundByte = -1;

    if (m_inboundPipe != INVALID_PIPE)
    {
        close(m_inboundPipe);
        m_inboundPipe = INVALID_PIPE;
    }

    if (m_outboundPipe != INVALID_PIPE)
    {
        close(m_outboundPipe);
        m_outboundPipe = INVALID_PIPE;
    }

    if (m_clientLock != INVALID_PIPE)
    {
        close(m_clientLock);
        m_clientLock = INVALID_PIPE;
    }

    if (m_publishLock != INVALID_PIPE)
    {
        close(m_publishLock);
        m_publishLock = INVALID_PIPE;
    }
}

// Used by debugger side (RS) to cleanup the target (LS) named pipes
// and semaphores when the debugger detects the debuggee process  exited.
bool TwoWayPipe::CleanupTargetProcess(bool onlyIfSynchronized)
{
#ifdef TARGET_WASI
    (void)onlyIfSynchronized;
    return true;
#else
    bool lockMissing = false;
    int publicationLock = OpenLockedFile(m_publishLockName, LOCK_EX | LOCK_NB, &lockMissing);
    if (publicationLock == INVALID_PIPE)
    {
        if (!lockMissing)
            return false;
        if (onlyIfSynchronized)
            return true;

        // Legacy targets and targets that removed their lock during shutdown cannot synchronize this
        // cleanup. Preserve the existing best-effort behavior, but avoid unlinking a live process's names.
        if (HasTransportTargetExited(m_targetPid))
        {
            unlink(m_inPipeName);
            unlink(m_outPipeName);
        }
        return true;
    }

    if (HasTransportTargetExited(m_targetPid))
    {
        char tempName[TempPipeNameLength];
        if (GetTempPipeName(tempName, m_inPipeName))
            unlink(tempName);
        if (GetTempPipeName(tempName, m_outPipeName))
            unlink(tempName);
        unlink(m_inPipeName);
        unlink(m_outPipeName);
        unlink(m_clientLockName);
        unlink(m_publishLockName);
    }
    close(publicationLock);
    return true;
#endif // TARGET_WASI
}
