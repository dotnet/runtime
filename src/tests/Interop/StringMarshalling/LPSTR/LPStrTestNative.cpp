// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "../Native/StringMarshalingNative.h"

using StringType = LPSTR;
using Tests = StringMarshalingTests<StringType, default_callconv_strlen>;

#define STRING_TEST_ENTRYPOINT(name) LPStrTestNative_##name
#define FUNCTION_NAME (__func__ + STRING_LENGTH("LPStrTestNative_"))

#include "../Native/StringTestEntrypoints.inl"
