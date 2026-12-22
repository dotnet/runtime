// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//

#include "pal_datetime.h"
#include <assert.h>
#include <stdint.h>
#include <string.h>
#include <minipal/utils.h>

#ifdef TZ_DATA_ENABLED
// GenerateWasmTimezoneDataBlob emits the entry count, (name offset, payload index) pairs,
// and the offsets of the unique payloads plus the end offset. All offsets are relative to the blob.
extern const uint32_t g_wasmTimeZoneData[];
#endif

const char* SystemNative_GetTimeZoneData(const char* name, int* length)
{
#ifdef TZ_DATA_ENABLED
    // Small size and speed optimization: skip comparing the prefix.
    static const char TZ_PREFIX[] = "/usr/share/zoneinfo/";
    static const size_t TZ_PREFIX_LENGTH = STRING_LENGTH(TZ_PREFIX);
    assert(strncmp(TZ_PREFIX, name, TZ_PREFIX_LENGTH) == 0);

    const uint32_t count = g_wasmTimeZoneData[0];
    const uint32_t* entry = g_wasmTimeZoneData + 1;
    const uint32_t* payloadOffsets = entry + 2 * count;
    const char* data = (const char*)g_wasmTimeZoneData;
    // TODO: Use binary search; entries are sorted by name.
    for (uint32_t i = 0; i < count; i++, entry += 2)
    {
        if (strcmp(name + TZ_PREFIX_LENGTH, data + entry[0]) == 0)
        {
            uint32_t index = entry[1];
            *length = (int)(payloadOffsets[index + 1] - payloadOffsets[index]);
            return data + payloadOffsets[index];
        }
    }
#endif

    *length = 0;
    return NULL;
}
