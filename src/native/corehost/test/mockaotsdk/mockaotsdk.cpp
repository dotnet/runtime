// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <iostream>
#include <pal.h>

std::vector<char> tostr(const pal::char_t* value)
{
    std::vector<char> vect;
    pal::pal_utf8string(pal::string_t(value), &vect);
    return vect;
}

// Printed from the library's static initializer, so it appears as soon as the AOT library is
// loaded - before dotnet_execute is ever called. Tests assert its absence to prove the library
// was not loaded at all, rather than only that its entry point was not invoked.
const int g_aot_sdk_loaded = [] {
    std::cout << "mock AOT SDK loaded" << std::endl;
    return 0;
}();

SHARED_API int __stdcall dotnet_execute(
    const pal::char_t* host_path,
    const pal::char_t* dotnet_root,
    const pal::char_t* sdk_dir,
    const pal::char_t* hostfxr_path,
    int argc,
    const pal::char_t** argv)
{
    std::cout << "mock AOT SDK invoked" << std::endl;
    std::cout << "mock host_path: " << tostr(host_path).data() << std::endl;
    std::cout << "mock dotnet_root: " << tostr(dotnet_root).data() << std::endl;
    std::cout << "mock sdk_dir: " << tostr(sdk_dir).data() << std::endl;
    std::cout << "mock hostfxr_path: " << tostr(hostfxr_path).data() << std::endl;
    std::cout << "mock argc: " << argc << std::endl;
    for (int i = 0; i < argc; i++)
    {
        std::cout << "mock argv[" << i << "]: " << tostr(argv[i]).data() << std::endl;
    }

    return 0;
}
