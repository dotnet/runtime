// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace System.Globalization
{
    internal sealed partial class CultureData
    {
        // ICU constants
        private const int ICU_ULOC_KEYWORD_AND_VALUES_CAPACITY = 100; // max size of keyword or value
        private const int ICU_ULOC_FULLNAME_CAPACITY = 157;           // max size of locale name
        private const int WINDOWS_MAX_COLLATION_NAME_LENGTH = 8;      // max collation name length in the culture name

        /// <summary>
        /// Process the locale name that ICU returns and convert it to the format that .NET expects.
        /// </summary>
        /// <param name="name">The locale name that ICU returns.</param>
        /// <param name="extension">The extension part in the original culture name.</param>
        /// <param name="originalName">The original input culture name.</param>
        /// <param name="collationStart">The index of the collation in the name.</param>
        /// <remarks>
        /// BCP 47 specifications allow for extensions in the locale name, following the format language-script-region-extensions-collation. However,
        /// not all extensions supported by ICU are supported in .NET. In the locale name, extensions are separated from the rest of the name using '-u-' or '-t-'.
        /// In .NET, only the collation extension is supported. If the name includes a collation extension, it will be prefixed with '-u-co-'.
        /// For example, en-US-u-co-search would be converted to the ICU name en_US@collation=search, which would then be translated to the .NET name en-US_search.
        /// All extensions in the ICU names start with @. When normalizing the name to the .NET format, we retain the extensions in the name to ensure differentiation
        /// between names with extensions and those without. For example, we may have a name like en-US and en-US-u-xx. Although .NET doesn't support the extension xx,
        /// we still include it in the name to distinguish it from the name without the extension.
        /// </remarks>
        private static string NormalizeCultureName(string name, ReadOnlySpan<char> extension, string originalName, out int collationStart)
        {
            Debug.Assert(name is not null);
            Debug.Assert(name.Length <= ICU_ULOC_FULLNAME_CAPACITY);

            collationStart = -1;
            bool changed = false;
            Span<char> buffer = stackalloc char[ICU_ULOC_FULLNAME_CAPACITY];
            int bufferIndex = 0;

            // Using `Undetermined` language (e.g. `und-US`), the returned name from ICU getName is `_US`. We return back the original language `und`
            if (name.Length > 1 && (name[0] == '-' || name[0] == '_') && originalName.StartsWith("und", StringComparison.OrdinalIgnoreCase))
            {
                buffer[bufferIndex++] = 'u';
                buffer[bufferIndex++] = 'n';
                buffer[bufferIndex++] = 'd';

                changed = true;
            }

            for (int i = 0; i < name.Length && bufferIndex < ICU_ULOC_FULLNAME_CAPACITY; i++)
            {
                char c = name[i];
                if (c == '-' && i < name.Length - 1 && name[i + 1] == '-')
                {
                    // ICU changes names like `qps_plocm` (one underscore) to `qps__plocm` (two underscores)
                    // The reason this occurs is because, while ICU canonicalizing, ulocimp_getCountry returns an empty string since the country code value is > 3 (rightly so).
                    // But append an extra '_' thinking that country code was in-fact appended (for the empty string value as well).
                    // Before processing, the name qps__plocm will be converted to its .NET name equivalent, which is qps--plocm.
                    changed = true;
                    buffer[bufferIndex++] = '-';
                    i++;
                }
                else if (c == '@')
                {
                    changed = true;

                    if (!extension.IsEmpty && extension.TryCopyTo(buffer.Slice(bufferIndex)))
                    {
                        bufferIndex += extension.Length;
                    }

                    int collationIndex = name.IndexOf("collation=", i + 1, StringComparison.Ordinal);
                    if (collationIndex > 0)
                    {
                        collationIndex += "collation=".Length;

                        // format of the locale properties is @key=value;collation=collationName;key=value;key=value
                        int endOfCollation = name.IndexOf(';', collationIndex);
                        if (endOfCollation < 0)
                        {
                            endOfCollation = name.Length;
                        }

                        int length = Math.Min(WINDOWS_MAX_COLLATION_NAME_LENGTH, endOfCollation - collationIndex);  // Windows doesn't allow collation names longer than 8 characters
                        if (buffer.Length - bufferIndex >= length + 1)
                        {
                            collationStart = bufferIndex;
                            buffer[bufferIndex++] = '_';
                            name.AsSpan(collationIndex, length).CopyTo(buffer.Slice(bufferIndex));
                            bufferIndex += length;
                        }
                    }

                    // done getting all parts can be supported in the .NET culture names.
                    break;
                }
                else
                {
                    buffer[bufferIndex++] = name[i];
                }
            }

            return changed ? new string(buffer.Slice(0, bufferIndex)) : name;
        }

        /// <summary>
        /// This method uses the sRealName field (which is initialized by the constructor before this is called) to
        /// initialize the rest of the state of CultureData based on the underlying OS globalization library.
        /// </summary>
        private bool InitIcuCultureDataCore()
        {
            Debug.Assert(_sRealName != null);
            Debug.Assert(!GlobalizationMode.Invariant);

            const string ICU_COLLATION_KEYWORD = "@collation=";
            string realNameBuffer = _sRealName;

            // Basic validation
            if (!IsValidCultureName(realNameBuffer, out var index, out int indexOfExtensions))
            {
                return false;
            }

            // "root" is the CLDR moniker for the root/invariant locale and is not a valid culture name.
            // Reject it up front so the behavior is consistent across ICU builds: desktop ICU normalizes
            // "root" to an empty name while some mobile ICU builds return it unchanged. This matches NLS,
            // which does not recognize "root" either. The invariant culture ("" and "und") is handled by
            // the short-circuits in GetCultureData before reaching this method.
            if (realNameBuffer.Equals("root", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Replace _ (alternate sort) with @collation= for ICU
            if (index > 0)
            {
                ReadOnlySpan<char> alternateSortName = realNameBuffer.AsSpan(index + 1);
                realNameBuffer = string.Concat(realNameBuffer.AsSpan(0, index), ICU_COLLATION_KEYWORD, alternateSortName);
            }

#if TARGET_MACCATALYST || TARGET_IOS || TARGET_TVOS
            if (GlobalizationMode.Hybrid)
            {
                _sWindowsName = GetLocaleNameNative(realNameBuffer);
                if (_sWindowsName == null || _sWindowsName.Length == 0)
                {
                    return false;
                }
            }
            else
#endif
            {
                // Get the locale name from ICU
                if (!GetLocaleName(realNameBuffer, out _sWindowsName))
                {
                    return false;
                }
            }

            Debug.Assert(_sWindowsName != null);

            // Defense in depth: if an ICU build normalizes some other name to an empty locale name, reject it
            // rather than producing a culture whose Name is "" (which is not the Invariant singleton and raises
            // NullReferenceException on internals and poisons the invariant culture's cache slot).
            if (_sWindowsName.Length == 0)
            {
                return false;
            }

            _sRealName = NormalizeCultureName(_sWindowsName, indexOfExtensions > 0 ? _sRealName.AsSpan(indexOfExtensions) : ReadOnlySpan<char>.Empty, _sRealName, out int collationStart);

            _iLanguage = LCID;
            if (_iLanguage == 0)
            {
                _iLanguage = CultureInfo.LOCALE_CUSTOM_UNSPECIFIED;
            }
            _bNeutral = TwoLetterISOCountryName.Length == 0;
            _sSpecificCulture = _bNeutral ? IcuLocaleData.GetSpecificCultureName(_sRealName) : _sRealName;

            // Remove the sort from sName unless custom culture
            // To ensure compatibility, it is necessary to allow the creation of cultures like zh_CN (using ICU notation) in the case of _bNeutral.
            _sName = collationStart < 0 || _bNeutral ? _sRealName : _sRealName.Substring(0, collationStart);

            return true;
        }

        internal static bool GetLocaleName(string localeName, out string? windowsName)
        {
            // Get the locale name from ICU
            char* buffer = stackalloc char[ICU_ULOC_FULLNAME_CAPACITY];
            // SAFETY: To be audited
            unsafe
            {
                if (!Interop.Globalization.GetLocaleName(localeName, buffer, ICU_ULOC_FULLNAME_CAPACITY))
                {
                    windowsName = null;
                    return false; // fail
                }
            }

            // Success - use the locale name returned which may be different than realNameBuffer (casing)
            // SAFETY: To be audited
            unsafe
            {
                windowsName = new string(buffer); // the name passed to subsequent ICU calls
            }
            return true;
        }

        internal static bool GetDefaultLocaleName([NotNullWhen(true)] out string? windowsName)
        {
#if TARGET_MACCATALYST || TARGET_IOS || TARGET_TVOS
            if (GlobalizationMode.Hybrid)
            {
                // SAFETY: To be audited
                unsafe
                {
                    windowsName = Interop.Globalization.GetDefaultLocaleNameNative();
                }
                return windowsName != null && windowsName.Length > 0;
            }
            else
#endif
            {
                // Get the default (system) locale name from ICU
                char* buffer = stackalloc char[ICU_ULOC_FULLNAME_CAPACITY];
                // SAFETY: To be audited
                unsafe
                {
                    if (!Interop.Globalization.GetDefaultLocaleName(buffer, ICU_ULOC_FULLNAME_CAPACITY))
                    {
                        windowsName = null;
                        return false; // fail
                    }
                }

                string localeName;
                // SAFETY: To be audited
                unsafe
                {
                    localeName = new string(buffer);
                }
                // ICU's empty territory slot produces names like "uz--LATIN"; normalize them before CultureInfo validates them.
                windowsName = NormalizeCultureName(localeName, ReadOnlySpan<char>.Empty, localeName, out _);
                return true;
            }
        }

        private string IcuGetLocaleInfo(LocaleStringData type, string? uiCultureName = null)
        {
            Debug.Assert(!GlobalizationMode.Invariant);
            Debug.Assert(!GlobalizationMode.UseNls);
            Debug.Assert(_sWindowsName != null, "[CultureData.IcuGetLocaleInfo] Expected _sWindowsName to be populated already");
#if TARGET_BROWSER && !FEATURE_WASM_MANAGED_THREADS
            if (type == LocaleStringData.NativeDisplayName)
            {
                return JSGetNativeDisplayName(uiCultureName ?? _sWindowsName, _sWindowsName);
            }
#endif
            return IcuGetLocaleInfo(_sWindowsName, type, uiCultureName);
        }

        // For LOCALE_SPARENT we need the option of using the "real" name (forcing neutral names) instead of the
        // "windows" name, which can be specific for downlevel (< windows 7) os's.
        private string IcuGetLocaleInfo(string localeName, LocaleStringData type, string? uiCultureName = null)
        {
            Debug.Assert(!GlobalizationMode.UseNls);
            Debug.Assert(localeName != null, "[CultureData.IcuGetLocaleInfo] Expected localeName to be not be null");

            switch (type)
            {
                case LocaleStringData.NegativeInfinitySymbol:
                    // not an equivalent in ICU; prefix the PositiveInfinitySymbol with NegativeSign
                    return IcuGetLocaleInfo(localeName, LocaleStringData.NegativeSign) +
                        IcuGetLocaleInfo(localeName, LocaleStringData.PositiveInfinitySymbol);
            }

            char* buffer = stackalloc char[ICU_ULOC_KEYWORD_AND_VALUES_CAPACITY];
            bool result;
            // SAFETY: To be audited
            unsafe
            {
                result = Interop.Globalization.GetLocaleInfoString(localeName, (uint)type, buffer, ICU_ULOC_KEYWORD_AND_VALUES_CAPACITY, uiCultureName);
            }
            if (!result)
            {
                // Failed, just use empty string
                Debug.Fail("[CultureData.IcuGetLocaleInfo(LocaleStringData)] Failed");
                return string.Empty;
            }
            // SAFETY: To be audited
            unsafe
            {
                return new string(buffer);
            }
        }

        private int IcuGetLocaleInfo(LocaleNumberData type)
        {
            Debug.Assert(!GlobalizationMode.UseNls);

            Debug.Assert(_sWindowsName != null, "[CultureData.IcuGetLocaleInfo(LocaleNumberData)] Expected _sWindowsName to be populated already");

            switch (type)
            {
                case LocaleNumberData.CalendarType:
                    // returning 0 will cause the first supported calendar to be returned, which is the preferred calendar
                    return 0;
            }


            int value = 0;
            bool result;
            // SAFETY: To be audited
            unsafe
            {
                result = Interop.Globalization.GetLocaleInfoInt(_sWindowsName, (uint)type, ref value);
            }
            if (!result)
            {
                // Failed, just use 0
                Debug.Fail("[CultureData.IcuGetLocaleInfo(LocaleNumberData)] failed");
            }

            return value;
        }

        private int[] IcuGetLocaleInfo(LocaleGroupingData type)
        {
            Debug.Assert(!GlobalizationMode.UseNls);
            Debug.Assert(_sWindowsName != null, "[CultureData.IcuGetLocaleInfo(LocaleGroupingData)] Expected _sWindowsName to be populated already");

            int primaryGroupingSize = 0;
            int secondaryGroupingSize = 0;
            bool result;
            // SAFETY: To be audited
            unsafe
            {
                result = Interop.Globalization.GetLocaleInfoGroupingSizes(_sWindowsName, (uint)type, ref primaryGroupingSize, ref secondaryGroupingSize);
            }
            if (!result)
            {
                Debug.Fail("[CultureData.IcuGetLocaleInfo(LocaleGroupingData type)] failed");
            }

            if (secondaryGroupingSize == 0)
            {
                return [primaryGroupingSize];
            }

            return [primaryGroupingSize, secondaryGroupingSize];
        }

        private string IcuGetTimeFormatString() => IcuGetTimeFormatString(shortFormat: false);

        private string IcuGetTimeFormatString(bool shortFormat)
        {
            Debug.Assert(!GlobalizationMode.UseNls);
            Debug.Assert(_sWindowsName != null, "[CultureData.GetTimeFormatString(bool shortFormat)] Expected _sWindowsName to be populated already");

            ReadOnlySpan<char> span;
#if TARGET_MACCATALYST || TARGET_IOS || TARGET_TVOS
            if (GlobalizationMode.Hybrid)
            {
                string res;
                // SAFETY: To be audited
                unsafe
                {
                    res = Interop.Globalization.GetLocaleTimeFormatNative(_sWindowsName, shortFormat);
                }
                if (string.IsNullOrEmpty(res))
                {
                    Debug.Fail("[CultureData.GetTimeFormatString(bool shortFormat)] Failed");
                    return string.Empty;
                }
                span = res.AsSpan();
            }
            else
#endif
            {
                char* buffer = stackalloc char[ICU_ULOC_KEYWORD_AND_VALUES_CAPACITY];
                bool result;
                // SAFETY: To be audited
                unsafe
                {
                    result = Interop.Globalization.GetLocaleTimeFormat(_sWindowsName, shortFormat, buffer, ICU_ULOC_KEYWORD_AND_VALUES_CAPACITY);
                }
                if (!result)
                {
                    // Failed, just use empty string
                    Debug.Fail("[CultureData.GetTimeFormatString(bool shortFormat)] Failed");
                    return string.Empty;
                }
                // SAFETY: To be audited
                unsafe
                {
                    span = new ReadOnlySpan<char>(buffer, ICU_ULOC_KEYWORD_AND_VALUES_CAPACITY);
                }
                span = span.Slice(0, span.IndexOf('\0'));
            }

            return ConvertIcuTimeFormatString(span);
        }

        // no support to lookup by region name, other than the hard-coded list in CultureData
        private static CultureData? IcuGetCultureDataFromRegionName() => null;

        private string IcuGetLanguageDisplayName(string cultureName)
        {
#if TARGET_BROWSER
            return JSGetNativeDisplayName(cultureName, CultureInfo.CurrentUICulture.Name);
#else
            return IcuGetLocaleInfo(cultureName, LocaleStringData.LocalizedDisplayName, CultureInfo.CurrentUICulture.Name);
#endif
        }

        // use the fallback which is to return NativeName
        private static string? IcuGetRegionDisplayName() => null;

        internal static bool IcuIsEnsurePredefinedLocaleName(string name)
        {
            Debug.Assert(!GlobalizationMode.UseNls);
#if TARGET_MACCATALYST || TARGET_IOS || TARGET_TVOS
            if (GlobalizationMode.Hybrid)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Interop.Globalization.IsPredefinedLocaleNative(name);
                }
            }
            else
#endif
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Interop.Globalization.IsPredefinedLocale(name);
                }
            }
        }

        private static string ConvertIcuTimeFormatString(ReadOnlySpan<char> icuFormatString)
        {
            Debug.Assert(icuFormatString.Length < ICU_ULOC_FULLNAME_CAPACITY);
            Span<char> result = stackalloc char[ICU_ULOC_FULLNAME_CAPACITY];

            bool amPmAdded = false;
            int resultPos = 0;

            for (int i = 0; i < icuFormatString.Length; i++)
            {
                char current = icuFormatString[i];
                switch (current)
                {
                    case '\\':
                        // The ICU format does not use backslashes to escape while the .NET format does
                        result[resultPos++] = '\\';
                        result[resultPos++] = '\\';
                        break;
                    case '\'':
                        static bool HandleQuoteLiteral(ReadOnlySpan<char> icuFormatString, ref int i, Span<char> result, ref int resultPos)
                        {
                            if (i + 1 < icuFormatString.Length && icuFormatString[i + 1] == '\'')
                            {
                                result[resultPos++] = '\\';
                                result[resultPos++] = '\'';
                                i++;
                                return true;
                            }
                            result[resultPos++] = '\'';
                            return false;
                        }

                        if (HandleQuoteLiteral(icuFormatString, ref i, result, ref resultPos))
                        {
                            break;
                        }
                        i++;
                        for (; i < icuFormatString.Length; i++)
                        {
                            current = icuFormatString[i];
                            if (current == '\'')
                            {
                                if (HandleQuoteLiteral(icuFormatString, ref i, result, ref resultPos))
                                {
                                    continue;
                                }
                                break;
                            }
                            if (current == '\\')
                            {
                                // The same backslash escaping mentioned above
                                result[resultPos++] = '\\';
                            }
                            result[resultPos++] = current;
                        }
                        break;

                    case 'H':
                    case 'h':
                    case 'm':
                    case 's':
                        result[resultPos++] = current;
                        break;
                    case 'a': // AM/PM
                    case 'b': // am, pm, noon, midnight
                    case 'B': // flexible day periods
                        if (!amPmAdded)
                        {
                            amPmAdded = true;
                            result[resultPos++] = 't';
                            result[resultPos++] = 't';
                        }
                        break;

                    default:
                        // Characters that are not ASCII letters are literal texts
                        if (!char.IsAsciiLetter(current))
                        {
                            result[resultPos++] = current;
                        }
                        break;
                }
            }

            return result.Slice(0, resultPos).ToString();
        }

        private static int IcuLocaleNameToLCID(string cultureName)
        {
            Debug.Assert(!GlobalizationMode.Invariant);
            Debug.Assert(!GlobalizationMode.UseNls);

            int lcid = IcuLocaleData.GetLocaleDataNumericPart(cultureName, IcuLocaleDataParts.Lcid);
            return lcid == -1 ? CultureInfo.LOCALE_CUSTOM_UNSPECIFIED : lcid;
        }

        private static int IcuGetGeoId(string cultureName)
        {
            Debug.Assert(!GlobalizationMode.UseNls);
            int geoId = IcuLocaleData.GetLocaleDataNumericPart(cultureName, IcuLocaleDataParts.GeoId);
            return geoId == -1 ? Invariant.GeoId : geoId;
        }

        private const uint DigitSubstitutionMask = 0x0000FFFF;
        private const uint ListSeparatorMask     = 0xFFFF0000;

        private static int IcuGetDigitSubstitution(string cultureName)
        {
            Debug.Assert(!GlobalizationMode.UseNls);
            int digitSubstitution = IcuLocaleData.GetLocaleDataNumericPart(cultureName, IcuLocaleDataParts.DigitSubstitutionOrListSeparator);
            return digitSubstitution == -1 ? (int)DigitShapes.None : (int)(digitSubstitution & DigitSubstitutionMask);
        }

        private static string IcuGetListSeparator(string? cultureName)
        {
            Debug.Assert(!GlobalizationMode.UseNls);
            Debug.Assert(cultureName != null);

            int separator = IcuLocaleData.GetLocaleDataNumericPart(cultureName, IcuLocaleDataParts.DigitSubstitutionOrListSeparator);
            if (separator != -1)
            {
                switch (separator & ListSeparatorMask)
                {
                    case IcuLocaleData.CommaSep:
                        return ",";

                    case IcuLocaleData.SemicolonSep:
                        return ";";

                    case IcuLocaleData.ArabicCommaSep:
                        return "\u060C";

                    case IcuLocaleData.ArabicSemicolonSep:
                        return "\u061B";

                    case IcuLocaleData.DoubleCommaSep:
                        return ",,";

                    default:
                        Debug.Fail("[CultureData.IcuGetListSeparator] Unexpected ListSeparator value.");
                        break;
                }
            }

            return ","; // default separator
        }

        private static string IcuGetThreeLetterWindowsLanguageName(string cultureName)
        {
            Debug.Assert(!GlobalizationMode.UseNls);
            return IcuLocaleData.GetThreeLetterWindowsLanguageName(cultureName) ?? "ZZZ" /* default lang name */;
        }

        private static CultureInfo[] IcuEnumCultures(CultureTypes types)
        {
            Debug.Assert(!GlobalizationMode.Invariant);
            Debug.Assert(!GlobalizationMode.UseNls);

            if ((types & (CultureTypes.NeutralCultures | CultureTypes.SpecificCultures)) == 0)
            {
                return [];
            }

            int bufferLength;
#if TARGET_MACCATALYST || TARGET_IOS || TARGET_TVOS
            if (GlobalizationMode.Hybrid)
            {
                // SAFETY: To be audited
                unsafe
                {
                    bufferLength = Interop.Globalization.GetLocalesNative(null, 0);
                }
            }
            else
#endif
            {
                // SAFETY: To be audited
                unsafe
                {
                    bufferLength = Interop.Globalization.GetLocales(null, 0);
                }
            }

            if (bufferLength <= 0)
            {
                return [];
            }

            char[] chars = new char[bufferLength];

#if TARGET_MACCATALYST || TARGET_IOS || TARGET_TVOS
            if (GlobalizationMode.Hybrid)
            {
                // SAFETY: To be audited
                unsafe
                {
                    bufferLength = Interop.Globalization.GetLocalesNative(chars, bufferLength);
                }
            }
            else
#endif
            {
                // SAFETY: To be audited
                unsafe
                {
                    bufferLength = Interop.Globalization.GetLocales(chars, bufferLength);
                }
            }

            if (bufferLength <= 0)
            {
                return [];
            }

            bool enumNeutrals   = (types & CultureTypes.NeutralCultures) != 0;
            bool enumSpecifics = (types & CultureTypes.SpecificCultures) != 0;

            List<CultureInfo> list = new List<CultureInfo>();
            if (enumNeutrals)
            {
                list.Add(CultureInfo.InvariantCulture);
            }

            int index = 0;
            while (index < bufferLength)
            {
                int length = (int)chars[index++];
                if (index + length <= bufferLength)
                {
                    CultureInfo ci = CultureInfo.GetCultureInfo(new string(chars, index, length));
                    if ((enumNeutrals && ci.IsNeutralCulture) || (enumSpecifics && !ci.IsNeutralCulture))
                    {
                        list.Add(ci);
                    }
                }

                index += length;
            }

            return list.ToArray();
        }

        private static string IcuGetConsoleFallbackName(string cultureName)
        {
            Debug.Assert(!GlobalizationMode.UseNls);
            return IcuLocaleData.GetConsoleUICulture(cultureName);
        }

        /// <summary>
        /// Implementation of culture name validation.
        /// </summary>
        /// <remarks>
        /// This is a fast approximate implementation based on BCP47 spec. It covers only parts of
        /// the spec; such that, when it returns false, the input is definitely in incorrect format.
        /// However, it returns true for some characters which are not allowed by the spec. It also
        /// returns true for some inputs where spec specifies the lengths of subtags, but we are not
        /// validating subtags individually to keep algorithm's computational complexity at O(n).
        ///
        /// Rules of implementation:
        /// * Allow only letters, digits, - and '_' or \0 (NULL is for backward compatibility).
        /// * Allow input length of zero (for invariant culture) or otherwise greater than 1 and less than or equal LocaleNameMaxLength.
        /// * Disallow input that starts or ends with '-' or '_'.
        /// * Disallow input that has any combination of consecutive '-' or '_'.
        /// * Disallow input that has multiple '_'.
        ///
        /// The IsValidCultureName method also identifies the presence of any extensions in the name (such as -u- or -t-) and returns the index of the extension.
        /// This is necessary because we need to append the extensions to the name when normalizing it to the .NET format.
        /// </remarks>
        private static bool IsValidCultureName(string subject, out int indexOfUnderscore, out int indexOfExtensions)
        {
            indexOfUnderscore = -1;
            indexOfExtensions = -1;

            if (subject.Length == 0) return true; // Invariant Culture
            if (subject.Length == 1 || subject.Length > LocaleNameMaxLength) return false;

            bool seenUnderscore = false;
            for (int i = 0; i < subject.Length; ++i)
            {
                char c = subject[i];

                if (char.IsAsciiLetterOrDigit(c) || c == '\0')
                {
                    continue;
                }

                if (c == '_' || c == '-')
                {
                    if (i == 0 || i == subject.Length - 1) return false;
                    if (subject[i - 1] == '_' || subject[i - 1] == '-') return false;
                    if (c == '_')
                    {
                        if (seenUnderscore) return false; // only one _ is allowed
                        seenUnderscore = true;
                        indexOfUnderscore = i;
                    }
                    else
                    {
                        if (indexOfExtensions < 0 && i < subject.Length - 2 && (subject[i + 1] is 'u' or 't') && subject[i + 2] == '-') // we have -u- or -t- which is an extension
                        {
                            if (subject[i + 1] == 't' || i >= subject.Length - 6 || subject[i + 3] != 'c' || subject[i + 4] != 'o' || subject[i + 5] != '-') // not -u-co- collation extension
                            {
                                indexOfExtensions = i;
                            }
                        }
                    }
                }
                else
                {
                    return false;
                }
            }

            return true;
        }
    }
}
