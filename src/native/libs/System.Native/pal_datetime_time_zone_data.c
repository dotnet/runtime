// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//

#include "pal_datetime.h"
#include <stdlib.h>
#include <stdint.h>
#include <string.h>
#include <assert.h>
#include <stdbool.h>
#include <minipal/utils.h>

#ifdef TZ_DATA_ENABLED
#include <pal_datetime_time_zone_data-config.h>

// Older workload tasks generate a config without a separate payload list.
#ifndef TZ_UNIQUE_FILES
#define TZ_UNIQUE_FILES TZ_FILES
#endif

#define STR_IMPL(...) #__VA_ARGS__
#define STR(...) STR_IMPL(__VA_ARGS__)

// The data index contains one pointer per unique payload, followed by
// the end pointer so that the last payload's length is computed the same way.
__asm(
#ifdef TARGET_64BIT
#define POINTER_SIZE  "8"
#define POINTER_RELOC ".int64"
#else
#define POINTER_SIZE  "4"
#define POINTER_RELOC ".int32"
#endif

    "  .macro GENERATE_SINGLE_DATA data_id\n"
    "  .section .data.tzdata,\"\",@\n"
    "data_id_\\@:\n"
    "  .size data_id_\\@, 0\n"
    "  .incbin \"" TZ_FILES_DIR "\\data_id\"\n"
    "  .section .data.tzdata.index,\"\",@\n"
    "  " POINTER_RELOC " data_id_\\@\n"
    "  .endm\n"

    "  .section .data.tzdata.index,\"\",@\n"
    "  .balign " POINTER_SIZE "\n"
    "g_dataIndex:\n"

    "  .section .data.tzdata,\"\",@\n"
    "data:\n"
    "  .irp data_id," STR(TZ_UNIQUE_FILES) "\n"
    "  GENERATE_SINGLE_DATA \\data_id\n"
    "  .endr\n"
    "  .section .data.tzdata,\"\",@\n"
    "data_end:"
    "  .size data, data_end - data\n"
    "  .size data_end, 0\n"
    "  .section .data.tzdata.index,\"\",@\n"
    "  " POINTER_RELOC " data_end\n"
    "  .size g_dataIndex, . - g_dataIndex\n"
);

static const char *g_nameIndex[] = { TZ_FILES };
#ifdef TZ_FILE_INDICES
static const uint32_t g_nameToDataIndex[] = { TZ_FILE_INDICES };
c_static_assert(ARRAY_SIZE(g_nameToDataIndex) == ARRAY_SIZE(g_nameIndex));
#endif
extern const char *g_dataIndex[];
#endif // TZ_DATA_ENABLED

const char* SystemNative_GetTimeZoneData(const char* name, int* length)
{
#ifdef TZ_DATA_ENABLED
    // Small size and speed optimization: skip comparing the prefix.
    static const char TZ_PREFIX[] = "/usr/share/zoneinfo/";
    static const size_t TZ_PREFIX_LENGTH = STRING_LENGTH(TZ_PREFIX);

    // TODO: use a binary search here. The index is ~500 entries long.
    assert(strncmp(TZ_PREFIX, name, TZ_PREFIX_LENGTH) == 0);
    for (size_t i = 0; i < ARRAY_SIZE(g_nameIndex); i++)
    {
        if (strcmp(name + TZ_PREFIX_LENGTH, g_nameIndex[i]) == 0)
        {
#ifdef TZ_FILE_INDICES
            size_t dataIndex = g_nameToDataIndex[i];
#else
            size_t dataIndex = i;
#endif
            *length = (int)(g_dataIndex[dataIndex + 1] - g_dataIndex[dataIndex]);
            return g_dataIndex[dataIndex];
        }
    }
#endif // TZ_DATA_ENABLED

    *length = 0;
    return NULL;
}
