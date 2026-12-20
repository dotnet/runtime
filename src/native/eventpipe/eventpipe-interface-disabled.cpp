// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "eventpipe-interface.h"

void EventPipe_Initialize() {}
void EventPipe_FinishInitialize() {}
void EventPipe_Shutdown() {}
bool DiagnosticServer_Initialize() { return false; }
void DiagnosticServer_PauseForDiagnosticsMonitor() {}
bool DiagnosticServer_Shutdown() { return false; }
