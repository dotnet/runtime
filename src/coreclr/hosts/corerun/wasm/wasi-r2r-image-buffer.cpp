// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include <cstdint>

namespace wasi_r2r {
extern "C" {
alignas(128) uint8_t g_wasi_r2r_image[16 * 1024 * 1024] = {};
}
}

extern "C" __attribute__((export_name("wasi_r2r_image_cap"))) uint32_t wasi_r2r_image_cap() { return sizeof(wasi_r2r::g_wasi_r2r_image); }
