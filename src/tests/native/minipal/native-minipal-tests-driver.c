// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "test.h"

DEFINE_TEST_GROUP_INIT_H(minipal_utf8_tests_init);
DEFINE_TEST_GROUP_INIT_H(minipal_u16_tests_init);
DEFINE_TEST_GROUP_INIT_H(minipal_fileio_tests_init);
#ifdef MINIPAL_CGROUP_TESTS
DEFINE_TEST_GROUP_INIT_H(minipal_cgroup_tests_init);
#endif

static const Group test_groups[] = {
#ifdef MINIPAL_CGROUP_TESTS
    {"cgroup", minipal_cgroup_tests_init, true},
#endif
    {"fileio", minipal_fileio_tests_init, true},
    {"utf8", minipal_utf8_tests_init, true},
    {"u16", minipal_u16_tests_init, true},
    {NULL, NULL, false}
};

int DN_CALLBACK_CALLTYPE main(int argc, char **argv)
{
    return run_tests_main(test_groups, argc, argv);
}
