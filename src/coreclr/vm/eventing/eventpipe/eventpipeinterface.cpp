// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "common.h"
#include <eventpipe/ds-server.h>
#include <eventpipe/ep.h>
#include <eventpipe/eventpipe-interface.h>

void EventPipe_Initialize()
{
    CONTRACTL
    {
        NOTHROW;
    }
    CONTRACTL_END;

    ep_init();
}

void EventPipe_FinishInitialize()
{
    CONTRACTL
    {
        NOTHROW;
    }
    CONTRACTL_END;

    ep_finish_init();
}

void EventPipe_Shutdown()
{
    CONTRACTL
    {
        NOTHROW;
        GC_TRIGGERS;
        MODE_ANY;
    }
    CONTRACTL_END;

    ep_shutdown();
}

bool DiagnosticServer_Initialize()
{
    return ds_server_init();
}

NOINLINE void DiagnosticServer_PauseForDiagnosticsMonitor()
{
    ds_server_pause_for_diagnostics_monitor();
}

bool DiagnosticServer_Shutdown()
{
    return ds_server_shutdown();
}
