// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef EVENTPIPE_INTERFACE_H
#define EVENTPIPE_INTERFACE_H

void EventPipe_Initialize();
void EventPipe_FinishInitialize();
void EventPipe_Shutdown();

bool DiagnosticServer_Initialize();
void DiagnosticServer_PauseForDiagnosticsMonitor();
bool DiagnosticServer_Shutdown();

#endif // EVENTPIPE_INTERFACE_H