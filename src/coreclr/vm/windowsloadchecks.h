// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// File: windowsloadchecks.h
//

#ifndef __WINDOWSLOADCHECKS_H__
#define __WINDOWSLOADCHECKS_H__

namespace WindowsLoadChecks
{
    void EnsureLoadAllowed(const BYTE* buffer, COUNT_T size);
};

#endif // __WINDOWSLOADCHECKS_H__
