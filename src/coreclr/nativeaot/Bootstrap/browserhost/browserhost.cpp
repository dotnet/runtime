// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Native part of the browser host for NativeAOT applications loaded by dotnet.js.
// It implements the same contract as src/native/corehost/browserhost/browserhost.cpp does for CoreCLR,
// so that the JavaScript part of the host (libBrowserHost.js) is shared by both runtimes.
// The application is compiled with --splitinit: the runtime and module initializers run on the
// first call into managed code (see bootstrapperdll), and __managed__Main only runs Main.

#include <stdint.h>
#include <stdlib.h>

extern "C" int __managed__Main(int argc, char* argv[]);
extern "C" void SystemJS_ResolveMainPromise(int exitCode);

extern "C" void* BrowserHost_CreateHostContract(void)
{
    // Runtime properties are compiled into the application.
    return nullptr;
}

extern "C" int BrowserHost_InitializeDotnet(int propertiesCount, const char** propertyKeys, const char** propertyValues)
{
    // The runtime initializes itself on the first call into managed code.
    return 0;
}

extern "C" int BrowserHost_ExecuteAssembly(const char* assemblyPath, int argc, const char** argv)
{
    // Unlike coreclr_execute_assembly, __managed__Main expects the program name in argv[0].
    char** args = (char**)malloc((argc + 2) * sizeof(char*));
    if (args == nullptr)
        return -1;

    args[0] = (char*)assemblyPath;
    for (int i = 0; i < argc; i++)
        args[i + 1] = (char*)argv[i];
    args[argc + 1] = nullptr;

    int exitCode = __managed__Main(argc + 1, args);
    free(args);

    // Same protocol as CoreCLR's RunMainInternal: if the managed Main was async, this first call
    // is ignored and AsyncHelpers.HandleAsyncEntryPoint reports the real exit code later.
    SystemJS_ResolveMainPromise(exitCode);
    // The managed exit code is delivered through the promise; this return value reports dispatch success.
    return 0;
}

extern "C" int BrowserHost_ShutdownDotnet(int exitCode)
{
    // NativeAOT has no runtime shutdown work to do.
    return exitCode;
}
