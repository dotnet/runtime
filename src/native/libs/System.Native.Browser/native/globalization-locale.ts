// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { Int32Ptr, VoidPtr } from "../types";
import { _ems_ } from "../../Common/JavaScript/ems-ambient";

// char16_t* SystemJS_GetLocaleInfo (const uint16_t* locale, int32_t localeLength, const uint16_t* culture, int32_t cultureLength, const uint16_t* result, int32_t resultMaxLength, int *resultLength);
export function SystemJS_GetLocaleInfo(locale: number, localeLength: number, culture: number, cultureLength: number, dst: number, dstMaxLength: number, dstLength: Int32Ptr): VoidPtr | 0 {
    const OUTER_SEPARATOR = "##";
    try {
        // The native import also runs on pthreads, which do not have the main thread's runtime API.
        const localeNameOriginal = _ems_.UTF16ToString(locale, 2 * localeLength, true);
        const localeName = normalizeLocale(localeNameOriginal);
        if (!localeName && localeNameOriginal) {
            // handle non-standard or malformed locales by forwarding the locale code
            return writeResult(localeNameOriginal);
        }
        const cultureNameOriginal = _ems_.UTF16ToString(culture, 2 * cultureLength, true);
        const cultureName = normalizeLocale(cultureNameOriginal);

        if (!localeName || !cultureName)
            throw new Error(`Locale or culture name is null or empty. localeName=${localeName}, cultureName=${cultureName}`);

        const localeParts = localeName.split("-");
        // cultureName can be in a form of:
        // 1) "language", e.g. "zh"
        // 2) "language-region", e.g. "zn-CN"
        // 3) "language-script-region", e.g. "zh-Hans-CN"
        // 4) "language-script", e.g. "zh-Hans" (served in the catch block below)
        let languageName, regionName;
        try {
            const region = localeParts.length > 1 ? localeParts.pop() : undefined;
            // this line might fail if form 4 from the comment above is used:
            regionName = region ? new Intl.DisplayNames([cultureName], { type: "region" }).of(region) : undefined;
            const language = localeParts.join("-");
            languageName = new Intl.DisplayNames([cultureName], { type: "language" }).of(language);
        } catch (error) {
            if (error instanceof RangeError) {
                // if it failed from this reason then cultureName is in a form "language-script", without region
                try {
                    languageName = new Intl.DisplayNames([cultureName], { type: "language" }).of(localeName);
                } catch (error) {
                    if (error instanceof RangeError && localeNameOriginal) {
                        // handle non-standard or malformed locales by forwarding the locale code, e.g. "xx-u-xx"
                        return writeResult(localeNameOriginal);
                    }
                    throw error;
                }
            } else {
                throw error;
            }
        }
        const localeInfo = {
            LanguageName: languageName,
            RegionName: regionName,
        };
        const result = Object.values(localeInfo).join(OUTER_SEPARATOR);

        if (!result)
            throw new Error(`Locale info for locale=${localeName} is null or empty.`);

        return writeResult(result);
    } catch (ex) {
        _ems_.HEAP32[Number(dstLength) >>> 2] = -1;
        const message = String(ex);
        const size = 2 * (message.length + 1);
        const ptr = _ems_._malloc(size);
        if (ptr) {
            _ems_.stringToUTF16(message, Number(ptr), size);
        } else {
            _ems_.abort("Unable to allocate locale error message.");
        }
        return ptr;
    }

    function writeResult(result: string): 0 {
        if (result.length > dstMaxLength)
            throw new Error(`Locale info exceeds length of ${dstMaxLength}.`);
        const heap = _ems_.HEAPU16;
        const start = dst >>> 1;
        for (let i = 0; i < result.length; i++) {
            heap[start + i] = result.charCodeAt(i);
        }
        _ems_.HEAP32[Number(dstLength) >>> 2] = result.length;
        return 0;
    }

    function normalizeLocale(locale: string | null) {
        if (!locale)
            return undefined;
        try {
            locale = locale.toLocaleLowerCase().replace("_", "-");
            if (locale.startsWith("zh-")) {
                // browser does not recognize "zh-chs" and "zh-cht" as equivalents of "zh-Hans" "zh-Hant", we are helping, otherwise
                // it would throw on getCanonicalLocales with "RangeError: Incorrect locale information provided"
                locale = locale.replace("-chs", "-Hans").replace("-cht", "-Hant");
            }
            const canonicalLocales = (Intl as any).getCanonicalLocales(locale);
            return canonicalLocales.length > 0 ? canonicalLocales[0] : undefined;
        } catch {
            return undefined;
        }
    }
}
