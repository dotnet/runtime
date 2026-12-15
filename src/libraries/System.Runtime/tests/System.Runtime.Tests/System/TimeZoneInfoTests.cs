// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text.RegularExpressions;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;
using System.Reflection;

namespace System.Tests
{
    public static partial class TimeZoneInfoTests
    {
        private static TimeZoneInfo s_regLocal;
        private static TimeZoneInfo s_GMTLondon;
        private static TimeZoneInfo s_nairobiTz;
        private static TimeZoneInfo s_amsterdamTz;
        private static TimeZoneInfo s_johannesburgTz;
        private static TimeZoneInfo s_casablancaTz;
        private static TimeZoneInfo s_catamarcaTz;
        private static TimeZoneInfo s_LisbonTz;
        private static TimeZoneInfo s_NewfoundlandTz;

        private static bool s_localIsPST;
        private static bool s_regLocalSupportsDST;
        private static bool s_localSupportsDST;

        private static readonly int s_sydneyOffsetLastWeekOfMarch2006;

        static TimeZoneInfoTests()
        {
            s_regLocal = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneInfo.Local.Id); // in case DST is disabled on Local
            s_GMTLondon = TimeZoneInfo.FindSystemTimeZoneById(s_strGMT);
            s_nairobiTz = TimeZoneInfo.FindSystemTimeZoneById(s_strNairobi);
            s_amsterdamTz = TimeZoneInfo.FindSystemTimeZoneById(s_strAmsterdam);
            s_johannesburgTz = TimeZoneInfo.FindSystemTimeZoneById(s_strJohannesburg);
            s_casablancaTz = TimeZoneInfo.FindSystemTimeZoneById(s_strCasablanca);
            s_catamarcaTz = TimeZoneInfo.FindSystemTimeZoneById(s_strCatamarca);
            s_LisbonTz = TimeZoneInfo.FindSystemTimeZoneById(s_strLisbon);
            s_NewfoundlandTz = TimeZoneInfo.FindSystemTimeZoneById(s_strNewfoundland);

            s_localIsPST = TimeZoneInfo.Local.Id == s_strPacific;
            s_regLocalSupportsDST = s_regLocal.SupportsDaylightSavingTime;
            s_localSupportsDST = TimeZoneInfo.Local.SupportsDaylightSavingTime;

            s_sydneyOffsetLastWeekOfMarch2006 = s_isWindows ? 10 : 11;
        }

        //  Due to ICU size limitations, full daylight/standard names are not included for the browser.
        //  Name abbreviations, if available, are used instead
        public static IEnumerable<object[]> Platform_TimeZoneNamesTestData()
        {
            if (PlatformDetection.IsBrowser || PlatformDetection.IsWasi)
                return new TheoryData<TimeZoneInfo, string, string, string, string, string>
                {
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strPacific), "(UTC-08:00) America/Los_Angeles", null, "PST", "PDT", null },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strSydney), "(UTC+10:00) Australia/Sydney", null, "AEST", "AEDT", null },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strPerth), "(UTC+08:00) Australia/Perth", null, "AWST", "AWDT", null },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strIran), "(UTC+03:30) Asia/Tehran", null, "+0330", "+0430", null },

                    { s_NewfoundlandTz, "(UTC-03:30) America/St_Johns", null, "NST", "NDT", null },
                    { s_catamarcaTz, "(UTC-03:00) America/Argentina/Catamarca", null, "-03", "-02", null }
                };
            else if (PlatformDetection.IsAppleMobile)
                return new TheoryData<TimeZoneInfo, string, string, string, string, string>
                {
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strPacific), "(UTC-08:00) America/Los_Angeles", null, "Pacific Standard Time", "Pacific Daylight Time", "Pacific Summer Time" },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strSydney), "(UTC+10:00) Australia/Sydney", null, "Australian Eastern Standard Time", "Australian Eastern Daylight Time", null },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strPerth), "(UTC+08:00) Australia/Perth", null, "Australian Western Standard Time", "Australian Western Daylight Time", null },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strIran), "(UTC+03:30) Asia/Tehran", "(UTC+03:30) Iran Standard Time (Tehran)", "Iran Standard Time", "Iran Daylight Time", "Iran Summer Time" },
                    { s_NewfoundlandTz, "(UTC-03:30) America/St_Johns", null, "Newfoundland Standard Time", "Newfoundland Daylight Time", "Newfoundland Summer Time" },
                    { s_catamarcaTz, "(UTC-03:00) America/Argentina/Catamarca", null, "Argentina Standard Time", "Argentina Summer Time", null }
                };
            else if (PlatformDetection.IsWindows)
                return new TheoryData<TimeZoneInfo, string, string, string, string, string>
                {
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strPacific), "(UTC-08:00) Pacific Time (US & Canada)", null, "Pacific Standard Time", "Pacific Daylight Time", "Pacific Summer Time" },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strSydney), "(UTC+10:00) Canberra, Melbourne, Sydney", null, "AUS Eastern Standard Time", "AUS Eastern Daylight Time", "AUS Eastern Summer Time" },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strPerth), "(UTC+08:00) Perth", null, "W. Australia Standard Time", "W. Australia Daylight Time", "W. Australia Summer Time" },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strIran), "(UTC+03:30) Tehran", null, "Iran Standard Time", "Iran Daylight Time", "Iran Summer Time" },

                    { s_NewfoundlandTz, "(UTC-03:30) Newfoundland", null, "Newfoundland Standard Time", "Newfoundland Daylight Time", "Newfoundland Summer Time" },
                    { s_catamarcaTz, "(UTC-03:00) City of Buenos Aires", null, "Argentina Standard Time", "Argentina Daylight Time", "Argentina Summer Time" }
                };
            else
                return new TheoryData<TimeZoneInfo, string, string, string, string, string>
                {
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strPacific), "(UTC-08:00) Pacific Time (Los Angeles)", null, "Pacific Standard Time", "Pacific Daylight Time", "Pacific Summer Time"  },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strSydney), "(UTC+10:00) Eastern Australia Time (Sydney)", "(UTC+10:00) Australian Eastern Time (Sydney)", "Australian Eastern Standard Time", "Australian Eastern Daylight Time", null },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strPerth), "(UTC+08:00) Australian Western Standard Time (Perth)", null, "Australian Western Standard Time", "Australian Western Daylight Time", null },
                    { TimeZoneInfo.FindSystemTimeZoneById(s_strIran), "(UTC+03:30) Iran Time", "(UTC+03:30) Iran Standard Time (Tehran)", "Iran Standard Time", "Iran Daylight Time", "Iran Summer Time" },
                    { s_NewfoundlandTz, "(UTC-03:30) Newfoundland Time (St. John’s)", null, "Newfoundland Standard Time", "Newfoundland Daylight Time", null },
                    { s_catamarcaTz, "(UTC-03:00) Argentina Standard Time (Catamarca)", null, "Argentina Standard Time", "Argentina Summer Time", null }
                };
        }

        // We test the existence of a specific English time zone name to avoid failures on non-English platforms.
        [ConditionalTheory(typeof(TimeZoneInfoTests), nameof(IsEnglishUILanguage))]
        [MemberData(nameof(Platform_TimeZoneNamesTestData))]
        public static void Platform_TimeZoneNames(TimeZoneInfo tzi, string displayName, string alternativeDisplayName, string standardName, string daylightName, string alternativeDaylightName)
        {
            // Edge case - Optionally allow some characters to be absent in the display name.
            const string chars = ".’";
            foreach (char c in chars)
            {
                if (displayName.Contains(c, StringComparison.Ordinal) && !tzi.DisplayName.Contains(c, StringComparison.Ordinal))
                {
                    displayName = displayName.Replace(c.ToString(), "", StringComparison.Ordinal);
                }
            }

            Assert.True(displayName == tzi.DisplayName || alternativeDisplayName == tzi.DisplayName,
                         $"Display Name: Neither '{displayName}' nor '{alternativeDisplayName}' equal to '{tzi.DisplayName}'");
            Assert.Equal(standardName, tzi.StandardName);
            Assert.True(daylightName == tzi.DaylightName || alternativeDaylightName == tzi.DaylightName,
                         $"Daylight Name: Neither '{daylightName}' nor '{alternativeDaylightName}' equal to '{tzi.DaylightName}'");
        }

        [Fact]
        public static void LibyaTimeZone()
        {
            TimeZoneInfo tripoli;
            // Make sure first the timezone data is updated in the machine as it should include Libya Timezone
            try
            {
                tripoli = TimeZoneInfo.FindSystemTimeZoneById(s_strLibya);
                Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById(s_strLibya, out _));
            }
            catch (Exception /* TimeZoneNotFoundException in netstandard1.7 test*/ )
            {
                // Libya time zone not found
                Console.WriteLine("Warning: Libya time zone is not exist in this machine");
                Assert.False(TimeZoneInfo.TryFindSystemTimeZoneById(s_strLibya, out _));
                return;
            }

            var startOf2012 = new DateTime(2012, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var endOf2011 = startOf2012.AddTicks(-1);

            DateTime libyaLocalTime = TimeZoneInfo.ConvertTime(endOf2011, tripoli);
            DateTime expectResult = new DateTime(2012, 1, 1, 2, 0, 0).AddTicks(-1);
            Assert.True(libyaLocalTime.Equals(expectResult), string.Format("Expected {0} and got {1}", expectResult, libyaLocalTime));
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows)]
        public static void TestYukonTZ()
        {
            try
            {
                TimeZoneInfo yukon = TimeZoneInfo.FindSystemTimeZoneById("Yukon Standard Time");
                Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById("Yukon Standard Time", out _));

                // First, ensure we have the updated data
                TimeZoneInfo.AdjustmentRule[] rules = yukon.GetAdjustmentRules();
                if (rules.Length <= 0 || rules[rules.Length - 1].DateStart.Year != 2021 || rules[rules.Length - 1].DateEnd.Year != 9999)
                {
                    return;
                }

                TimeSpan minus7HoursSpan = new TimeSpan(-7, 0, 0);

                DateTimeOffset midnight = new DateTimeOffset(2021, 1, 1, 0, 0, 0, 0, minus7HoursSpan);
                DateTimeOffset beforeMidnight = new DateTimeOffset(2020, 12, 31, 23, 59, 59, 999, minus7HoursSpan);
                DateTimeOffset before1AM = new DateTimeOffset(2021, 1, 1, 0, 59, 59, 999, minus7HoursSpan);
                DateTimeOffset at1AM = new DateTimeOffset(2021, 1, 1, 1, 0, 0, 0, minus7HoursSpan);
                DateTimeOffset midnight2022 = new DateTimeOffset(2022, 1, 1, 0, 0, 0, 0, minus7HoursSpan);

                Assert.Equal(minus7HoursSpan, yukon.GetUtcOffset(midnight));
                Assert.Equal(minus7HoursSpan, yukon.GetUtcOffset(beforeMidnight));
                Assert.Equal(minus7HoursSpan, yukon.GetUtcOffset(before1AM));
                Assert.Equal(minus7HoursSpan, yukon.GetUtcOffset(at1AM));
                Assert.Equal(minus7HoursSpan, yukon.GetUtcOffset(midnight2022));
            }
            catch (TimeZoneNotFoundException)
            {
                // Some Windows versions don't carry the complete TZ data. Ignore the tests on such versions.
                Assert.False(TimeZoneInfo.TryFindSystemTimeZoneById("Yukon Standard Time", out _));
                return;
            }
        }

        [Theory]
        [InlineData("2019-12-31T20:00:00", "2020-01-01T01:00:00")]
        [InlineData("2019-12-31T20:30:00", "2020-01-01T01:30:00")]
        [InlineData("2020-12-31T20:00:00", "2020-12-31T23:00:00")]
        [InlineData("2020-12-31T20:30:00", "2020-12-31T23:30:00")]
        [PlatformSpecific(TestPlatforms.Windows)]
        public static void TestVolgogradTZ(string utcTime, string expectedVolgogradTime)
        {
            TimeZoneInfo volgogradTZ = TimeZoneInfo.FindSystemTimeZoneById("Volgograd Standard Time");
            DateTime dt = DateTime.ParseExact(utcTime, "s", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            DateTime convertedDt = TimeZoneInfo.ConvertTimeFromUtc(dt, volgogradTZ);
            Assert.Equal(DateTime.ParseExact(expectedVolgogradTime, "s", CultureInfo.InvariantCulture), convertedDt);
        }

        [Fact]
        public static void RussianTimeZone()
        {
            TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById(s_strRussian);
            Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById(s_strRussian, out _));
            var inputUtcDate = new DateTime(2013, 6, 1, 0, 0, 0, DateTimeKind.Utc);

            DateTime russiaTime = TimeZoneInfo.ConvertTime(inputUtcDate, tz);
            DateTime expectResult = new DateTime(2013, 6, 1, 4, 0, 0);
            Assert.True(russiaTime.Equals(expectResult), string.Format("Expected {0} and got {1}", expectResult, russiaTime));

            DateTime dt = new DateTime(2011, 12, 31, 23, 30, 0);
            TimeSpan o = tz.GetUtcOffset(dt);
            Assert.True(o.Equals(TimeSpan.FromHours(4)), string.Format("Expected {0} and got {1}", TimeSpan.FromHours(4), o));
        }

        [Fact]
        public static void CaseInsensitiveLookup()
        {
            Assert.Equal(TimeZoneInfo.FindSystemTimeZoneById(s_strBrasilia), TimeZoneInfo.FindSystemTimeZoneById(s_strBrasilia.ToLowerInvariant()));
            Assert.Equal(TimeZoneInfo.FindSystemTimeZoneById(s_strJohannesburg), TimeZoneInfo.FindSystemTimeZoneById(s_strJohannesburg.ToUpperInvariant()));

            // Populate internal cache with all timezones. The implementation takes different path for lookup by id
            // when all timezones are populated.
            TimeZoneInfo.GetSystemTimeZones();

            // The timezones used for the tests after GetSystemTimeZones calls have to be different from the ones used before GetSystemTimeZones to
            // exercise the rare path.
            Assert.Equal(TimeZoneInfo.FindSystemTimeZoneById(s_strSydney), TimeZoneInfo.FindSystemTimeZoneById(s_strSydney.ToLowerInvariant()));
            Assert.Equal(TimeZoneInfo.FindSystemTimeZoneById(s_strPerth), TimeZoneInfo.FindSystemTimeZoneById(s_strPerth.ToUpperInvariant()));
        }

        [Fact]
        public static void ConvertTime_DateTimeOffset_Invalid()
        {
            DateTimeOffset time1 = new DateTimeOffset(2006, 5, 12, 0, 0, 0, TimeSpan.Zero);

            VerifyConvertException<ArgumentNullException>(time1, null);

            // We catch TimeZoneNotFoundException in then netstandard1.7 tests

            VerifyConvertException<Exception>(time1, string.Empty);
            VerifyConvertException<Exception>(time1, "    ");
            VerifyConvertException<Exception>(time1, "\0");
            VerifyConvertException<Exception>(time1, "Pacific"); // whole string must match
            VerifyConvertException<Exception>(time1, "Pacific Standard Time Zone"); // no extra characters
            VerifyConvertException<Exception>(time1, " Pacific Standard Time"); // no leading space
            VerifyConvertException<Exception>(time1, "Pacific Standard Time "); // no trailing space
            VerifyConvertException<Exception>(time1, "\0Pacific Standard Time"); // no leading null
            VerifyConvertException<Exception>(time1, "Pacific Standard Time\0"); // no trailing null
            VerifyConvertException<Exception>(time1, "Pacific Standard Time\\  "); // no trailing null
            VerifyConvertException<Exception>(time1, "Pacific Standard Time\\Display");
            VerifyConvertException<Exception>(time1, "Pacific Standard Time\n"); // no trailing newline
            VerifyConvertException<Exception>(time1, new string('a', 256)); // long string
        }

        [Fact]
        public static void ConvertTime_DateTimeOffset_NearMinMaxValue()
        {
            VerifyConvert(DateTimeOffset.MaxValue, TimeZoneInfo.Utc.Id, DateTimeOffset.MaxValue);
            VerifyConvert(DateTimeOffset.MaxValue, s_strPacific, new DateTimeOffset(DateTime.MaxValue.AddHours(-8), new TimeSpan(-8, 0, 0)));
            VerifyConvert(DateTimeOffset.MaxValue, s_strSydney, DateTimeOffset.MaxValue);
            VerifyConvert(new DateTimeOffset(DateTime.MaxValue, new TimeSpan(5, 0, 0)), s_strSydney, DateTimeOffset.MaxValue);
            VerifyConvert(new DateTimeOffset(DateTime.MaxValue, new TimeSpan(11, 0, 0)), s_strSydney, new DateTimeOffset(DateTime.MaxValue, new TimeSpan(11, 0, 0)));
            VerifyConvert(DateTimeOffset.MaxValue.AddHours(-11), s_strSydney, new DateTimeOffset(DateTime.MaxValue, new TimeSpan(11, 0, 0)));
            VerifyConvert(DateTimeOffset.MaxValue.AddHours(-11.5), s_strSydney, new DateTimeOffset(DateTime.MaxValue.AddHours(-0.5), new TimeSpan(11, 0, 0)));
            VerifyConvert(new DateTimeOffset(DateTime.MaxValue.AddHours(-5), new TimeSpan(3, 0, 0)), s_strSydney, DateTimeOffset.MaxValue);

            VerifyConvert(DateTimeOffset.MinValue, TimeZoneInfo.Utc.Id, DateTimeOffset.MinValue);
            VerifyConvert(DateTimeOffset.MinValue, s_strSydney, new DateTimeOffset(DateTime.MinValue.AddHours(10), new TimeSpan(10, 0, 0)));
            VerifyConvert(DateTimeOffset.MinValue, s_strPacific, DateTimeOffset.MinValue);
            VerifyConvert(new DateTimeOffset(DateTime.MinValue, new TimeSpan(-3, 0, 0)), s_strPacific, DateTimeOffset.MinValue);
            VerifyConvert(new DateTimeOffset(DateTime.MinValue, new TimeSpan(-8, 0, 0)), s_strPacific, new DateTimeOffset(DateTime.MinValue, new TimeSpan(-8, 0, 0)));
            VerifyConvert(DateTimeOffset.MinValue.AddHours(8), s_strPacific, new DateTimeOffset(DateTime.MinValue, new TimeSpan(-8, 0, 0)));
            VerifyConvert(DateTimeOffset.MinValue.AddHours(8.5), s_strPacific, new DateTimeOffset(DateTime.MinValue.AddHours(0.5), new TimeSpan(-8, 0, 0)));
            VerifyConvert(new DateTimeOffset(DateTime.MinValue.AddHours(5), new TimeSpan(-3, 0, 0)), s_strPacific, new DateTimeOffset(DateTime.MinValue, new TimeSpan(-8, 0, 0)));

            VerifyConvert(DateTime.MaxValue, s_strPacific, s_strSydney, DateTime.MaxValue);
            VerifyConvert(DateTime.MaxValue.AddHours(-19), s_strPacific, s_strSydney, DateTime.MaxValue);
            VerifyConvert(DateTime.MaxValue.AddHours(-19.5), s_strPacific, s_strSydney, DateTime.MaxValue.AddHours(-0.5));

            VerifyConvert(DateTime.MinValue, s_strSydney, s_strPacific, DateTime.MinValue);

            TimeSpan earlyTimesDifference = GetEarlyTimesOffset(s_strSydney) - GetEarlyTimesOffset(s_strPacific);
            VerifyConvert(DateTime.MinValue + earlyTimesDifference, s_strSydney, s_strPacific, DateTime.MinValue);
            VerifyConvert(DateTime.MinValue.AddHours(0.5) + earlyTimesDifference, s_strSydney, s_strPacific, DateTime.MinValue.AddHours(0.5));
        }

        [Theory]
        [InlineData(4, 3, 1, 13, 15, 0, 13, 15)]   // UTC+4 to UTC+3: subtract 1 hour
        [InlineData(5, 3, 2, 30, 0, 0, 30, 0)]      // UTC+5 to UTC+3: subtract 2 hours
        [InlineData(3, 4, 0, 30, 0, 1, 30, 0)]      // UTC+3 to UTC+4: add 1 hour
        [InlineData(8, 3, 4, 0, 0, 0, 0, 0)]        // UTC+8 to UTC+3: subtract 5 hours, result is MinValue boundary
        public static void ConvertTime_DateTime_NearMinValue_PositiveOffsetZones(
            int sourceOffsetHours, int destOffsetHours,
            int inputHour, int inputMinute, int inputSecond,
            int expectedHour, int expectedMinute, int expectedSecond)
        {
            TimeZoneInfo sourceTimeZone = TimeZoneInfo.CreateCustomTimeZone($"UTC+{sourceOffsetHours}", TimeSpan.FromHours(sourceOffsetHours), $"UTC+{sourceOffsetHours}", $"UTC+{sourceOffsetHours}");
            TimeZoneInfo destTimeZone = TimeZoneInfo.CreateCustomTimeZone($"UTC+{destOffsetHours}", TimeSpan.FromHours(destOffsetHours), $"UTC+{destOffsetHours}", $"UTC+{destOffsetHours}");

            DateTime earlyDate = new DateTime(0001, 01, 01, inputHour, inputMinute, inputSecond);
            DateTime converted = TimeZoneInfo.ConvertTime(earlyDate, sourceTimeZone, destTimeZone);

            DateTime expected = new DateTime(0001, 01, 01, expectedHour, expectedMinute, expectedSecond);
            Assert.Equal(expected, converted);
        }

        [Theory]
        [InlineData(-4, -3, 22, 46, 45, 23, 46, 45)]   // UTC-4 to UTC-3: add 1 hour
        [InlineData(-3, -4, 23, 46, 45, 22, 46, 45)]   // UTC-3 to UTC-4: subtract 1 hour
        [InlineData(-3, -8, 23, 0, 0, 18, 0, 0)]       // UTC-3 to UTC-8: subtract 5 hours
        public static void ConvertTime_DateTime_NearMaxValue_NegativeOffsetZones(
            int sourceOffsetHours, int destOffsetHours,
            int inputHour, int inputMinute, int inputSecond,
            int expectedHour, int expectedMinute, int expectedSecond)
        {
            TimeZoneInfo sourceTimeZone = TimeZoneInfo.CreateCustomTimeZone($"UTC{sourceOffsetHours}", TimeSpan.FromHours(sourceOffsetHours), $"UTC{sourceOffsetHours}", $"UTC{sourceOffsetHours}");
            TimeZoneInfo destTimeZone = TimeZoneInfo.CreateCustomTimeZone($"UTC{destOffsetHours}", TimeSpan.FromHours(destOffsetHours), $"UTC{destOffsetHours}", $"UTC{destOffsetHours}");

            DateTime lateDate = new DateTime(9999, 12, 31, inputHour, inputMinute, inputSecond);
            DateTime converted = TimeZoneInfo.ConvertTime(lateDate, sourceTimeZone, destTimeZone);

            DateTime expected = new DateTime(9999, 12, 31, expectedHour, expectedMinute, expectedSecond);
            Assert.Equal(expected, converted);
        }

        [Fact]
        public static void ConvertTime_DateTimeOffset_VariousSystemTimeZones()
        {
            var time1 = new DateTimeOffset(2006, 5, 12, 5, 17, 42, new TimeSpan(-7, 0, 0));
            var time2 = new DateTimeOffset(2006, 5, 12, 22, 17, 42, new TimeSpan(10, 0, 0));
            VerifyConvert(time1, s_strSydney, time2);
            VerifyConvert(time2, s_strPacific, time1);

            time1 = new DateTimeOffset(2006, 3, 14, 9, 47, 12, new TimeSpan(-8, 0, 0));
            time2 = new DateTimeOffset(2006, 3, 15, 4, 47, 12, new TimeSpan(11, 0, 0));
            VerifyConvert(time1, s_strSydney, time2);
            VerifyConvert(time2, s_strPacific, time1);

            time1 = new DateTimeOffset(2006, 11, 5, 1, 3, 0, new TimeSpan(-8, 0, 0));
            time2 = new DateTimeOffset(2006, 11, 5, 20, 3, 0, new TimeSpan(11, 0, 0));
            VerifyConvert(time1, s_strSydney, time2);
            VerifyConvert(time2, s_strPacific, time1);

            time1 = new DateTimeOffset(1987, 1, 1, 2, 3, 0, new TimeSpan(-8, 0, 0));
            time2 = new DateTimeOffset(1987, 1, 1, 21, 3, 0, new TimeSpan(11, 0, 0));
            VerifyConvert(time1, s_strSydney, time2);
            VerifyConvert(time2, s_strPacific, time1);

            time1 = new DateTimeOffset(2001, 5, 12, 5, 17, 42, new TimeSpan(1, 0, 0));
            time2 = new DateTimeOffset(2001, 5, 12, 17, 17, 42, new TimeSpan(13, 0, 0));
            VerifyConvert(time1, s_strTonga, time2);
            VerifyConvert(time2, s_strGMT, time1);
            VerifyConvert(time1, s_strGMT, time1);
            VerifyConvert(time2, s_strTonga, time2);

            time1 = new DateTimeOffset(2003, 3, 30, 5, 19, 20, new TimeSpan(1, 0, 0));
            time2 = new DateTimeOffset(2003, 3, 30, 17, 19, 20, new TimeSpan(13, 0, 0));
            VerifyConvert(time1, s_strTonga, time2);
            VerifyConvert(time2, s_strGMT, time1);
            VerifyConvert(time1, s_strGMT, time1);
            VerifyConvert(time2, s_strTonga, time2);

            time1 = new DateTimeOffset(2003, 3, 30, 1, 20, 1, new TimeSpan(0, 0, 0));
            var time1a = new DateTimeOffset(2003, 3, 30, 2, 20, 1, new TimeSpan(1, 0, 0));
            time2 = new DateTimeOffset(2003, 3, 30, 14, 20, 1, new TimeSpan(13, 0, 0));
            VerifyConvert(time1, s_strTonga, time2);
            VerifyConvert(time1a, s_strTonga, time2);
            VerifyConvert(time2, s_strGMT, time1a);
            VerifyConvert(time1, s_strGMT, time1a);  // invalid hour
            VerifyConvert(time1a, s_strGMT, time1a);
            VerifyConvert(time2, s_strTonga, time2);

            time1 = new DateTimeOffset(2003, 3, 30, 0, 0, 23, new TimeSpan(0, 0, 0));
            time2 = new DateTimeOffset(2003, 3, 30, 13, 0, 23, new TimeSpan(13, 0, 0));
            VerifyConvert(time1, s_strTonga, time2);
            VerifyConvert(time2, s_strGMT, time1);
            VerifyConvert(time1, s_strGMT, time1);
            VerifyConvert(time2, s_strTonga, time2);

            time1 = new DateTimeOffset(2003, 10, 26, 1, 30, 0, new TimeSpan(0)); // ambiguous (STD)
            time1a = new DateTimeOffset(2003, 10, 26, 1, 30, 0, new TimeSpan(1, 0, 0)); // ambiguous (DLT)
            time2 = new DateTimeOffset(2003, 10, 26, 14, 30, 0, new TimeSpan(13, 0, 0));
            VerifyConvert(time1, s_strTonga, time2);
            VerifyConvert(time2, s_strGMT, time1);
            VerifyConvert(time1, s_strGMT, time1);
            VerifyConvert(time2, s_strTonga, time2);
            VerifyConvert(time1a, s_strTonga, time2.AddHours(-1));
            VerifyConvert(time1a, s_strGMT, time1a);

            time1 = new DateTimeOffset(2003, 10, 25, 14, 0, 0, new TimeSpan(1, 0, 0));
            time2 = new DateTimeOffset(2003, 10, 26, 2, 0, 0, new TimeSpan(13, 0, 0));
            VerifyConvert(time1, s_strTonga, time2);
            VerifyConvert(time2, s_strGMT, time1);
            VerifyConvert(time1, s_strGMT, time1);
            VerifyConvert(time2, s_strTonga, time2);

            time1 = new DateTimeOffset(2003, 10, 26, 2, 20, 0, new TimeSpan(0));
            time2 = new DateTimeOffset(2003, 10, 26, 15, 20, 0, new TimeSpan(13, 0, 0));
            VerifyConvert(time1, s_strTonga, time2);
            VerifyConvert(time2, s_strGMT, time1);
            VerifyConvert(time1, s_strGMT, time1);
            VerifyConvert(time2, s_strTonga, time2);

            time1 = new DateTimeOffset(2003, 10, 26, 3, 0, 1, new TimeSpan(0));
            time2 = new DateTimeOffset(2003, 10, 26, 16, 0, 1, new TimeSpan(13, 0, 0));
            VerifyConvert(time1, s_strTonga, time2);
            VerifyConvert(time2, s_strGMT, time1);
            VerifyConvert(time1, s_strGMT, time1);
            VerifyConvert(time2, s_strTonga, time2);

            var time3 = new DateTime(2001, 5, 12, 5, 17, 42);
            VerifyConvert(time3, s_strGMT, s_strTonga, time3.AddHours(12));
            VerifyConvert(time3, s_strTonga, s_strGMT, time3.AddHours(-12));
            time3 = new DateTime(2003, 3, 30, 5, 19, 20);
            VerifyConvert(time3, s_strGMT, s_strTonga, time3.AddHours(12));
            VerifyConvert(time3, s_strTonga, s_strGMT, time3.AddHours(-13));
            time3 = new DateTime(2003, 3, 30, 1, 20, 1);
            VerifyConvertException<ArgumentException>(time3, s_strGMT, s_strTonga); // invalid time
            VerifyConvert(time3, s_strTonga, s_strGMT, time3.AddHours(-13));
            time3 = new DateTime(2003, 3, 30, 0, 0, 23);
            VerifyConvert(time3, s_strGMT, s_strTonga, time3.AddHours(13));
            VerifyConvert(time3, s_strTonga, s_strGMT, time3.AddHours(-13));
            time3 = new DateTime(2003, 10, 26, 2, 0, 0); // ambiguous
            VerifyConvert(time3, s_strGMT, s_strTonga, time3.AddHours(13));
            VerifyConvert(time3, s_strTonga, s_strGMT, time3.AddHours(-12));
            time3 = new DateTime(2003, 10, 26, 2, 20, 0);
            VerifyConvert(time3, s_strGMT, s_strTonga, time3.AddHours(13)); // ambiguous
            VerifyConvert(time3, s_strTonga, s_strGMT, time3.AddHours(-12));
            time3 = new DateTime(2003, 10, 26, 3, 0, 1);
            VerifyConvert(time3, s_strGMT, s_strTonga, time3.AddHours(13));
            VerifyConvert(time3, s_strTonga, s_strGMT, time3.AddHours(-12));

            // Iran has Utc offset 4:30 during the DST and 3:30 during standard time.
            time3 = new DateTime(2018, 4, 20, 7, 0, 0, DateTimeKind.Utc);
            VerifyConvert(time3, s_strIran, time3.AddHours(4.5), DateTimeKind.Unspecified); // DST time

            time3 = new DateTime(2018, 1, 20, 7, 0, 0, DateTimeKind.Utc);
            VerifyConvert(time3, s_strIran, time3.AddHours(3.5), DateTimeKind.Unspecified); // DST time
        }

        [Fact]
        public static void ConvertTime_SameTimeZones()
        {
            var time1 = new DateTimeOffset(2003, 10, 26, 3, 0, 1, new TimeSpan(-2, 0, 0));
            VerifyConvert(time1, s_strBrasil, time1);
            time1 = new DateTimeOffset(2006, 5, 12, 5, 17, 42, new TimeSpan(-3, 0, 0));
            VerifyConvert(time1, s_strBrasil, time1);
            time1 = new DateTimeOffset(2006, 3, 28, 9, 47, 12, new TimeSpan(-3, 0, 0));
            VerifyConvert(time1, s_strBrasil, time1);
            time1 = new DateTimeOffset(2006, 11, 5, 1, 3, 0, new TimeSpan(-2, 0, 0));
            VerifyConvert(time1, s_strBrasil, time1);
            time1 = new DateTimeOffset(2006, 10, 15, 2, 30, 0, new TimeSpan(-2, 0, 0));  // invalid
            VerifyConvert(time1, s_strBrasil, time1.ToOffset(new TimeSpan(-3, 0, 0)));
            time1 = new DateTimeOffset(2006, 2, 12, 1, 30, 0, new TimeSpan(-3, 0, 0));  // ambiguous
            VerifyConvert(time1, s_strBrasil, time1);
            time1 = new DateTimeOffset(2006, 2, 12, 1, 30, 0, new TimeSpan(-2, 0, 0));  // ambiguous
            VerifyConvert(time1, s_strBrasil, time1);

            time1 = new DateTimeOffset(2003, 10, 26, 3, 0, 1, new TimeSpan(-8, 0, 0));
            VerifyConvert(time1, s_strPacific, time1);
            time1 = new DateTimeOffset(2006, 5, 12, 5, 17, 42, new TimeSpan(-7, 0, 0));
            VerifyConvert(time1, s_strPacific, time1);
            time1 = new DateTimeOffset(2006, 3, 28, 9, 47, 12, new TimeSpan(-8, 0, 0));
            VerifyConvert(time1, s_strPacific, time1);
            time1 = new DateTimeOffset(2006, 11, 5, 1, 3, 0, new TimeSpan(-8, 0, 0));
            VerifyConvert(time1, s_strPacific, time1);

            time1 = new DateTimeOffset(1964, 6, 19, 12, 45, 10, new TimeSpan(0));
            VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1);
            time1 = new DateTimeOffset(2003, 10, 26, 3, 0, 1, new TimeSpan(-8, 0, 0));
            VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.ToUniversalTime());
            time1 = new DateTimeOffset(2006, 3, 28, 9, 47, 12, new TimeSpan(-3, 0, 0));
            VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.ToUniversalTime());
        }

        [Fact]
        public static void ConvertTime_DateTime_NearMinAndMaxValue()
        {
            DateTime time1 = new DateTime(2006, 5, 12);

            DateTime utcMaxValue = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
            VerifyConvert(utcMaxValue, s_strSydney, DateTime.MaxValue);
            VerifyConvert(utcMaxValue.AddHours(-11), s_strSydney, DateTime.MaxValue);
            VerifyConvert(utcMaxValue.AddHours(-11.5), s_strSydney, DateTime.MaxValue.AddHours(-0.5));
            VerifyConvert(utcMaxValue, s_strPacific, DateTime.MaxValue.AddHours(-8));
            DateTime utcMinValue = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc);
            VerifyConvert(utcMinValue, s_strPacific, DateTime.MinValue);

            TimeSpan earlyTimesOffsetPacific = GetEarlyTimesOffset(s_strPacific);
            earlyTimesOffsetPacific = earlyTimesOffsetPacific.Negate(); // Pacific is behind UTC, so negate for a positive value
            VerifyConvert(utcMinValue + earlyTimesOffsetPacific, s_strPacific, DateTime.MinValue);
            VerifyConvert(utcMinValue.AddHours(0.5) + earlyTimesOffsetPacific, s_strPacific, DateTime.MinValue.AddHours(0.5));

            TimeSpan earlyTimesOffsetSydney = GetEarlyTimesOffset(s_strSydney);
            VerifyConvert(utcMinValue, s_strSydney, DateTime.MinValue + earlyTimesOffsetSydney);
        }

        [Fact]
        public static void ConverTime_DateTime_VariousSystemTimeZonesTest()
        {
            var time1utc = new DateTime(2006, 5, 12, 5, 17, 42, DateTimeKind.Utc);
            var time1 = new DateTime(2006, 5, 12, 5, 17, 42);
            VerifyConvert(time1utc, s_strPacific, time1.AddHours(-7));
            VerifyConvert(time1utc, s_strSydney, time1.AddHours(10));
            VerifyConvert(time1utc, s_strGMT, time1.AddHours(1));
            VerifyConvert(time1utc, s_strTonga, time1.AddHours(13));
            time1utc = new DateTime(2006, 3, 28, 9, 47, 12, DateTimeKind.Utc);
            time1 = new DateTime(2006, 3, 28, 9, 47, 12);
            VerifyConvert(time1utc, s_strPacific, time1.AddHours(-8));
            VerifyConvert(time1utc, s_strSydney, time1.AddHours(s_sydneyOffsetLastWeekOfMarch2006));
            time1utc = new DateTime(2006, 11, 5, 1, 3, 0, DateTimeKind.Utc);
            time1 = new DateTime(2006, 11, 5, 1, 3, 0);
            VerifyConvert(time1utc, s_strPacific, time1.AddHours(-8));
            VerifyConvert(time1utc, s_strSydney, time1.AddHours(11));
            time1utc = new DateTime(1987, 1, 1, 2, 3, 0, DateTimeKind.Utc);
            time1 = new DateTime(1987, 1, 1, 2, 3, 0);
            VerifyConvert(time1utc, s_strPacific, time1.AddHours(-8));
            VerifyConvert(time1utc, s_strSydney, time1.AddHours(11));

            time1utc = new DateTime(2003, 3, 30, 0, 0, 23, DateTimeKind.Utc);
            time1 = new DateTime(2003, 3, 30, 0, 0, 23);
            VerifyConvert(time1utc, s_strGMT, time1);
            time1utc = new DateTime(2003, 3, 30, 2, 0, 24, DateTimeKind.Utc);
            time1 = new DateTime(2003, 3, 30, 2, 0, 24);
            VerifyConvert(time1utc, s_strGMT, time1.AddHours(1));
            time1utc = new DateTime(2003, 3, 30, 5, 19, 20, DateTimeKind.Utc);
            time1 = new DateTime(2003, 3, 30, 5, 19, 20);
            VerifyConvert(time1utc, s_strGMT, time1.AddHours(1));
            time1utc = new DateTime(2003, 10, 26, 2, 0, 0, DateTimeKind.Utc);
            time1 = new DateTime(2003, 10, 26, 2, 0, 0); // ambiguous
            VerifyConvert(time1utc, s_strGMT, time1);
            time1utc = new DateTime(2003, 10, 26, 2, 20, 0, DateTimeKind.Utc);
            time1 = new DateTime(2003, 10, 26, 2, 20, 0);
            VerifyConvert(time1utc, s_strGMT, time1); // ambiguous
            time1utc = new DateTime(2003, 10, 26, 3, 0, 1, DateTimeKind.Utc);
            time1 = new DateTime(2003, 10, 26, 3, 0, 1);
            VerifyConvert(time1utc, s_strGMT, time1);

            time1utc = new DateTime(2005, 3, 30, 0, 0, 23, DateTimeKind.Utc);
            time1 = new DateTime(2005, 3, 30, 0, 0, 23);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(8));

            time1 = new DateTime(2006, 5, 12, 5, 17, 42);
            VerifyConvert(time1, s_strPacific, s_strSydney, time1.AddHours(17));
            VerifyConvert(time1, s_strSydney, s_strPacific, time1.AddHours(-17));
            time1 = new DateTime(2006, 3, 28, 9, 47, 12);
            VerifyConvert(time1, s_strPacific, s_strSydney, time1.AddHours(s_sydneyOffsetLastWeekOfMarch2006 + 8));
            VerifyConvert(time1, s_strSydney, s_strPacific, time1.AddHours(-(s_sydneyOffsetLastWeekOfMarch2006 + 8)));
            time1 = new DateTime(2006, 11, 5, 1, 3, 0);
            VerifyConvert(time1, s_strPacific, s_strSydney, time1.AddHours(19));
            VerifyConvert(time1, s_strSydney, s_strPacific, time1.AddHours(-19));
            time1 = new DateTime(1987, 1, 1, 2, 3, 0);
            VerifyConvert(time1, s_strPacific, s_strSydney, time1.AddHours(19));
            VerifyConvert(time1, s_strSydney, s_strPacific, time1.AddHours(-19));
        }

        [Fact]
        public static void ConvertTime_DateTime_PerthRules()
        {
            var time1utc = new DateTime(2005, 12, 31, 15, 59, 59, DateTimeKind.Utc);
            var time1 = new DateTime(2005, 12, 31, 15, 59, 59);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(8));
            time1utc = new DateTime(2005, 12, 31, 16, 0, 0, DateTimeKind.Utc);
            time1 = new DateTime(2005, 12, 31, 16, 0, 0);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(8));
            time1utc = new DateTime(2005, 12, 31, 16, 30, 0, DateTimeKind.Utc);
            time1 = new DateTime(2005, 12, 31, 16, 30, 0);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(8));
            time1utc = new DateTime(2005, 12, 31, 23, 59, 59, DateTimeKind.Utc);
            time1 = new DateTime(2005, 12, 31, 23, 59, 59);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(8));
            time1utc = new DateTime(2006, 1, 1, 0, 1, 1, DateTimeKind.Utc);
            time1 = new DateTime(2006, 1, 1, 0, 1, 1);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(8));

            // 2006 rule in effect
            time1utc = new DateTime(2006, 5, 12, 2, 0, 0, DateTimeKind.Utc);
            time1 = new DateTime(2006, 5, 12, 2, 0, 0);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(8));

            // begin dst
            time1utc = new DateTime(2006, 11, 30, 17, 59, 59, DateTimeKind.Utc);
            time1 = new DateTime(2006, 11, 30, 17, 59, 59);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(8));
            time1utc = new DateTime(2006, 11, 30, 18, 0, 0, DateTimeKind.Utc);
            time1 = new DateTime(2006, 12, 1, 2, 0, 0);
            VerifyConvert(time1utc, s_strPerth, time1);

            time1utc = new DateTime(2006, 12, 31, 15, 59, 59, DateTimeKind.Utc);
            time1 = new DateTime(2006, 12, 31, 15, 59, 59);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(9));

            // 2007 rule
            time1utc = new DateTime(2006, 12, 31, 20, 1, 2, DateTimeKind.Utc);
            time1 = new DateTime(2006, 12, 31, 20, 1, 2);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(9));
            // end dst
            time1utc = new DateTime(2007, 3, 24, 16, 0, 0, DateTimeKind.Utc);
            time1 = new DateTime(2007, 3, 24, 16, 0, 0);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(9));
            time1utc = new DateTime(2007, 3, 24, 17, 0, 0, DateTimeKind.Utc);
            time1 = new DateTime(2007, 3, 24, 17, 0, 0);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(9));
            time1utc = new DateTime(2007, 3, 24, 18, 0, 0, DateTimeKind.Utc);
            time1 = new DateTime(2007, 3, 24, 18, 0, 0);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(8));
            time1utc = new DateTime(2007, 3, 24, 19, 0, 0, DateTimeKind.Utc);
            time1 = new DateTime(2007, 3, 24, 19, 0, 0);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(8));
            // begin dst
            time1utc = new DateTime(2008, 10, 25, 17, 59, 59, DateTimeKind.Utc);
            time1 = new DateTime(2008, 10, 25, 17, 59, 59);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(8));
            time1utc = new DateTime(2008, 10, 25, 18, 0, 0, DateTimeKind.Utc);
            time1 = new DateTime(2008, 10, 25, 18, 0, 0);
            VerifyConvert(time1utc, s_strPerth, time1.AddHours(9));
        }

        [Fact]
        public static void ConvertTime_DateTime_UtcToLocal()
        {
            if (s_localIsPST)
            {
                var time1 = new DateTime(2006, 4, 2, 1, 30, 0);
                var time1utc = new DateTime(2006, 4, 2, 1, 30, 0, DateTimeKind.Utc);
                VerifyConvert(time1utc.Subtract(s_regLocal.GetUtcOffset(time1utc)), TimeZoneInfo.Local.Id, time1);

                // Converts to "Pacific Standard Time" not actual Local, so historical rules are always respected
                int delta = s_regLocalSupportsDST ? 1 : 0;
                time1 = new DateTime(2006, 4, 2, 1, 30, 0); // no DST (U.S. Pacific)
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);
                time1 = new DateTime(2006, 4, 2, 3, 30, 0); // DST (U.S. Pacific)
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8 - delta), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);
                time1 = new DateTime(2006, 10, 29, 0, 30, 0);  // DST (U.S. Pacific)
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8 - delta), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);
                time1 = new DateTime(2006, 10, 29, 1, 30, 0);  // ambiguous hour (U.S. Pacific)
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8 - delta), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);
                time1 = new DateTime(2006, 10, 29, 2, 30, 0);  // no DST (U.S. Pacific)
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);

                // 2007 rule
                time1 = new DateTime(2007, 3, 11, 1, 30, 0); // no DST (U.S. Pacific)
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);
                time1 = new DateTime(2007, 3, 11, 3, 30, 0); // DST (U.S. Pacific)
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8 - delta), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);
                time1 = new DateTime(2007, 11, 4, 0, 30, 0);  // DST (U.S. Pacific)
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8 - delta), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);
                time1 = new DateTime(2007, 11, 4, 1, 30, 0);  // ambiguous hour (U.S. Pacific)
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8 - delta), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);
                time1 = new DateTime(2007, 11, 4, 2, 30, 0);  // no DST (U.S. Pacific)
                VerifyConvert(DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc), TimeZoneInfo.Local.Id, time1);
            }
        }

        [Fact]
        public static void ConvertTime_DateTime_LocalToSystem()
        {
            var time1 = new DateTime(2006, 5, 12, 5, 17, 42);
            var time1local = new DateTime(2006, 5, 12, 5, 17, 42, DateTimeKind.Local);
            var localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1, s_strSydney, time1.Subtract(localOffset).AddHours(10));
            VerifyConvert(time1local, s_strSydney, time1.Subtract(localOffset).AddHours(10));
            VerifyConvert(time1, s_strPacific, time1.Subtract(localOffset).AddHours(-7));
            VerifyConvert(time1local, s_strPacific, time1.Subtract(localOffset).AddHours(-7));

            time1 = new DateTime(2006, 3, 28, 9, 47, 12);
            time1local = new DateTime(2006, 3, 28, 9, 47, 12, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1, s_strSydney, time1.Subtract(localOffset).AddHours(s_sydneyOffsetLastWeekOfMarch2006));
            VerifyConvert(time1local, s_strSydney, time1.Subtract(localOffset).AddHours(s_sydneyOffsetLastWeekOfMarch2006));

            VerifyConvert(time1, s_strPacific, time1.Subtract(localOffset).AddHours(-8));
            VerifyConvert(time1local, s_strPacific, time1.Subtract(localOffset).AddHours(-8));

            time1 = new DateTime(2006, 11, 5, 1, 3, 0);
            time1local = new DateTime(2006, 11, 5, 1, 3, 0, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1, s_strSydney, time1.Subtract(localOffset).AddHours(11));
            VerifyConvert(time1local, s_strSydney, time1.Subtract(localOffset).AddHours(11));
            VerifyConvert(time1, s_strPacific, time1.Subtract(localOffset).AddHours(-8));
            VerifyConvert(time1local, s_strPacific, time1.Subtract(localOffset).AddHours(-8));
            time1 = new DateTime(1987, 1, 1, 2, 3, 0);
            time1local = new DateTime(1987, 1, 1, 2, 3, 0, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1, s_strSydney, time1.Subtract(localOffset).AddHours(11));
            VerifyConvert(time1local, s_strSydney, time1.Subtract(localOffset).AddHours(11));
            VerifyConvert(time1, s_strPacific, time1.Subtract(localOffset).AddHours(-8));
            VerifyConvert(time1local, s_strPacific, time1.Subtract(localOffset).AddHours(-8));

            time1 = new DateTime(2001, 5, 12, 5, 17, 42);
            time1local = new DateTime(2001, 5, 12, 5, 17, 42, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            var gmtOffset = s_GMTLondon.GetUtcOffset(TimeZoneInfo.ConvertTime(time1, s_myUtc));
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1local, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            VerifyConvert(time1local, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            time1 = new DateTime(2003, 1, 30, 5, 19, 20);
            time1local = new DateTime(2003, 1, 30, 5, 19, 20, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            gmtOffset = s_GMTLondon.GetUtcOffset(TimeZoneInfo.ConvertTime(time1, s_myUtc));
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1local, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            VerifyConvert(time1local, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            time1 = new DateTime(2003, 1, 30, 3, 20, 1);
            time1local = new DateTime(2003, 1, 30, 3, 20, 1, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            gmtOffset = s_GMTLondon.GetUtcOffset(TimeZoneInfo.ConvertTime(time1, s_myUtc));
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1local, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            VerifyConvert(time1local, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            time1 = new DateTime(2003, 1, 30, 0, 0, 23);
            time1local = new DateTime(2003, 1, 30, 0, 0, 23, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            gmtOffset = s_GMTLondon.GetUtcOffset(TimeZoneInfo.ConvertTime(time1, s_myUtc));
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1local, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            VerifyConvert(time1local, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            time1 = new DateTime(2003, 11, 26, 0, 0, 0);
            time1local = new DateTime(2003, 11, 26, 0, 0, 0, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            gmtOffset = s_GMTLondon.GetUtcOffset(TimeZoneInfo.ConvertTime(time1, s_myUtc));
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1local, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            VerifyConvert(time1local, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            time1 = new DateTime(2003, 11, 26, 6, 20, 0);
            time1local = new DateTime(2003, 11, 26, 6, 20, 0, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            gmtOffset = s_GMTLondon.GetUtcOffset(TimeZoneInfo.ConvertTime(time1, s_myUtc));
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1local, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            VerifyConvert(time1local, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            time1 = new DateTime(2003, 11, 26, 3, 0, 1);
            time1local = new DateTime(2003, 11, 26, 3, 0, 1, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            gmtOffset = s_GMTLondon.GetUtcOffset(TimeZoneInfo.ConvertTime(time1, s_myUtc));
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1local, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
            VerifyConvert(time1local, s_strGMT, time1.Subtract(localOffset).Add(gmtOffset));
        }

        [Fact]
        public static void ConvertTime_DateTime_LocalToLocal()
        {
            if (s_localIsPST)
            {
                var time1 = new DateTime(1964, 6, 19, 12, 45, 10);
                VerifyConvert(time1, TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal));

                int delta = TimeZoneInfo.Local.Equals(s_regLocal) ? 0 : 1;
                time1 = new DateTime(2007, 3, 11, 1, 0, 0);  // just before DST transition
                VerifyConvert(time1, TimeZoneInfo.Local.Id, time1);
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id, time1);
                time1 = new DateTime(2007, 3, 11, 2, 0, 0);  // invalid (U.S. Pacific)
                if (s_localSupportsDST)
                {
                    VerifyConvertException<ArgumentException>(time1, TimeZoneInfo.Local.Id);
                    VerifyConvertException<ArgumentException>(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id);
                }
                else
                {
                    VerifyConvert(time1, TimeZoneInfo.Local.Id, time1.AddHours(delta));
                    VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id, time1.AddHours(delta));
                }
                time1 = new DateTime(2007, 3, 11, 3, 0, 0);  // just after DST transition (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Local.Id, time1.AddHours(delta));
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id, time1.AddHours(delta));
                time1 = new DateTime(2007, 11, 4, 0, 30, 0);  // just before DST transition (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Local.Id, time1.AddHours(delta));
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id, time1.AddHours(delta));
                time1 = (new DateTime(2007, 11, 4, 1, 30, 0, DateTimeKind.Local)).ToUniversalTime().AddHours(-1).ToLocalTime();  // DST half of repeated hour (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Local.Id, time1.AddHours(delta), DateTimeKind.Unspecified);
                time1 = new DateTime(2007, 11, 4, 1, 30, 0);  // ambiguous (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Local.Id, time1);
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id, time1);
                time1 = new DateTime(2007, 11, 4, 2, 30, 0);  // just after DST transition (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Local.Id, time1);
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id, time1);

                time1 = new DateTime(2004, 4, 4, 0, 0, 0);
                VerifyConvert(time1, TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal));
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal));
                time1 = new DateTime(2004, 4, 4, 4, 0, 0);
                VerifyConvert(time1, TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal));
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal));
                time1 = new DateTime(2004, 10, 31, 0, 30, 0);
                VerifyConvert(time1, TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal));
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal));
                time1 = (new DateTime(2004, 10, 31, 1, 30, 0, DateTimeKind.Local)).ToUniversalTime().AddHours(-1).ToLocalTime();
                VerifyConvert(time1, TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal), DateTimeKind.Unspecified);
                time1 = new DateTime(2004, 10, 31, 1, 30, 0);
                VerifyConvert(time1, TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal));
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal));
                time1 = new DateTime(2004, 10, 31, 3, 0, 0);
                VerifyConvert(time1, TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal));
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Local.Id, TimeZoneInfo.ConvertTime(time1, s_regLocal));
            }
        }

        [Fact]
        public static void ConvertTime_DateTime_LocalToUtc()
        {
            var time1 = new DateTime(1964, 6, 19, 12, 45, 10);
            VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.Subtract(TimeZoneInfo.Local.GetUtcOffset(time1)), DateTimeKind.Utc);
            VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.Subtract(TimeZoneInfo.Local.GetUtcOffset(time1)), DateTimeKind.Utc);
            // invalid/ambiguous times in Local
            time1 = new DateTime(2006, 5, 12, 7, 34, 59);
            VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.Subtract(TimeZoneInfo.Local.GetUtcOffset(time1)), DateTimeKind.Utc);
            VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.Subtract(TimeZoneInfo.Local.GetUtcOffset(time1)), DateTimeKind.Utc);

            if (s_localIsPST)
            {
                int delta = s_localSupportsDST ? 1 : 0;
                time1 = new DateTime(2006, 4, 2, 1, 30, 0); // no DST (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                time1 = new DateTime(2006, 4, 2, 2, 30, 0); // invalid hour (U.S. Pacific)
                if (s_localSupportsDST)
                {
                    VerifyConvertException<ArgumentException>(time1, TimeZoneInfo.Utc.Id);
                    VerifyConvertException<ArgumentException>(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id);
                }
                else
                {
                    VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                    VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                }
                time1 = new DateTime(2006, 4, 2, 3, 30, 0); // DST (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8 - delta), DateTimeKind.Utc);
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.AddHours(8 - delta), DateTimeKind.Utc);
                time1 = new DateTime(2006, 10, 29, 0, 30, 0);  // DST (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8 - delta), DateTimeKind.Utc);
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.AddHours(8 - delta), DateTimeKind.Utc);
                time1 = time1.ToUniversalTime().AddHours(1).ToLocalTime();  // ambiguous hour - first time, DST (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8 - delta), DateTimeKind.Utc);
                time1 = time1.ToUniversalTime().AddHours(1).ToLocalTime();  // ambiguous hour - second time, standard (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                time1 = new DateTime(2006, 10, 29, 1, 30, 0);  // ambiguous hour - unspecified, assume standard (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                time1 = new DateTime(2006, 10, 29, 2, 30, 0);  // no DST (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);

                // 2007 rule
                time1 = new DateTime(2007, 3, 11, 1, 30, 0); // no DST (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                time1 = new DateTime(2007, 3, 11, 2, 30, 0); // invalid hour (U.S. Pacific)
                if (s_localSupportsDST)
                {
                    VerifyConvertException<ArgumentException>(time1, TimeZoneInfo.Utc.Id);
                    VerifyConvertException<ArgumentException>(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id);
                }
                else
                {
                    VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                    VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                }
                time1 = new DateTime(2007, 3, 11, 3, 30, 0); // DST (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8 - delta), DateTimeKind.Utc);
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.AddHours(8 - delta), DateTimeKind.Utc);
                time1 = new DateTime(2007, 11, 4, 0, 30, 0);  // DST (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8 - delta), DateTimeKind.Utc);
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.AddHours(8 - delta), DateTimeKind.Utc);
                time1 = time1.ToUniversalTime().AddHours(1).ToLocalTime();  // ambiguous hour - first time, DST (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8 - delta), DateTimeKind.Utc);
                time1 = time1.ToUniversalTime().AddHours(1).ToLocalTime();  // ambiguous hour - second time, standard (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                time1 = new DateTime(2007, 11, 4, 1, 30, 0);  // ambiguous hour - unspecified, assume standard (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                time1 = new DateTime(2007, 11, 4, 2, 30, 0);  // no DST (U.S. Pacific)
                VerifyConvert(time1, TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), TimeZoneInfo.Utc.Id, time1.AddHours(8), DateTimeKind.Utc);
            }
        }

        [Fact]
        public static void ConvertTime_DateTime_VariousDateTimeKinds()
        {
            VerifyConvertException<ArgumentException>(new DateTime(2006, 2, 13, 5, 37, 48, DateTimeKind.Utc), s_strPacific, s_strSydney);
            VerifyConvertException<ArgumentException>(new DateTime(2006, 2, 13, 5, 37, 48, DateTimeKind.Utc), s_strSydney, s_strPacific);
            VerifyConvert(new DateTime(2006, 2, 13, 5, 37, 48, DateTimeKind.Utc), "UTC", s_strSydney, new DateTime(2006, 2, 13, 16, 37, 48)); // DCR 24267
            VerifyConvert(new DateTime(2006, 2, 13, 5, 37, 48, DateTimeKind.Utc), TimeZoneInfo.Utc.Id, s_strSydney, new DateTime(2006, 2, 13, 16, 37, 48)); // DCR 24267
            VerifyConvert(new DateTime(2006, 2, 13, 5, 37, 48, DateTimeKind.Unspecified), TimeZoneInfo.Local.Id, s_strSydney, new DateTime(2006, 2, 13, 5, 37, 48).AddHours(11).Subtract(s_regLocal.GetUtcOffset(new DateTime(2006, 2, 13, 5, 37, 48)))); // DCR 24267
            if (TimeZoneInfo.Local.Id != s_strSydney)
            {
                VerifyConvertException<ArgumentException>(new DateTime(2006, 2, 13, 5, 37, 48, DateTimeKind.Local), s_strSydney, s_strPacific);
            }
            VerifyConvertException<ArgumentException>(new DateTime(2006, 2, 13, 5, 37, 48, DateTimeKind.Local), "UTC", s_strPacific);
            VerifyConvertException<Exception>(new DateTime(2006, 2, 13, 5, 37, 48, DateTimeKind.Local), "Local", s_strPacific);
        }

        [Fact]
        public static void ConvertTime_DateTime_MiscUtc()
        {
            if (s_localIsPST)
            {
                int delta = s_localSupportsDST ? 1 : 0;
                var time1 = new DateTime(2006, 4, 2, 1, 30, 0); // no DST (U.S. Pacific)
                VerifyConvert(time1, "UTC", DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc));
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), "UTC", DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc));
                time1 = new DateTime(2006, 4, 2, 2, 30, 0); // invalid hour (U.S. Pacific)
                if (s_localSupportsDST)
                {
                    VerifyConvertException<ArgumentException>(time1, "UTC");
                    VerifyConvertException<ArgumentException>(DateTime.SpecifyKind(time1, DateTimeKind.Local), "UTC");
                }
                else
                {
                    VerifyConvert(time1, "UTC", DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc));
                    VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), "UTC", DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc));
                }
                time1 = new DateTime(2006, 4, 2, 3, 30, 0); // DST (U.S. Pacific)
                VerifyConvert(time1, "UTC", DateTime.SpecifyKind(time1.AddHours(8 - delta), DateTimeKind.Utc));
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), "UTC", DateTime.SpecifyKind(time1.AddHours(8 - delta), DateTimeKind.Utc));
                time1 = new DateTime(2006, 10, 29, 0, 30, 0);  // DST (U.S. Pacific)
                VerifyConvert(time1, "UTC", DateTime.SpecifyKind(time1.AddHours(8 - delta), DateTimeKind.Utc));
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), "UTC", DateTime.SpecifyKind(time1.AddHours(8 - delta), DateTimeKind.Utc));
                time1 = time1.ToUniversalTime().AddHours(1).ToLocalTime();  // ambiguous hour - first time, DST (U.S. Pacific)
                VerifyConvert(time1, "UTC", DateTime.SpecifyKind(time1.AddHours(8 - delta), DateTimeKind.Utc));
                time1 = time1.ToUniversalTime().AddHours(1).ToLocalTime();  // ambiguous hour - second time, standard (U.S. Pacific)
                VerifyConvert(time1, "UTC", DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc));
                time1 = new DateTime(2006, 10, 29, 1, 30, 0);  // ambiguous hour - unspecified, assume standard (U.S. Pacific)
                VerifyConvert(time1, "UTC", DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc));
                time1 = new DateTime(2006, 10, 29, 2, 30, 0);  // no DST (U.S. Pacific)
                VerifyConvert(time1, "UTC", DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc));
                VerifyConvert(DateTime.SpecifyKind(time1, DateTimeKind.Local), "UTC", DateTime.SpecifyKind(time1.AddHours(8), DateTimeKind.Utc));
            }
        }

        [Fact]
        public static void ConvertTime_Brasilia()
        {
            var time1 = new DateTimeOffset(2003, 10, 26, 3, 0, 1, new TimeSpan(-2, 0, 0));
            VerifyConvert(time1, s_strBrasilia, time1);
            time1 = new DateTimeOffset(2006, 5, 12, 5, 17, 42, new TimeSpan(-3, 0, 0));
            VerifyConvert(time1, s_strBrasilia, time1);
            time1 = new DateTimeOffset(2006, 3, 28, 9, 47, 12, new TimeSpan(-3, 0, 0));
            VerifyConvert(time1, s_strBrasilia, time1);
            time1 = new DateTimeOffset(2006, 11, 5, 1, 3, 0, new TimeSpan(-2, 0, 0));
            VerifyConvert(time1, s_strBrasilia, time1);
            time1 = new DateTimeOffset(2006, 10, 15, 2, 30, 0, new TimeSpan(-2, 0, 0));  // invalid
            VerifyConvert(time1, s_strBrasilia, time1.ToOffset(new TimeSpan(-3, 0, 0)));
            time1 = new DateTimeOffset(2006, 2, 12, 1, 30, 0, new TimeSpan(-3, 0, 0));  // ambiguous
            VerifyConvert(time1, s_strBrasilia, time1);
            time1 = new DateTimeOffset(2006, 2, 12, 1, 30, 0, new TimeSpan(-2, 0, 0));  // ambiguous
            VerifyConvert(time1, s_strBrasilia, time1);
        }

        [Fact]
        public static void ConvertTime_Tonga()
        {
            var time1 = new DateTime(2006, 5, 12, 5, 17, 42, DateTimeKind.Utc);
            VerifyConvert(time1, s_strTonga, DateTime.SpecifyKind(time1.AddHours(13), DateTimeKind.Unspecified));

            time1 = new DateTime(2001, 5, 12, 5, 17, 42);
            var localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));

            var time1local = new DateTime(2001, 5, 12, 5, 17, 42, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1local, s_strTonga, DateTime.SpecifyKind(time1.Subtract(localOffset).AddHours(13), DateTimeKind.Unspecified));

            time1 = new DateTime(2003, 1, 30, 5, 19, 20);
            time1local = new DateTime(2003, 1, 30, 5, 19, 20, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1, s_strTonga, DateTime.SpecifyKind(time1.Subtract(localOffset).AddHours(13), DateTimeKind.Unspecified));
            VerifyConvert(time1local, s_strTonga, DateTime.SpecifyKind(time1.Subtract(localOffset).AddHours(13), DateTimeKind.Unspecified));

            time1 = new DateTime(2003, 1, 30, 1, 20, 1);
            time1local = new DateTime(2003, 1, 30, 1, 20, 1, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1, s_strTonga, DateTime.SpecifyKind(time1.Subtract(localOffset).AddHours(13), DateTimeKind.Unspecified));
            VerifyConvert(time1local, s_strTonga, DateTime.SpecifyKind(time1.Subtract(localOffset).AddHours(13), DateTimeKind.Unspecified));

            time1 = new DateTime(2003, 1, 30, 0, 0, 23);
            time1local = new DateTime(2003, 1, 30, 0, 0, 23, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1local, s_strTonga, time1.Subtract(localOffset).AddHours(13));

            time1 = new DateTime(2003, 11, 26, 2, 0, 0);
            time1local = new DateTime(2003, 11, 26, 2, 0, 0, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1local, s_strTonga, time1.Subtract(localOffset).AddHours(13));

            time1 = new DateTime(2003, 11, 26, 2, 20, 0);
            time1local = new DateTime(2003, 11, 26, 2, 20, 0, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1local, s_strTonga, time1.Subtract(localOffset).AddHours(13));

            time1 = new DateTime(2003, 11, 26, 3, 0, 1);
            time1local = new DateTime(2003, 11, 26, 3, 0, 1, DateTimeKind.Local);
            localOffset = TimeZoneInfo.Local.GetUtcOffset(time1);
            VerifyConvert(time1, s_strTonga, time1.Subtract(localOffset).AddHours(13));
            VerifyConvert(time1local, s_strTonga, time1.Subtract(localOffset).AddHours(13));
        }

        [Fact]
        public static void ConvertTime_NullTimeZone_ThrowsArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("sourceTimeZone", () => TimeZoneInfo.ConvertTime(new DateTime(), null, s_casablancaTz));
            AssertExtensions.Throws<ArgumentNullException>("destinationTimeZone", () => TimeZoneInfo.ConvertTime(new DateTime(), s_casablancaTz, null));
        }


        [Fact]
        public static void GetAmbiguousTimeOffsets_Nairobi_Invalid()
        {
            VerifyAmbiguousOffsetsException<ArgumentException>(s_nairobiTz, new DateTime(2006, 1, 15, 7, 15, 23));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_nairobiTz, new DateTime(2050, 2, 15, 8, 30, 24));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_nairobiTz, new DateTime(1800, 3, 15, 9, 45, 25));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_nairobiTz, new DateTime(1400, 4, 15, 10, 00, 26));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_nairobiTz, new DateTime(1234, 5, 15, 11, 15, 27));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_nairobiTz, new DateTime(4321, 6, 15, 12, 30, 28));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_nairobiTz, new DateTime(1111, 7, 15, 13, 45, 29));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_nairobiTz, new DateTime(2222, 8, 15, 14, 00, 30));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_nairobiTz, new DateTime(9998, 9, 15, 15, 15, 31));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_nairobiTz, new DateTime(9997, 10, 15, 16, 30, 32));
        }

        [Fact]
        public static void GetAmbiguousTimeOffsets_Amsterdam()
        {
            //
            // * 00:59:59 Sunday March 26, 2006 in Universal converts to
            //   01:59:59 Sunday March 26, 2006 in Europe/Amsterdam (NO DST)
            //
            // * 01:00:00 Sunday March 26, 2006 in Universal converts to
            //   03:00:00 Sunday March 26, 2006 in Europe/Amsterdam (DST)
            //

            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 00, 03, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 30, 04, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 58, 05, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 15, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 30, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 59, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 00, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 01, 02, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 59, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 03, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 01, 04, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 30, 05, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 00, 06, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 28, 23, 59, 59, DateTimeKind.Utc));

            TimeSpan one = new TimeSpan(+1, 0, 0);
            TimeSpan two = new TimeSpan(+2, 0, 0);

            TimeSpan[] amsterdamAmbiguousOffsets = new TimeSpan[] { one, two };

            //
            // * 00:00:00 Sunday October 29, 2006 in Universal converts to
            //   02:00:00 Sunday October 29, 2006 in Europe/Amsterdam  (DST)
            //
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 00, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 01, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 02, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 03, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 04, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 05, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 06, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 07, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 08, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 09, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 10, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 11, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 12, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 13, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 14, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 15, 15, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 30, 30, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 45, 45, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 55, 55, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 00, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 15, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 30, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 45, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 49, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 50, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 51, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 52, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 53, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 54, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 55, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 56, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 57, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 58, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 59, DateTimeKind.Utc), amsterdamAmbiguousOffsets);

            //
            // * 01:00:00 Sunday October 29, 2006 in Universal converts to
            //   02:00:00 Sunday October 29, 2006 in Europe/Amsterdam (NO DST)
            //
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 00, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 01, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 02, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 03, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 04, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 05, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 06, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 07, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 08, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 09, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 10, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 11, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 12, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 13, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 14, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 15, 15, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 30, 30, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 45, 45, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 55, 55, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 00, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 15, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 30, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 45, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 49, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 50, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 51, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 52, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 53, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 54, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 55, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 56, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 57, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 58, DateTimeKind.Utc), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 59, DateTimeKind.Utc), amsterdamAmbiguousOffsets);

            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 01, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 02, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 03, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 04, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 05, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 06, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 07, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 01, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 02, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 03, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 04, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 05, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 11, 01, 00, 00, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 11, 01, 00, 00, 01, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 11, 01, 00, 01, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 11, 01, 01, 00, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 11, 01, 02, 00, 00, DateTimeKind.Utc));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 11, 01, 03, 00, 00, DateTimeKind.Utc));

            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 01, 15, 03, 00, 33));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 02, 15, 04, 00, 34));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 01, 02, 00, 35));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 02, 03, 00, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 15, 03, 00, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 25, 03, 00, 36));

            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 30, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 45, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 55, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 58, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 59, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 55, 50));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 55, 59));

            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 00, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 00, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 30, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 45, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 50, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 59, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 59, 59));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 00, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 00, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 00, 02));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 01, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 02, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 10, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 11, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 15, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 30, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 45, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 50, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 05, 01, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 06, 02, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 07, 03, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 08, 04, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 09, 05, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 10, 06, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 11, 07, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 12, 08, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 13, 09, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 14, 10, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 15, 01, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 16, 02, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 17, 03, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 18, 04, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 19, 05, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 20, 06, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 21, 07, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 22, 08, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 03, 26, 23, 09, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 04, 15, 03, 20, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 04, 15, 03, 01, 36));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 05, 15, 04, 15, 37));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 06, 15, 02, 15, 38));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 07, 15, 01, 15, 39));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 08, 15, 00, 15, 40));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 09, 15, 10, 15, 41));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 15, 08, 15, 42));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 27, 08, 15, 43));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 28, 08, 15, 44));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 15, 45));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 30, 46));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 45, 47));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 48));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 15, 49));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 30, 50));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 45, 51));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 55, 52));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 58, 53));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 54));

            //    March 26, 2006                            October 29, 2006
            // 3AM            4AM                        2AM              3AM
            // |      +1 hr     |                        |       -1 hr      |
            // | <invalid time> |                        | <ambiguous time> |
            //                  *========== DST ========>*
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 00), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 01), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 05), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 09), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 15), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 01, 14), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 02, 12), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 10, 55), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 21, 50), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 32, 40), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 43, 30), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 56, 20), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 57, 10), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 59, 45), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 59, 55), amsterdamAmbiguousOffsets);
            VerifyOffsets(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 59, 59), amsterdamAmbiguousOffsets);

            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 00, 00));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 00, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 01, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 02, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 03, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 04, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 05, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 10, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 04, 10, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 05, 10, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 06, 10, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 10, 29, 07, 10, 01));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 11, 15, 10, 15, 43));
            VerifyAmbiguousOffsetsException<ArgumentException>(s_amsterdamTz, new DateTime(2006, 12, 15, 12, 15, 44));
        }

        [Fact]
        public static void GetAmbiguousTimeOffsets_LocalAmbiguousOffsets()
        {
            if (!s_localIsPST)
                return; // Test valid for Pacific TZ only

            TimeSpan[] localOffsets = new TimeSpan[] { new TimeSpan(-7, 0, 0), new TimeSpan(-8, 0, 0) };
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 3, 14, 2, 0, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 3, 14, 2, 0, 0, DateTimeKind.Local)); // use correct rule
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 3, 14, 3, 0, 0, DateTimeKind.Local)); // use correct rule
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 1, 30, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 1, 30, 0, DateTimeKind.Local));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 2, 0, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 2, 0, 0, DateTimeKind.Local)); // invalid time
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 2, 30, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 2, 30, 0, DateTimeKind.Local)); // invalid time
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 3, 0, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 3, 0, 0, DateTimeKind.Local));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 3, 30, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 3, 30, 0, DateTimeKind.Local));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 1, 30, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 1, 30, 0, DateTimeKind.Local));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 2, 0, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 2, 0, 0, DateTimeKind.Local)); // invalid time
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 2, 30, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 2, 30, 0, DateTimeKind.Local)); // invalid time
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 3, 0, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 3, 0, 0, DateTimeKind.Local));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 3, 30, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 3, 30, 0, DateTimeKind.Local));

            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 0, 30, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 0, 30, 0, DateTimeKind.Local));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 2, 0, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 2, 0, 0, DateTimeKind.Local));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 2, 30, 0));
            VerifyAmbiguousOffsetsException<ArgumentException>(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 2, 30, 0, DateTimeKind.Local));
        }

        [Fact]
        public static void IsDaylightSavingTime()
        {
            VerifyDST(s_nairobiTz, new DateTime(2007, 3, 11, 2, 30, 0, DateTimeKind.Local), false);
            VerifyDST(s_nairobiTz, new DateTime(2006, 1, 15, 7, 15, 23), false);
            VerifyDST(s_nairobiTz, new DateTime(2050, 2, 15, 8, 30, 24), false);
            VerifyDST(s_nairobiTz, new DateTime(1800, 3, 15, 9, 45, 25), false);
            VerifyDST(s_nairobiTz, new DateTime(1400, 4, 15, 10, 00, 26), false);
            VerifyDST(s_nairobiTz, new DateTime(1234, 5, 15, 11, 15, 27), false);
            VerifyDST(s_nairobiTz, new DateTime(4321, 6, 15, 12, 30, 28), false);
            VerifyDST(s_nairobiTz, new DateTime(1111, 7, 15, 13, 45, 29), false);
            VerifyDST(s_nairobiTz, new DateTime(2222, 8, 15, 14, 00, 30), false);
            VerifyDST(s_nairobiTz, new DateTime(9998, 9, 15, 15, 15, 31), false);
            VerifyDST(s_nairobiTz, new DateTime(9997, 10, 15, 16, 30, 32), false);

            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 00, 03, DateTimeKind.Utc), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 30, 04, DateTimeKind.Utc), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 58, 05, DateTimeKind.Utc), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 00, DateTimeKind.Utc), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 15, DateTimeKind.Utc), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 30, DateTimeKind.Utc), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 59, DateTimeKind.Utc), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 00, 00, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 01, 02, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 59, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 03, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 01, 04, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 30, 05, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 00, 06, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 28, 23, 59, 59, DateTimeKind.Utc), true);

            //
            // * 00:00:00 Sunday October 29, 2006 in Universal converts to
            //   02:00:00 Sunday October 29, 2006 in Europe/Amsterdam  (DST)
            //
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 00, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 15, 15, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 30, 30, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 45, 45, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 55, 55, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 00, DateTimeKind.Utc), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 59, DateTimeKind.Utc), true);

            //
            // * 01:00:00 Sunday October 29, 2006 in Universal converts to
            //   02:00:00 Sunday October 29, 2006 in Europe/Amsterdam (NO DST)
            //
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 00, DateTimeKind.Utc), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 59, DateTimeKind.Utc), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 07, DateTimeKind.Utc), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 11, 01, 00, 00, 00, DateTimeKind.Utc), false);

            VerifyDST(s_amsterdamTz, new DateTime(2006, 01, 15, 03, 00, 33), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 02, 15, 04, 00, 34), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 01, 02, 00, 35), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 02, 03, 00, 36), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 15, 03, 00, 36), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 25, 03, 00, 36), false);

            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 00), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 36), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 30, 36), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 45, 36), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 55, 36), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 58, 36), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 59, 36), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 55, 50), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 55, 59), false);

            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 00, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 00, 36), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 30, 36), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 45, 36), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 50, 36), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 59, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 59, 59), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 00, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 00, 01), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 00, 02), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 01, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 02, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 10, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 11, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 15, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 30, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 45, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 50, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 05, 01, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 06, 02, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 07, 03, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 08, 04, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 09, 05, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 10, 06, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 11, 07, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 12, 08, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 13, 09, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 14, 10, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 15, 01, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 16, 02, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 17, 03, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 18, 04, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 19, 05, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 20, 06, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 21, 07, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 22, 08, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 03, 26, 23, 09, 00), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 04, 15, 03, 20, 36), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 04, 15, 03, 01, 36), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 05, 15, 04, 15, 37), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 06, 15, 02, 15, 38), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 07, 15, 01, 15, 39), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 08, 15, 00, 15, 40), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 09, 15, 10, 15, 41), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 15, 08, 15, 42), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 27, 08, 15, 43), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 28, 08, 15, 44), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 15, 45), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 30, 46), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 45, 47), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 48), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 15, 49), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 30, 50), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 45, 51), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 55, 52), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 58, 53), true);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 54), true);

            //    March 26, 2006                            October 29, 2006
            // 3AM            4AM                        2AM              3AM
            // |      +1 hr     |                        |       -1 hr      |
            // | <invalid time> |                        | <ambiguous time> |
            //                  *========== DST ========>*
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 00), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 05), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 09), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 15), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 01, 14), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 02, 12), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 10, 55), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 21, 50), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 32, 40), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 43, 30), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 56, 20), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 57, 10), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 59, 45), false);

            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 00, 00), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 00, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 01, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 02, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 03, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 04, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 05, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 10, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 04, 10, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 05, 10, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 06, 10, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 10, 29, 07, 10, 01), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 11, 15, 10, 15, 43), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 12, 15, 12, 15, 44), false);
            VerifyDST(s_amsterdamTz, new DateTime(2006, 4, 2, 2, 30, 0, DateTimeKind.Local), true);

            if (s_localIsPST)
            {
                VerifyDST(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 3, 0, 0), true);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 3, 0, 0, DateTimeKind.Local), true);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 3, 30, 0), true);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2004, 4, 4, 3, 30, 0, DateTimeKind.Local), true);

                VerifyDST(TimeZoneInfo.Local, new DateTime(2004, 10, 31, 0, 30, 0), true);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2004, 10, 31, 0, 30, 0, DateTimeKind.Local), true);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 1, 30, 0), false);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 1, 30, 0, DateTimeKind.Local), false);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 2, 0, 0), false);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 2, 0, 0, DateTimeKind.Local), false); // invalid time
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 2, 30, 0), false);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 2, 30, 0, DateTimeKind.Local), false); // invalid time
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 1, 0, 0), false); // ambiguous
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 1, 0, 0, DateTimeKind.Local), false);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 1, 30, 0), false); // ambiguous
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 1, 30, 0, DateTimeKind.Local), false);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 2, 0, 0), false);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 2, 0, 0, DateTimeKind.Local), false);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 2, 30, 0), false);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 11, 4, 2, 30, 0, DateTimeKind.Local), false);
                VerifyDST(TimeZoneInfo.Local, new DateTime(2007, 3, 11, 2, 30, 0, DateTimeKind.Local), false);
            }
        }

        [Fact]
        public static void IsInvalidTime()
        {
            VerifyInv(s_nairobiTz, new DateTime(2006, 1, 15, 7, 15, 23), false);
            VerifyInv(s_nairobiTz, new DateTime(2050, 2, 15, 8, 30, 24), false);
            VerifyInv(s_nairobiTz, new DateTime(1800, 3, 15, 9, 45, 25), false);
            VerifyInv(s_nairobiTz, new DateTime(1400, 4, 15, 10, 00, 26), false);
            VerifyInv(s_nairobiTz, new DateTime(1234, 5, 15, 11, 15, 27), false);
            VerifyInv(s_nairobiTz, new DateTime(4321, 6, 15, 12, 30, 28), false);
            VerifyInv(s_nairobiTz, new DateTime(1111, 7, 15, 13, 45, 29), false);
            VerifyInv(s_nairobiTz, new DateTime(2222, 8, 15, 14, 00, 30), false);
            VerifyInv(s_nairobiTz, new DateTime(9998, 9, 15, 15, 15, 31), false);
            VerifyInv(s_nairobiTz, new DateTime(9997, 10, 15, 16, 30, 32), false);

            //    March 26, 2006                            October 29, 2006
            // 2AM            3AM                        2AM              3AM
            // |      +1 hr     |                        |       -1 hr      |
            // | <invalid time> |                        | <ambiguous time> |
            //                  *========== DST ========>*

            //
            // * 00:59:59 Sunday March 26, 2006 in Universal converts to
            //   01:59:59 Sunday March 26, 2006 in Europe/Amsterdam (NO DST)
            //
            // * 01:00:00 Sunday March 26, 2006 in Universal converts to
            //   03:00:00 Sunday March 26, 2006 in Europe/Amsterdam (DST)
            //

            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 00, 03, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 30, 04, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 58, 05, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 00, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 15, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 30, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 59, 59, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 00, 00, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 01, 02, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 59, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 03, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 01, 04, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 30, 05, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 00, 06, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 28, 23, 59, 59, DateTimeKind.Utc), false);

            //
            // * 00:00:00 Sunday October 29, 2006 in Universal converts to
            //   02:00:00 Sunday October 29, 2006 in Europe/Amsterdam  (DST)
            //
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 00, 00, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 15, 15, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 30, 30, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 45, 45, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 55, 55, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 00, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 59, 59, DateTimeKind.Utc), false);

            //
            // * 01:00:00 Sunday October 29, 2006 in Universal converts to
            //   02:00:00 Sunday October 29, 2006 in Europe/Amsterdam (NO DST)
            //
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 00, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 59, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 07, DateTimeKind.Utc), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 11, 01, 00, 00, 00, DateTimeKind.Utc), false);

            VerifyInv(s_amsterdamTz, new DateTime(2006, 01, 15, 03, 00, 33), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 02, 15, 04, 00, 34), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 01, 02, 00, 35), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 02, 03, 00, 36), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 15, 03, 00, 36), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 25, 03, 00, 36), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 25, 03, 00, 59), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 00, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 01, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 00, 30, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 00, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 30, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 50, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 55, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 10), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 20), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 30), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 40), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 50), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 55), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 56), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 57), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 58), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 01, 59, 59), false);

            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 00), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 01), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 10), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 20), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 30), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 36), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 40), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 00, 50), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 01, 00), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 30, 36), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 45, 36), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 55, 36), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 58, 36), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 59, 36), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 59, 50), true);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 02, 59, 59), true);

            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 00, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 00, 36), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 30, 36), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 45, 36), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 50, 36), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 59, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 03, 59, 59), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 00, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 00, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 00, 02), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 01, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 02, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 10, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 11, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 15, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 30, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 45, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 04, 50, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 05, 01, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 06, 02, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 07, 03, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 08, 04, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 09, 05, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 10, 06, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 11, 07, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 12, 08, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 13, 09, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 14, 10, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 15, 01, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 16, 02, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 17, 03, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 18, 04, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 19, 05, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 20, 06, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 21, 07, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 22, 08, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 03, 26, 23, 09, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 04, 15, 03, 20, 36), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 04, 15, 03, 01, 36), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 05, 15, 04, 15, 37), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 06, 15, 02, 15, 38), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 07, 15, 01, 15, 39), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 08, 15, 00, 15, 40), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 09, 15, 10, 15, 41), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 15, 08, 15, 42), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 27, 08, 15, 43), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 28, 08, 15, 44), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 15, 45), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 30, 46), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 00, 45, 47), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 00, 48), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 15, 49), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 30, 50), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 45, 51), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 55, 52), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 58, 53), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 01, 59, 54), false);

            //    March 26, 2006                            October 29, 2006
            // 3AM            4AM                        2AM              3AM
            // |      +1 hr     |                        |       -1 hr      |
            // | <invalid time> |                        | <ambiguous time> |
            //                  *========== DST ========>*
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 05), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 09), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 00, 15), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 01, 14), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 02, 12), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 10, 55), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 21, 50), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 32, 40), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 43, 30), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 56, 20), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 57, 10), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 02, 59, 45), false);

            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 00, 00), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 00, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 01, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 02, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 03, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 04, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 05, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 03, 10, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 04, 10, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 05, 10, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 06, 10, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 10, 29, 07, 10, 01), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 11, 15, 10, 15, 43), false);
            VerifyInv(s_amsterdamTz, new DateTime(2006, 12, 15, 12, 15, 44), false);
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix)]  // Unix and Windows rules differ in this case
        public static void IsDaylightSavingTime_CatamarcaMultiYearDaylightSavings()
        {
            // America/Catamarca had DST from
            //     1946-10-01T04:00:00.0000000Z {-03:00:00 DST=True}
            //     1963-10-01T03:00:00.0000000Z {-04:00:00 DST=False}

            VerifyDST(s_catamarcaTz, new DateTime(1946, 09, 30, 17, 00, 00, DateTimeKind.Utc), false);
            VerifyDST(s_catamarcaTz, new DateTime(1946, 10, 01, 03, 00, 00, DateTimeKind.Utc), false);
            VerifyDST(s_catamarcaTz, new DateTime(1946, 10, 01, 03, 59, 00, DateTimeKind.Utc), false);
            VerifyDST(s_catamarcaTz, new DateTime(1946, 10, 01, 04, 00, 00, DateTimeKind.Utc), true);
            VerifyDST(s_catamarcaTz, new DateTime(1950, 01, 01, 00, 00, 00, DateTimeKind.Utc), true);
            VerifyDST(s_catamarcaTz, new DateTime(1953, 03, 01, 15, 00, 00, DateTimeKind.Utc), true);
            VerifyDST(s_catamarcaTz, new DateTime(1955, 05, 01, 16, 00, 00, DateTimeKind.Utc), true);
            VerifyDST(s_catamarcaTz, new DateTime(1957, 07, 01, 17, 00, 00, DateTimeKind.Utc), true);
            VerifyDST(s_catamarcaTz, new DateTime(1959, 09, 01, 00, 00, 00, DateTimeKind.Utc), true);
            VerifyDST(s_catamarcaTz, new DateTime(1961, 11, 01, 00, 00, 00, DateTimeKind.Utc), true);
            VerifyDST(s_catamarcaTz, new DateTime(1963, 10, 01, 02, 00, 00, DateTimeKind.Utc), true);
            VerifyDST(s_catamarcaTz, new DateTime(1963, 10, 01, 02, 59, 00, DateTimeKind.Utc), true);
            VerifyDST(s_catamarcaTz, new DateTime(1963, 10, 01, 03, 00, 00, DateTimeKind.Utc), false);
        }

        [Theory]
        [PlatformSpecific(TestPlatforms.AnyUnix)]  // Linux will use local mean time for DateTimes before standard time came into effect.
        [InlineData("1940-02-24T23:59:59.0000000Z", false, "0:00:00")]
        [InlineData("1940-02-25T00:00:00.0000000Z", true, "1:00:00")]
        [InlineData("1940-11-20T00:00:00.0000000Z", true, "1:00:00")]
        [InlineData("1940-12-31T23:59:59.0000000Z", true, "1:00:00")]
        [InlineData("1941-01-01T00:00:00.0000000Z", true, "1:00:00")]
        [InlineData("1945-02-24T12:00:00.0000000Z", true, "1:00:00")]
        [InlineData("1945-11-17T01:00:00.0000000Z", true, "1:00:00")]
        [InlineData("1945-11-17T22:59:59.0000000Z", true, "1:00:00")]
        [InlineData("1945-11-17T23:00:00.0000000Z", false, "0:00:00")]
        public static void IsDaylightSavingTime_CasablancaMultiYearDaylightSavings(string dateTimeString, bool expectedDST, string expectedOffsetString)
        {
            // Africa/Casablanca had DST from
            //     1940-02-25T00:00:00.0000000Z {+01:00:00 DST=True}
            //     1945-11-17T23:00:00.0000000Z { 00:00:00 DST=False}

            DateTime dt = DateTime.ParseExact(dateTimeString, "o", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
            VerifyDST(s_casablancaTz, dt, expectedDST);

            TimeSpan offset = TimeSpan.Parse(expectedOffsetString, CultureInfo.InvariantCulture);
            Assert.Equal(offset, s_casablancaTz.GetUtcOffset(dt));
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Windows, "Not supported on Windows.")]
        public static void TestSplittingRulesWhenReported()
        {
            // This test confirm we are splitting the rules which span multiple years on Linux
            // we use "America/Los_Angeles" which has the rule covering 2/9/1942 to 8/14/1945
            // with daylight transition by 01:00:00. This rule should be split into 3 rules:
            //      - rule 1 from 2/9/1942 to 12/31/1942
            //      - rule 2 from 1/1/1943 to 12/31/1944
            //      - rule 3 from 1/1/1945 to 8/14/1945
            TimeZoneInfo.AdjustmentRule[] rules = TimeZoneInfo.FindSystemTimeZoneById(s_strPacific).GetAdjustmentRules();

            bool ruleEncountered = false;
            for (int i = 0; i < rules.Length; i++)
            {
                if (rules[i].DateStart == new DateTime(1942, 2, 9))
                {
                    Assert.True(i + 2 <= rules.Length - 1);
                    TimeSpan daylightDelta = TimeSpan.FromHours(1);

                    // DateStart                  : 2/9/1942 12:00:00 AM (Unspecified)
                    // DateEnd                    : 12/31/1942 12:00:00 AM (Unspecified)
                    // DaylightDelta              : 01:00:00
                    // DaylightTransitionStart    : ToD:02:00:00 M:2, D:9, W:1, DoW:Sunday, FixedDate:True
                    // DaylightTransitionEnd      : ToD:23:59:59.9990000 M:12, D:31, W:1, DoW:Sunday, FixedDate:True

                    Assert.Equal(new DateTime(1942, 12, 31), rules[i].DateEnd);
                    Assert.Equal(daylightDelta, rules[i].DaylightDelta);
                    Assert.Equal(TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 2, 9), rules[i].DaylightTransitionStart);
                    Assert.Equal(TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 23, 59, 59, 999), 12, 31), rules[i].DaylightTransitionEnd);

                    // DateStart                  : 1/1/1943 12:00:00 AM (Unspecified)
                    // DateEnd                    : 12/31/1944 12:00:00 AM (Unspecified)
                    // DaylightDelta              : 01:00:00
                    // DaylightTransitionStart    : ToD:00:00:00 M:1, D:1, W:1, DoW:Sunday, FixedDate:True
                    // DaylightTransitionEnd      : ToD:23:59:59.9990000 M:12, D:31, W:1, DoW:Sunday, FixedDate:True

                    Assert.Equal(new DateTime(1943, 1, 1), rules[i + 1].DateStart);
                    Assert.Equal(new DateTime(1944, 12, 31), rules[i + 1].DateEnd);
                    Assert.Equal(daylightDelta, rules[i + 1].DaylightDelta);
                    Assert.Equal(TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 1, 1), rules[i + 1].DaylightTransitionStart);
                    Assert.Equal(TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 23, 59, 59, 999), 12, 31), rules[i + 1].DaylightTransitionEnd);

                    // DateStart                  : 1/1/1945 12:00:00 AM (Unspecified)
                    // DateEnd                    : 8/14/1945 12:00:00 AM (Unspecified)
                    // DaylightDelta              : 01:00:00
                    // DaylightTransitionStart    : ToD:00:00:00 M:1, D:1, W:1, DoW:Sunday, FixedDate:True
                    // DaylightTransitionEnd      : ToD:15:59:59.9990000 M:8, D:14, W:1, DoW:Sunday, FixedDate:True

                    Assert.Equal(new DateTime(1945, 1, 1), rules[i + 2].DateStart);
                    Assert.Equal(new DateTime(1945, 8, 14), rules[i + 2].DateEnd);
                    Assert.Equal(daylightDelta, rules[i + 2].DaylightDelta);
                    Assert.Equal(TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 1, 1), rules[i + 2].DaylightTransitionStart);
                    Assert.Equal(TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 15, 59, 59, 999), 8, 14), rules[i + 2].DaylightTransitionEnd);

                    ruleEncountered = true;
                    break;
                }
            }

            Assert.True(ruleEncountered, "The 1942 rule of America/Los_Angeles not found.");
        }

        [Theory]
        [PlatformSpecific(TestPlatforms.AnyUnix)]  // Linux will use local mean time for DateTimes before standard time came into effect.
        // in 1996 Europe/Lisbon changed from standard time to DST without changing the UTC offset
        [InlineData("1995-09-30T17:00:00.0000000Z", false, "1:00:00")]
        [InlineData("1996-03-31T00:59:59.0000000Z", false, "1:00:00")]
        [InlineData("1996-03-31T01:00:00.0000000Z", true, "1:00:00")]
        [InlineData("1996-03-31T01:00:01.0000000Z", true, "1:00:00")]
        [InlineData("1996-03-31T11:00:01.0000000Z", true, "1:00:00")]
        [InlineData("1996-08-31T11:00:00.0000000Z", true, "1:00:00")]
        [InlineData("1996-10-27T00:00:00.0000000Z", true, "1:00:00")]
        [InlineData("1996-10-27T00:59:59.0000000Z", true, "1:00:00")]
        [InlineData("1996-10-27T01:00:00.0000000Z", false, "0:00:00")]
        [InlineData("1996-10-28T01:00:00.0000000Z", false, "0:00:00")]
        [InlineData("1997-03-30T00:59:59.0000000Z", false, "0:00:00")]
        [InlineData("1997-03-30T01:00:00.0000000Z", true, "1:00:00")]
        public static void IsDaylightSavingTime_LisbonDaylightSavingsWithNoOffsetChange(string dateTimeString, bool expectedDST, string expectedOffsetString)
        {
            DateTime dt = DateTime.ParseExact(dateTimeString, "o", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
            VerifyDST(s_LisbonTz, dt, expectedDST);

            TimeSpan offset = TimeSpan.Parse(expectedOffsetString, CultureInfo.InvariantCulture);
            Assert.Equal(offset, s_LisbonTz.GetUtcOffset(dt));
        }

        [Theory]
        // Newfoundland is UTC-3:30 standard and UTC-2:30 dst
        // using non-UTC date times in this test to get some coverage for non-UTC date times
        [InlineData("2015-03-08T01:59:59", false, false, false, "-3:30:00", "-8:00:00")]
        // since DST kicks in a 2AM, from 2AM - 3AM is Invalid
        [InlineData("2015-03-08T02:00:00", false, true, false, "-3:30:00", "-8:00:00")]
        [InlineData("2015-03-08T02:59:59", false, true, false, "-3:30:00", "-8:00:00")]
        [InlineData("2015-03-08T03:00:00", true, false, false, "-2:30:00", "-8:00:00")]
        [InlineData("2015-03-08T07:29:59", true, false, false, "-2:30:00", "-8:00:00")]
        [InlineData("2015-03-08T07:30:00", true, false, false, "-2:30:00", "-7:00:00")]
        [InlineData("2015-11-01T00:59:59", true, false, false, "-2:30:00", "-7:00:00")]
        [InlineData("2015-11-01T01:00:00", false, false, true, "-3:30:00", "-7:00:00")]
        [InlineData("2015-11-01T01:59:59", false, false, true, "-3:30:00", "-7:00:00")]
        [InlineData("2015-11-01T02:00:00", false, false, false, "-3:30:00", "-7:00:00")]
        [InlineData("2015-11-01T05:29:59", false, false, false, "-3:30:00", "-7:00:00")]
        [InlineData("2015-11-01T05:30:00", false, false, false, "-3:30:00", "-8:00:00")]
        public static void NewfoundlandTimeZone(string dateTimeString, bool expectedDST, bool isInvalidTime, bool isAmbiguousTime,
            string expectedOffsetString, string pacificOffsetString)
        {
            DateTime dt = DateTime.ParseExact(dateTimeString, "s", CultureInfo.InvariantCulture);
            VerifyInv(s_NewfoundlandTz, dt, isInvalidTime);

            if (!isInvalidTime)
            {
                VerifyDST(s_NewfoundlandTz, dt, expectedDST);
                VerifyAmbiguous(s_NewfoundlandTz, dt, isAmbiguousTime);

                TimeSpan offset = TimeSpan.Parse(expectedOffsetString, CultureInfo.InvariantCulture);
                Assert.Equal(offset, s_NewfoundlandTz.GetUtcOffset(dt));

                TimeSpan pacificOffset = TimeSpan.Parse(pacificOffsetString, CultureInfo.InvariantCulture);
                VerifyConvert(dt, s_strNewfoundland, s_strPacific, dt - (offset - pacificOffset));
            }
        }

        [Fact]
        public static void GetSystemTimeZones()
        {
            ReadOnlyCollection<TimeZoneInfo> timeZones = TimeZoneInfo.GetSystemTimeZones();
            Assert.NotEmpty(timeZones);
            Assert.Contains(timeZones, t => t.Id == s_strPacific);
            Assert.Contains(timeZones, t => t.Id == s_strSydney);
            Assert.Contains(timeZones, t => t.Id == s_strGMT);
            Assert.Contains(timeZones, t => t.Id == s_strTonga);
            Assert.Contains(timeZones, t => t.Id == s_strBrasil);
            Assert.Contains(timeZones, t => t.Id == s_strPerth);
            Assert.Contains(timeZones, t => t.Id == s_strBrasilia);
            Assert.Contains(timeZones, t => t.Id == s_strNairobi);
            Assert.Contains(timeZones, t => t.Id == s_strAmsterdam);
            Assert.Contains(timeZones, t => t.Id == s_strRussian);
            Assert.Contains(timeZones, t => t.Id == s_strLibya);
            Assert.Contains(timeZones, t => t.Id == s_strCatamarca);
            Assert.Contains(timeZones, t => t.Id == s_strLisbon);
            Assert.Contains(timeZones, t => t.Id == s_strNewfoundland);

            // ensure the TimeZoneInfos are sorted by BaseUtcOffset and then DisplayName.
            TimeZoneInfo previous = timeZones[0];
            for (int i = 1; i < timeZones.Count; i++)
            {
                TimeZoneInfo current = timeZones[i];
                int baseOffsetsCompared = current.BaseUtcOffset.CompareTo(previous.BaseUtcOffset);
                Assert.True(baseOffsetsCompared >= 0,
                    string.Format("TimeZoneInfos are out of order. {0}:{1} should be before {2}:{3}",
                        previous.Id, previous.BaseUtcOffset, current.Id, current.BaseUtcOffset));

                if (baseOffsetsCompared == 0)
                {
                    Assert.True(current.DisplayName.CompareTo(previous.DisplayName) >= 0,
                        string.Format("TimeZoneInfos are out of order. {0} should be before {1}",
                            previous.DisplayName, current.DisplayName));
                }
            }
        }

        [Fact]
        public static void DaylightTransitionsExactTime()
        {
            TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(s_strPacific);

            DateTime after = new DateTime(2011, 11, 6, 9, 0, 0, 0, DateTimeKind.Utc);
            DateTime mid = after.AddTicks(-1);
            DateTime before = after.AddTicks(-2);

            Assert.Equal(TimeSpan.FromHours(-7), zone.GetUtcOffset(before));
            Assert.Equal(TimeSpan.FromHours(-7), zone.GetUtcOffset(mid));
            Assert.Equal(TimeSpan.FromHours(-8), zone.GetUtcOffset(after));
        }

        /// <summary>
        /// Ensure Africa/Johannesburg transitions from +3 to +2 at
        /// 1943-02-20T23:00:00Z, and not a tick before that.
        /// See https://github.com/dotnet/runtime/issues/4728
        /// </summary>
        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix)] // Linux and Windows rules differ in this case
        public static void DaylightTransitionsExactTime_Johannesburg()
        {
            DateTimeOffset transition = new DateTimeOffset(1943, 3, 20, 23, 0, 0, TimeSpan.Zero);

            Assert.Equal(TimeSpan.FromHours(3), s_johannesburgTz.GetUtcOffset(transition.AddTicks(-2)));
            Assert.Equal(TimeSpan.FromHours(3), s_johannesburgTz.GetUtcOffset(transition.AddTicks(-1)));
            Assert.Equal(TimeSpan.FromHours(2), s_johannesburgTz.GetUtcOffset(transition));
        }

        public static IEnumerable<object[]> Equals_TestData()
        {
            yield return new object[] { s_casablancaTz, s_casablancaTz, true };
            yield return new object[] { s_casablancaTz, s_LisbonTz, false };

            yield return new object[] { TimeZoneInfo.Utc, TimeZoneInfo.Utc, true };
            yield return new object[] { TimeZoneInfo.Utc, s_casablancaTz, false };

            yield return new object[] { TimeZoneInfo.Local, TimeZoneInfo.Local, true };

            yield return new object[] { TimeZoneInfo.Local, new object(), false };
            yield return new object[] { TimeZoneInfo.Local, null, false };
        }

        [Theory]
        [MemberData(nameof(Equals_TestData))]
        public static void EqualsTest(TimeZoneInfo timeZoneInfo, object obj, bool expected)
        {
            Assert.Equal(expected, timeZoneInfo.Equals(obj));
            if (obj is TimeZoneInfo)
            {
                Assert.Equal(expected, timeZoneInfo.Equals((TimeZoneInfo)obj));
                Assert.Equal(expected, timeZoneInfo.GetHashCode().Equals(obj.GetHashCode()));
            }
        }

        [Fact]
        public static void ClearCachedData()
        {
            TimeZoneInfo cst = TimeZoneInfo.FindSystemTimeZoneById(s_strSydney);
            TimeZoneInfo local = TimeZoneInfo.Local;

            TimeZoneInfo.ClearCachedData();
            Assert.ThrowsAny<ArgumentException>(() =>
            {
                TimeZoneInfo.ConvertTime(DateTime.Now, local, cst);
            });

            Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById(s_strSydney, out cst));
            local = TimeZoneInfo.Local;

            TimeZoneInfo.ClearCachedData();
            Assert.ThrowsAny<ArgumentException>(() =>
            {
                TimeZoneInfo.ConvertTime(DateTime.Now, local, cst);
            });
        }

        public static IEnumerable<object[]> ConvertTime_DateTimeOffset_InvalidDestination_TimeZoneNotFoundException_MemberData()
        {
            yield return new object[] { string.Empty };
            yield return new object[] { "    " };
            yield return new object[] { "\0" };
            yield return new object[] { s_strPacific.Substring(0, s_strPacific.Length / 2) }; // whole string must match
            yield return new object[] { s_strPacific + " Zone" }; // no extra characters
            yield return new object[] { " " + s_strPacific }; // no leading space
            yield return new object[] { s_strPacific + " " }; // no trailing space
            yield return new object[] { "\0" + s_strPacific }; // no leading null
            yield return new object[] { s_strPacific + "\0" }; // no trailing null
            yield return new object[] { s_strPacific + "\\  " }; // no trailing null
            yield return new object[] { s_strPacific + "\\Display" };
            yield return new object[] { s_strPacific + "\n" }; // no trailing newline
            yield return new object[] { new string('a', 100) }; // long string
            yield return new object[] { "/dev/random" };
            yield return new object[] { "Invalid Id" };
            yield return new object[] { "Invalid/Invalid" };
            yield return new object[] { $"./{s_strPacific}" };
            yield return new object[] { $"{s_strPacific}/../{s_strPacific}" };
        }

        [Theory]
        [MemberData(nameof(ConvertTime_DateTimeOffset_InvalidDestination_TimeZoneNotFoundException_MemberData))]
        public static void ConvertTime_DateTimeOffset_InvalidDestination_TimeZoneNotFoundException(string destinationId)
        {
            DateTimeOffset time1 = new DateTimeOffset(2006, 5, 12, 0, 0, 0, TimeSpan.Zero);
            VerifyConvertException<TimeZoneNotFoundException>(time1, destinationId);
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix)]  // TimeZone not found on Windows
        public static void HasSameRules_RomeAndVatican()
        {
            TimeZoneInfo rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");
            TimeZoneInfo vatican = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vatican");
            Assert.True(rome.HasSameRules(vatican));
        }

        public static IEnumerable<object[]> SystemTimeZonesTestData()
        {
            foreach (TimeZoneInfo tz in TimeZoneInfo.GetSystemTimeZones())
            {
                yield return new object[] { tz };
            }

            // Include fixed offset IANA zones in the test data when they are available.
            if (!PlatformDetection.IsWindows)
            {
                for (int i = -14; i <= 12; i++)
                {
                    TimeZoneInfo tz = null;

                    try
                    {
                        string id = $"Etc/GMT{i:+0;-0}";
                        tz = TimeZoneInfo.FindSystemTimeZoneById(id);
                    }
                    catch (TimeZoneNotFoundException)
                    {
                    }

                    if (tz != null)
                    {
                        yield return new object[] { tz };
                    }
                }

                if (!PlatformDetection.IsBrowser && !PlatformDetection.IsiOS && !PlatformDetection.IstvOS)
                {
                    foreach (string alias in s_UtcAliases)
                    {
                        yield return new object[] { TimeZoneInfo.FindSystemTimeZoneById(alias) };
                    }
                }
            }
        }

        [GeneratedRegex(@"^(?:[A-Z][A-Za-z]+|[+-]\d{2}|[+-]\d{4})$")]
        private static partial Regex IanaAbbreviationRegex { get; }

        // On Android GMT, GMT+0, and GMT-0 are values
        private static readonly string[] s_GMTAliases = new[] {
            "GMT",
            "GMT0",
            "GMT+0",
            "GMT-0"
        };

        private static bool SupportICUWithUtcAlias => PlatformDetection.IsIcuGlobalization && PlatformDetection.IsNotAppleMobile && PlatformDetection.IsNotBrowser;

        [ConditionalFact(typeof(TimeZoneInfoTests), nameof(SupportICUWithUtcAlias))]
        public static void UtcAliases_MapToUtc()
        {
            foreach (string alias in s_UtcAliases)
            {
                TimeZoneInfo actualUtc = TimeZoneInfo.FindSystemTimeZoneById(alias);
                Assert.True(TimeZoneInfo.Utc.HasSameRules(actualUtc));
                Assert.True(actualUtc.HasSameRules(TimeZoneInfo.Utc));
            }
        }

        [Theory]
        [MemberData(nameof(SystemTimeZonesTestData))]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public static void TimeZoneDisplayNames_Unix(TimeZoneInfo timeZone)
        {
            bool isUtc = s_UtcAliases.Contains(timeZone.Id, StringComparer.OrdinalIgnoreCase);

            if (PlatformDetection.IsBrowser || PlatformDetection.IsWasi)
            {
                // WASM platforms don't have full ICU names, but use the IANA IDs and abbreviations instead.

                // The display name will be the offset plus the ID.
                // The offset is checked separately in TimeZoneInfo_DisplayNameStartsWithOffset
                Assert.True(timeZone.DisplayName.EndsWith(" " + timeZone.Id),
                    $"Id: \"{timeZone.Id}\", DisplayName should have ended with the ID, Actual DisplayName: \"{timeZone.DisplayName}\"");

                if (isUtc)
                {
                    // Make sure UTC and its aliases have exactly "UTC" for the standard and daylight names
                    Assert.True(timeZone.StandardName == "UTC",
                        $"Id: \"{timeZone.Id}\", Expected StandardName: \"UTC\", Actual StandardName: \"{timeZone.StandardName}\"");
                    Assert.True(timeZone.DaylightName == "UTC",
                        $"Id: \"{timeZone.Id}\", Expected DaylightName: \"UTC\", Actual DaylightName: \"{timeZone.DaylightName}\"");
                }
                else
                {
                    // For other time zones, match any valid IANA time zone abbreviation, including numeric forms
                    Assert.True(IanaAbbreviationRegex.IsMatch(timeZone.StandardName),
                        $"Id: \"{timeZone.Id}\", StandardName should have matched the pattern @\"{IanaAbbreviationRegex}\", Actual StandardName: \"{timeZone.StandardName}\"");
                    Assert.True(IanaAbbreviationRegex.IsMatch(timeZone.DaylightName),
                        $"Id: \"{timeZone.Id}\", DaylightName should have matched the pattern @\"{IanaAbbreviationRegex}\", Actual DaylightName: \"{timeZone.DaylightName}\"");
                }
            }
            else if (isUtc)
            {
                // UTC's display name is the string "(UTC) " and the same text as the standard name.
                Assert.True(timeZone.DisplayName == $"(UTC) {timeZone.StandardName}",
                    $"Id: \"{timeZone.Id}\", Expected DisplayName: \"(UTC) {timeZone.StandardName}\", Actual DisplayName: \"{timeZone.DisplayName}\"");

                // All aliases of UTC should have the same names as UTC itself
                Assert.True(timeZone.DisplayName == TimeZoneInfo.Utc.DisplayName,
                    $"Id: \"{timeZone.Id}\", Expected DisplayName: \"{TimeZoneInfo.Utc.DisplayName}\", Actual DisplayName: \"{timeZone.DisplayName}\"");
                Assert.True(timeZone.StandardName == TimeZoneInfo.Utc.StandardName,
                    $"Id: \"{timeZone.Id}\", Expected StandardName: \"{TimeZoneInfo.Utc.StandardName}\", Actual StandardName: \"{timeZone.StandardName}\"");
                Assert.True(timeZone.DaylightName == TimeZoneInfo.Utc.DaylightName,
                    $"Id: \"{timeZone.Id}\", Expected DaylightName: \"{TimeZoneInfo.Utc.DaylightName}\", Actual DaylightName: \"{timeZone.DaylightName}\"");
            }
            else
            {
                // All we can really say generically here is that they aren't empty.
                Assert.False(string.IsNullOrWhiteSpace(timeZone.DisplayName), $"Id: \"{timeZone.Id}\", DisplayName should not have been empty.");
                Assert.False(string.IsNullOrWhiteSpace(timeZone.StandardName), $"Id: \"{timeZone.Id}\", StandardName should not have been empty.");

                // GMT* on Android does sets daylight savings time to false, so there will be no DaylightName
                if (!PlatformDetection.IsAndroid || (PlatformDetection.IsAndroid && !timeZone.Id.StartsWith("GMT")))
                {
                    Assert.False(string.IsNullOrWhiteSpace(timeZone.DaylightName), $"Id: \"{timeZone.Id}\", DaylightName should not have been empty.");
                }
            }
        }

        [Theory]
        [MemberData(nameof(SystemTimeZonesTestData))]
        public static void ToSerializedString_FromSerializedString_RoundTrips(TimeZoneInfo timeZone)
        {
            string serialized = timeZone.ToSerializedString();
            TimeZoneInfo deserializedTimeZone = TimeZoneInfo.FromSerializedString(serialized);
            Assert.Equal(timeZone, deserializedTimeZone);
            Assert.Equal(serialized, deserializedTimeZone.ToSerializedString());
        }

        [Fact]
        public static void ToSerializedString_WindowsShapedRules_HasNoFullFidelityData()
        {
            // A time zone whose rules are already in the Windows-shaped public form must serialize
            // without the full-fidelity trailer, keeping the string byte-identical to older runtimes.
            TimeZoneInfo.TransitionTime start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 15);
            TimeZoneInfo.TransitionTime end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 10, 15);
            TimeZoneInfo.AdjustmentRule rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1), start, end);

            TimeZoneInfo tz = TimeZoneInfo.CreateCustomTimeZone(
                "Custom Standard Time", TimeSpan.FromHours(2), "Custom", "Custom Standard", "Custom Daylight",
                new[] { rule });

            string serialized = tz.ToSerializedString();
            Assert.DoesNotContain('!', serialized);

            TimeZoneInfo deserialized = TimeZoneInfo.FromSerializedString(serialized);
            Assert.Equal(tz, deserialized);
            Assert.Equal(serialized, deserialized.ToSerializedString());
        }

        private static void AssertAllRulesHaveNoDaylightTransitions(TimeZoneInfo tz, bool expected)
        {
            // AdjustmentRule.Equals (used by TimeZoneInfo.Equals) does not compare NoDaylightTransitions, so
            // asserting zone equality cannot verify that this flag round-trips. Check it directly on the internal
            // rules, which keep the flag on every platform (GetAdjustmentRules() projects it away on Unix).
            FieldInfo rulesField = typeof(TimeZoneInfo).GetField("_adjustmentRules", BindingFlags.Instance | BindingFlags.NonPublic)!;
            PropertyInfo noDstProp = typeof(TimeZoneInfo.AdjustmentRule).GetProperty("NoDaylightTransitions", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var rules = (TimeZoneInfo.AdjustmentRule[])rulesField.GetValue(tz)!;
            Assert.NotEmpty(rules);
            foreach (TimeZoneInfo.AdjustmentRule rule in rules)
            {
                Assert.Equal(expected, (bool)noDstProp.GetValue(rule)!);
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBuiltWithAggressiveTrimming))]
        public static void FullFidelitySerialization_RuleAndTransitionFields_AreKnown()
        {
            // The full-fidelity trailer serializes every instance field of AdjustmentRule and TransitionTime.
            // If a field is added or removed, update SerializeFullFidelityRules / GetNextFullFidelityRules (and
            // the transition serialization), bump FullFidelityRulesVersion, and then update the expected sets
            // below. This guard exists so the format is not silently left incomplete when the types change.
            AssertInstanceFieldNames(typeof(TimeZoneInfo.AdjustmentRule), new[]
            {
                "_dateStart", "_dateEnd", "_daylightDelta", "_daylightTransitionStart",
                "_daylightTransitionEnd", "_baseUtcOffsetDelta", "_noDaylightTransitions",
            });
            AssertInstanceFieldNames(typeof(TimeZoneInfo.TransitionTime), new[]
            {
                "_timeOfDay", "_month", "_week", "_day", "_dayOfWeek", "_isFixedDateRule",
            });
        }

        private static void AssertInstanceFieldNames(Type type, string[] expected)
        {
            string[] actual = type
                .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .Select(f => f.Name)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(expected.OrderBy(n => n, StringComparer.Ordinal).ToArray(), actual);
        }

        [Fact]
        public static void FromSerializedString_FullFidelityRules_RoundTripsExactly()
        {
            // Native (Unix) time zones store rules that the Windows-shaped public projection cannot
            // represent losslessly: NoDaylightTransitions rules whose boundaries are exact UTC instants
            // with a sub-day time component. These rules are carried in the full-fidelity trailer.
            // This validates that once such rules are present, the round trip preserves them exactly on
            // every platform.
            TimeZoneInfo baseZone = TimeZoneInfo.CreateCustomTimeZone(
                "FullFidelity", TimeSpan.FromHours(2), "FullFidelity", "FullFidelity");
            string baseSerialized = baseZone.ToSerializedString();

            DateTime dateStart = new DateTime(2000, 6, 1, 3, 30, 15, DateTimeKind.Utc);
            DateTime dateEnd = new DateTime(2000, 10, 1, 2, 0, 0, DateTimeKind.Utc).AddTicks(-1);
            TimeSpan daylightDelta = TimeSpan.FromHours(1);

            // !<version>;<count>; then one rule:
            // <startTicks>;<startKind>;<endTicks>;<endKind>;<daylightDeltaTicks>;<baseUtcOffsetDeltaTicks>;<noDst>;<transStart><transEnd>
            // where a default (empty) transition is encoded as "D;".
            string trailer =
                $"!1;1;{dateStart.Ticks};{(int)DateTimeKind.Utc};{dateEnd.Ticks};{(int)DateTimeKind.Utc};{daylightDelta.Ticks};0;1;D;D;";

            TimeZoneInfo zone = TimeZoneInfo.FromSerializedString(baseSerialized + trailer);

            string reserialized = zone.ToSerializedString();
            Assert.Contains('!', reserialized);

            TimeZoneInfo roundTripped = TimeZoneInfo.FromSerializedString(reserialized);
            Assert.Equal(zone, roundTripped);
            Assert.Equal(reserialized, roundTripped.ToSerializedString());
            AssertAllRulesHaveNoDaylightTransitions(roundTripped, expected: true);
        }

        [Fact]
        public static void FromSerializedString_FullFidelityRules_PreservesSubMinuteBaseUtcOffsetDelta()
        {
            // A rule with a sub-minute BaseUtcOffsetDelta cannot be represented by the legacy format, whose
            // offset is written in whole minutes. Such a rule must be carried in the full-fidelity trailer
            // and round trip with its exact tick value preserved on every platform. This is the only field
            // in the trailer that the legacy public projection also stores, so a mismatch here would go
            // unnoticed without an explicit sub-minute value.
            TimeZoneInfo baseZone = TimeZoneInfo.CreateCustomTimeZone(
                "SubMinute", TimeSpan.FromHours(2), "SubMinute", "SubMinute");
            string baseSerialized = baseZone.ToSerializedString();

            DateTime dateStart = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            DateTime dateEnd = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(-1);
            TimeSpan baseUtcOffsetDelta = TimeSpan.FromSeconds(90); // 1.5 minutes: not representable in the legacy whole-minute offset.

            string trailer =
                $"!1;1;{dateStart.Ticks};{(int)DateTimeKind.Utc};{dateEnd.Ticks};{(int)DateTimeKind.Utc};0;{baseUtcOffsetDelta.Ticks};1;D;D;";

            TimeZoneInfo zone = TimeZoneInfo.FromSerializedString(baseSerialized + trailer);

            string reserialized = zone.ToSerializedString();
            // The sub-minute delta must force the full-fidelity trailer and appear in it with its exact ticks.
            Assert.Contains('!', reserialized);
            Assert.Contains($";{baseUtcOffsetDelta.Ticks};", reserialized.Substring(reserialized.IndexOf('!')));

            // The legacy portion stores the offset in whole minutes; a reader that ignores the trailer (for
            // example an older runtime) must still be able to parse it, so it must not contain a fractional
            // minute value. Simulate that reader by stripping the trailer and parsing the legacy rules alone.
            string legacyOnly = reserialized.Substring(0, reserialized.IndexOf('!'));
            TimeZoneInfo legacyZone = TimeZoneInfo.FromSerializedString(legacyOnly);
            Assert.NotNull(legacyZone);

            TimeZoneInfo roundTripped = TimeZoneInfo.FromSerializedString(reserialized);
            Assert.Equal(zone, roundTripped);
            Assert.Equal(reserialized, roundTripped.ToSerializedString());
            AssertAllRulesHaveNoDaylightTransitions(roundTripped, expected: true);
        }

        [Fact]
        public static void ToSerializedString_FullFidelityRules_PreservesFixedAndFloatingTransitions()
        {
            // A rule whose boundaries are exact UTC instants cannot be represented by the Windows-shaped
            // public projection, so it is carried in the full-fidelity trailer. This exercises the trailer
            // encode and decode of both a fixed-date and a floating-date transition on every platform.
            TimeZoneInfo.TransitionTime fixedStart = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 15);
            TimeZoneInfo.TransitionTime floatingEnd = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 10, 5, DayOfWeek.Sunday);
            TimeZoneInfo.AdjustmentRule rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                new DateTime(2000, 1, 1, 1, 0, 0, DateTimeKind.Utc),
                new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(-1),
                TimeSpan.FromHours(1), fixedStart, floatingEnd);

            TimeZoneInfo tz = TimeZoneInfo.CreateCustomTimeZone(
                "Utc Boundary Time", TimeSpan.FromHours(2), "Utc Boundary", "Utc Boundary Standard", "Utc Boundary Daylight",
                new[] { rule });

            string serialized = tz.ToSerializedString();
            Assert.Contains('!', serialized);
            // The trailer must be stamped with the current version (1) so a reader can detect and skip a
            // newer, unrecognized layout. This guards against changing the trailer layout without bumping
            // the version constant.
            Assert.StartsWith("!1;", serialized.Substring(serialized.IndexOf('!')));
            // The fixed ('F') and floating ('W') transitions must be present in the full-fidelity trailer.
            Assert.Contains(";F;", serialized);
            Assert.Contains(";W;", serialized);

            TimeZoneInfo deserialized = TimeZoneInfo.FromSerializedString(serialized);
            Assert.Equal(tz, deserialized);
            Assert.Equal(serialized, deserialized.ToSerializedString());
        }

        [Theory]
        [InlineData("!x;")]
        [InlineData("!1;x;")]
        [InlineData("!1;0;")]
        [InlineData("!1;2147483647;")]
        [InlineData("!1;1;123;9;")]
        [InlineData("!1;1;123;0;456;0;0;0;0;Z;D;")]
        // A NoDaylightTransitions flag other than 0 or 1 is rejected rather than treated as true.
        [InlineData("!1;1;0;0;630000000000000000;0;0;0;2;D;D;")]
        // Valid dates but extreme delta ticks that overflow while CreateAdjustmentRule normalizes them.
        [InlineData("!1;1;0;0;630000000000000000;0;9223372036854775807;9223372036854775807;1;D;D;")]
        public static void FromSerializedString_MalformedFullFidelityTrailer_Throws(string trailer)
        {
            // The full-fidelity trailer is untrusted input. Any malformed marker, version, count, or token
            // must surface as SerializationException, never as an unbounded allocation or an unexpected type.
            TimeZoneInfo baseZone = TimeZoneInfo.CreateCustomTimeZone(
                "Malformed", TimeSpan.FromHours(2), "Malformed", "Malformed");
            string baseSerialized = baseZone.ToSerializedString();

            Assert.Throws<SerializationException>(() => TimeZoneInfo.FromSerializedString(baseSerialized + trailer));
            Assert.NotNull(TimeZoneInfo.FromSerializedString(baseSerialized));
        }

        [Theory]
        [InlineData("X;-480;X;X;X;[01:01:0001;12:31:2006;60;[0;02:00:00;4;1;0;];[0;02:00:00;10;5;0;];00;")]
        [InlineData("X;-480;X;X;X;[01:01:0001;12:31:2006;60;[0;02:00:00;4;1;0;];[0;02:00:00;10;5;0;];")]
        [InlineData("X;-480;X;X;X;[01:01:0001;12:31:2006;60;[0;02:00:00;4;1;0;];[0;02:00:00;10;5;0;];00;1;")]
        [InlineData("X;-480;X;X;X;[01:01:0001;12:31:2006;60;[0;02:00:00;4;1;0;];[0;02:00:00;10;5;0;];00;]")]
        [InlineData("X;-480;X;X;X;Y;")]
        [InlineData("X;-480;X;X;X;[01:01:0001;12:31:2006;60;[0;02:00:00;13;1;0;];[0;02:00:00;10;5;0;];];")]
        public static void FromSerializedString_MalformedAdjustmentRule_Throws(string serialized)
        {
            Assert.Throws<SerializationException>(() => TimeZoneInfo.FromSerializedString(serialized));
        }

        [Fact]
        public static void FromSerializedString_UnknownFullFidelityVersion_IsIgnored()
        {
            // A trailer written by a newer runtime (unrecognized version) must be ignored so the string
            // still deserializes using the legacy rules, rather than throwing or misparsing newer data.
            TimeZoneInfo baseZone = TimeZoneInfo.CreateCustomTimeZone(
                "FutureVersion", TimeSpan.FromHours(2), "FutureVersion", "FutureVersion");
            string baseSerialized = baseZone.ToSerializedString();

            TimeZoneInfo zone = TimeZoneInfo.FromSerializedString(baseSerialized + "!99;whatever;data;");

            Assert.Equal(baseZone, zone);
        }

        [Fact]
        public static void ToSerializedString_LegacyRulesRemainValid_WhenFullFidelityTrailerIgnored()
        {
            // Internal rules with sub-day UTC boundaries can collapse onto the same calendar day in the
            // legacy (date-only) format, which would make consecutive legacy rules overlap. A reader that
            // ignores the full-fidelity trailer (for example an older runtime) validates the legacy rules
            // for chronological order, so the serializer must keep them ordered. Simulate that reader by
            // stripping the trailer and verifying the legacy rules alone still form a valid TimeZoneInfo.
            TimeZoneInfo baseZone = TimeZoneInfo.CreateCustomTimeZone(
                "Colliding", TimeSpan.FromHours(2), "Colliding", "Colliding");
            string baseSerialized = baseZone.ToSerializedString();

            // Two adjacent NoDaylightTransitions rules whose UTC boundaries land on the same calendar day
            // (rule 1 ends at 2000-10-01 01:59:59.9999999Z, rule 2 starts at 2000-10-01 02:00:00Z). Both
            // rules stay within a single calendar year so the Unix projection does not split them across
            // years, and both carry a non-zero whole-minute BaseUtcOffsetDelta so the Unix projection keeps
            // them (it drops NoDaylightTransitions rules only when every delta is zero). That way the legacy
            // portion contains the two rules on every platform and the ordering check below is not vacuous.
            DateTime rule1Start = new DateTime(2000, 3, 1, 0, 0, 0, DateTimeKind.Utc);
            DateTime rule1End = new DateTime(2000, 10, 1, 2, 0, 0, DateTimeKind.Utc).AddTicks(-1);
            DateTime rule2Start = new DateTime(2000, 10, 1, 2, 0, 0, DateTimeKind.Utc);
            DateTime rule2End = new DateTime(2000, 12, 31, 0, 0, 0, DateTimeKind.Utc);
            int utc = (int)DateTimeKind.Utc;
            long baseUtcOffsetDeltaTicks = TimeSpan.FromHours(1).Ticks;

            string trailer =
                $"!1;2;{rule1Start.Ticks};{utc};{rule1End.Ticks};{utc};0;{baseUtcOffsetDeltaTicks};1;D;D;" +
                $"{rule2Start.Ticks};{utc};{rule2End.Ticks};{utc};0;{baseUtcOffsetDeltaTicks};1;D;D;";

            TimeZoneInfo zone = TimeZoneInfo.FromSerializedString(baseSerialized + trailer);
            string serialized = zone.ToSerializedString();

            int markerIndex = serialized.IndexOf('!');
            Assert.True(markerIndex > 0);
            string legacyOnly = serialized.Substring(0, markerIndex);

            // Prove the serializer never emits overlapping legacy rules: extract the whole-day MM:dd:yyyy
            // rule boundaries (two per rule) and verify each rule's start is on or before its end, and each
            // rule ends strictly before the next rule starts. Without the ordering fix, the first rule's end
            // and the second rule's start both land on 2000-10-01 and overlap, which an older reader rejects.
            // Both rules survive the Unix projection, so the legacy portion carries at least the two rules
            // (four dates) on every platform; asserting that minimum keeps the ordering check from passing
            // vacuously.
            List<DateTime> legacyDates = new List<DateTime>();
            foreach (Match match in Regex.Matches(legacyOnly, @"\b\d{2}:\d{2}:\d{4}\b"))
            {
                legacyDates.Add(DateTime.ParseExact(match.Value, "MM:dd:yyyy", CultureInfo.InvariantCulture));
            }
            Assert.True(legacyDates.Count >= 4, "The legacy portion must contain at least the two colliding rules so the ordering check is exercised.");
            Assert.Equal(0, legacyDates.Count % 2);
            for (int i = 0; i + 1 < legacyDates.Count; i += 2)
            {
                Assert.True(legacyDates[i] <= legacyDates[i + 1], "A legacy rule's start date must not be after its end date.");
                if (i + 2 < legacyDates.Count)
                {
                    Assert.True(legacyDates[i + 1] < legacyDates[i + 2], "Consecutive legacy rules must not overlap on the same calendar day.");
                }
            }

            // Must not throw: the legacy rules must be chronologically valid on their own.
            TimeZoneInfo legacyZone = TimeZoneInfo.FromSerializedString(legacyOnly);
            Assert.NotNull(legacyZone);
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows)] // GetAdjustmentRules() returns NoDaylightTransitions rules verbatim only on Windows; Unix projects them to Windows-shaped rules.
        public static void ToSerializedString_NoDaylightTransitionsRule_LegacyPortionPreservesMarker()
        {
            // A NoDaylightTransitions rule is carried in the full-fidelity trailer, but its legacy portion
            // must also emit the NoDaylightTransitions marker so a reader that ignores the trailer (for
            // example an older runtime) reconstructs a Linux-style rule and treats DateStart/DateEnd as an
            // exact UTC window. Without the marker the same reader parses a Windows-style seasonal rule and
            // interprets the placeholder transitions as local time, changing the calculated offsets.
            //
            // The legacy reader distinguishes the optional BaseUtcOffsetDelta and NoDaylightTransitions
            // fields positionally, so a zero BaseUtcOffsetDelta must be written before the marker; otherwise
            // a bare '1' is misread as a one-minute BaseUtcOffsetDelta. This rule uses a zero
            // BaseUtcOffsetDelta to exercise that positional case.
            TimeZoneInfo baseZone = TimeZoneInfo.CreateCustomTimeZone(
                "NoDstMarker", TimeSpan.FromHours(2), "NoDstMarker", "NoDstMarker");
            string baseSerialized = baseZone.ToSerializedString();

            DateTime dateStart = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            DateTime dateEnd = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(-1);
            TimeSpan daylightDelta = TimeSpan.FromHours(1);
            int utc = (int)DateTimeKind.Utc;

            // NoDaylightTransitions rule, zero BaseUtcOffsetDelta, default (empty) transitions.
            string trailer =
                $"!1;1;{dateStart.Ticks};{utc};{dateEnd.Ticks};{utc};{daylightDelta.Ticks};0;1;D;D;";

            TimeZoneInfo zone = TimeZoneInfo.FromSerializedString(baseSerialized + trailer);
            string serialized = zone.ToSerializedString();
            Assert.Contains('!', serialized);

            // Simulate a reader that ignores the full-fidelity trailer: strip it and parse the legacy rules alone.
            string legacyOnly = serialized.Substring(0, serialized.IndexOf('!'));
            TimeZoneInfo legacyZone = TimeZoneInfo.FromSerializedString(legacyOnly);
            TimeZoneInfo.AdjustmentRule legacyRule = Assert.Single(legacyZone.GetAdjustmentRules());

            // The marker must survive in the legacy portion so the rule keeps the UTC-window (Linux) dialect.
            // Reverting the serializer change drops the marker and this reads false.
            bool noDaylightTransitions = (bool)legacyRule.GetType()
                .GetProperty("NoDaylightTransitions", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(legacyRule)!;
            Assert.True(noDaylightTransitions, "The legacy portion must preserve the NoDaylightTransitions marker.");

            // The marker must land in its own field, not be misread as a one-minute BaseUtcOffsetDelta.
            Assert.Equal(TimeSpan.Zero, legacyRule.BaseUtcOffsetDelta);

            // The full string (legacy portion plus trailer) must still round trip exactly.
            TimeZoneInfo roundTripped = TimeZoneInfo.FromSerializedString(serialized);
            Assert.Equal(zone, roundTripped);
            Assert.Equal(serialized, roundTripped.ToSerializedString());
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsBinaryFormatterSupported))]
        [MemberData(nameof(SystemTimeZonesTestData))]
        public static void BinaryFormatter_RoundTrips(TimeZoneInfo timeZone)
        {
            BinaryFormatter formatter = new BinaryFormatter();

            using (MemoryStream stream = new MemoryStream())
            {
                formatter.Serialize(stream, timeZone);
                stream.Position = 0;

                TimeZoneInfo deserializedTimeZone = (TimeZoneInfo)formatter.Deserialize(stream);
                Assert.Equal(timeZone, deserializedTimeZone);
            }
        }

        [Fact]
        public static void TimeZoneInfo_DoesConvertTimeForOldDatesOfTimeZonesWithExceedingMaxRange()
        {
            // On some OSes this time zone contains old adjustment rules which have offset higher than 14h
            TimeZoneInfo tzi = TryGetSystemTimeZone("Asia/Manila");
            if (tzi == null)
            {
                // Time zone could not be found
                return;
            }

            // Assert.DoesNotThrow
            TimeZoneInfo.ConvertTime(new DateTimeOffset(1800, 4, 4, 10, 10, 4, 2, TimeSpan.Zero), tzi);
        }

        [Fact]
        public static void GetSystemTimeZones_AllTimeZonesHaveOffsetInValidRange()
        {
            foreach (TimeZoneInfo tzi in TimeZoneInfo.GetSystemTimeZones())
            {
                foreach (TimeZoneInfo.AdjustmentRule ar in tzi.GetAdjustmentRules())
                {
                    try
                    {
                        Assert.True(Math.Abs((tzi.GetUtcOffset(ar.DateStart)).TotalHours) <= 14.0);
                    }
                    catch (Exception ex)
                    {
                        string message = $"`tzi.GetUtcOffset({ar.DateStart})` throws ArgumentOutOfRangeException" +
                            Environment.NewLine +
                            $" for TimeZoneInfo '{tzi.Id}' with BaseUtcOffset '{tzi.BaseUtcOffset}'" +
                            Environment.NewLine +
                            $" and AdjustmentRule DateStart '{ar.DateStart}', DateEnd '{ar.DateEnd}', DaylightDelta '{ar.DaylightDelta}'" +
                            Environment.NewLine +
                            $"BaseUtcOffsetDelta         : {ar.BaseUtcOffsetDelta}" +
                            Environment.NewLine +
                            $"DaylightTransitionStart    : M:{ar.DaylightTransitionStart.Month}, D:{ar.DaylightTransitionStart.Day}, W:{ar.DaylightTransitionStart.Week}, DoW:{ar.DaylightTransitionStart.DayOfWeek}, Time:{ar.DaylightTransitionStart.TimeOfDay}, FixedDate:{ar.DaylightTransitionStart.IsFixedDateRule}" +
                            Environment.NewLine +
                            $"DaylightTransitionEnd      : M:{ar.DaylightTransitionEnd.Month}, D:{ar.DaylightTransitionEnd.Day}, W:{ar.DaylightTransitionEnd.Week}, DoW:{ar.DaylightTransitionEnd.DayOfWeek}, Time:{ar.DaylightTransitionEnd.TimeOfDay}, FixedDate:{ar.DaylightTransitionEnd.IsFixedDateRule}" +
                            Environment.NewLine +
                            $"NoDaylightTransitions      : {ar.GetType().GetProperty("NoDaylightTransitions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ar)}";

                        throw new Exception(message, ex);
                    }
                }
            }
        }

        private static byte[] s_timeZoneFileContents = new byte[]
        {
            //
            // Start of v1 Header
            //

                        // Magic bytes "TZif"
            /* 0000 */  0x54, 0x5A, 0x69, 0x66,

                        // Version "2".
            /* 0004 */  0x32,

                        // Fifteen bytes containing zeros reserved for future use.
            /* 0005 */  0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,

                        // The number of UT/local indicators stored in the file
            /* 0014 */  0x00, 0x00, 0x00, 0x00,

                        // The number of standard/wall indicators stored in the file
            /* 0018 */  0x00, 0x00, 0x00, 0x00,

                        // The number of leap seconds for which data entries are stored in the file
            /* 001c */  0x00, 0x00, 0x00, 0x00,

                        // The number of transition times for which data entries are stored in the file
            /* 0020 */  0x00, 0x00, 0x00, 0x00,

                        // The number of local time types for which data entries are stored in the file (must not be zero)
            /* 0024 */  0x00, 0x00, 0x00, 0x01,

                        // The number of bytes of time zone abbreviation strings stored in the file
            /* 0028 */  0x00, 0x00, 0x00, 0x00,

            //
            // End of v1 Header
            //

                       // Padding for times count (time type count = 1 * 6 (sizeof(ttinfo)))
                       // struct ttinfo {
                       //     int32_t        tt_utoff;
                       //     unsigned char  tt_isdst;
                       //     unsigned char  tt_desigidx;
                       // };
            /* 002C */ 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,

            //
            // Start of v2 header
            //

                        //  Magic bytes "TZif"
            /* 0032 */  0x54, 0x5A, 0x69, 0x66,

                        // Version "2"
            /* 0036 */  0x32,

                        // Reserved Bytes
            /* 0037 */  0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,

                        // The number of UT/local indicators stored in the file
            /* 0046 */  0x00, 0x00, 0x00, 0x01,

                        // The number of standard/wall indicators stored in the file
            /* 004A */  0x00, 0x00, 0x00, 0x01,

                        // The number of leap seconds for which data entries are stored in the file
            /* 004E */  0x00, 0x00, 0x00, 0x00,

                        // The number of transition times for which data entries are stored in the file
            /* 0052 */  0x00, 0x00, 0x00, 0x01,

                        // The number of local time types for which data entries are stored in the file (must not be zero)
            /* 0056 */  0x00, 0x00, 0x00, 0x01,

                        // The number of bytes of time zone abbreviation strings stored in the file
            /* 005A */  0x00, 0x00, 0x00, 0x0C,

                        //  Transition 0 # seconds
            /* 005E */  0xF8, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,

                        // transition table[0] has the locale time types index
            /* 0065 */  0x00,

                        // ttinfo table[0]: <UtcOffset:-00:30:20, IsDst::00, TZ Abbre Index: 00>
            /* 0066 */  0xFF, 0xFF, 0xF8, 0xE4, 0x00, 0x00,

                        // Zone abbreviation strings: "LMT+01+00"
            /* 0072 */  0x4C, 0x4D, 0x54, 0x00, 0x2B, 0x30, 0x31, 0x00, 0x2B, 0x30, 0x30, 0x00,

                        // standard/wall indicators values [0, 0, 0, 0, 0]
            /* 007E */  0x00,

                        // UT/local indicators [0, 0, 0, 0, 0]
            /* 007F */  0x00,
            // POSIX Rule: <+00>0<+01>,0/0,J365/25
            // 0x0A, 0x3C, 0x2B, 0x30, 0x30, 0x3E, 0x30, 0x3C, 0x2B, 0x30, 0x31,
            // 0x3E, 0x2C, 0x30, 0x2F, 0x30, 0x2C, 0x4A, 0x33, 0x36, 0x35, 0x2F, 0x32, 0x35, 0x0A
        };

        // https://github.com/dotnet/runtime/issues/73031 is the tracking issue to investigate the test failure on Android.
        private static bool CanRunNJulianRuleTest => !PlatformDetection.IsLinuxBionic && RemoteExecutor.IsSupported;

        [ConditionalTheory(typeof(TimeZoneInfoTests), nameof(CanRunNJulianRuleTest))]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        [InlineData("<+00>0<+01>,0/0,J365/25", 1, 1, true)]
        [InlineData("<+00>0<+01>,30/0,J365/25", 31, 1, true)]
        [InlineData("<+00>0<+01>,31/0,J365/25", 1, 2, true)]
        [InlineData("<+00>0<+01>,58/0,J365/25", 28, 2, true)]
        [InlineData("<+00>0<+01>,59/0,J365/25", 0, 0, false)]
        [InlineData("<+00>0<+01>,9999999/0,J365/25", 0, 0, false)]
        [InlineData("<+00>0<+01>,A/0,J365/25", 0, 0, false)]
        public static void NJulianRuleTest(string posixRule, int dayNumber, int monthNumber, bool shouldSucceed)
        {
            string zoneFilePath = Path.GetTempPath() + Path.GetRandomFileName();
            using (FileStream fs = new FileStream(zoneFilePath, FileMode.Create))
            {
                fs.Write(s_timeZoneFileContents.AsSpan());

                // Append the POSIX rule
                fs.WriteByte(0x0A);
                foreach (char c in posixRule)
                {
                    fs.WriteByte((byte)c);
                }
                fs.WriteByte(0x0A);
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo() { UseShellExecute = false };
                psi.Environment.Add("TZ", zoneFilePath);

                RemoteExecutor.Invoke((day, month, succeed) =>
                {
                    bool expectedToSucceed = bool.Parse(succeed);
                    int d = int.Parse(day);
                    int m = int.Parse(month);

                    TimeZoneInfo.AdjustmentRule[] rules = TimeZoneInfo.Local.GetAdjustmentRules();

                    if (expectedToSucceed)
                    {
                        Assert.Equal(1, rules.Length);
                        Assert.Equal(d, rules[0].DaylightTransitionStart.Day);
                        Assert.Equal(m, rules[0].DaylightTransitionStart.Month);
                    }
                    else
                    {
                        Assert.Equal(0, rules.Length);
                    }
                }, dayNumber.ToString(), monthNumber.ToString(), shouldSucceed.ToString(), new RemoteInvokeOptions { StartInfo = psi }).Dispose();
            }
            finally
            {
                try { File.Delete(zoneFilePath); } catch { } // don't fail the test if we couldn't delete the file.
            }
        }

        public static IEnumerable<object[]> PosixRuleAfterLastTransition_TestData()
        {
            // Southern hemisphere zone (Australia/Lord_Howe). The last explicit transition starts daylight saving time late in the year,
            // which is how files generated with "zic -b fat" hand over to the POSIX rule.
            yield return new object[]
            {
                "<+1030>-10:30<+11>-11,M10.1.0,M4.1.0",
                new[] { "2036-10-04T15:30:00,1", "2037-04-04T15:00:00,0", "2037-10-03T15:30:00,1" },
                new[]
                {
                    "U,2037-10-03T15:29:59,10:30,False",
                    "U,2037-10-03T15:30:00,11:00,True",
                    "U,2037-12-31T12:59:59,11:00,True",
                    "U,2037-12-31T13:00:00,11:00,True",
                    "U,2038-01-01T00:00:00,11:00,True",
                    "U,2038-04-03T14:59:59,11:00,True",
                    "U,2038-04-03T15:00:00,10:30,False",
                    "L,2037-12-31T23:30:00,2037-12-31T12:30:00",
                    "L,2038-01-01T00:30:00,2037-12-31T13:30:00",
                }
            };

            // Same zone, with the last explicit transition ending daylight saving time early in the year,
            // which is how files generated with "zic -b slim" hand over to the POSIX rule.
            yield return new object[]
            {
                "<+1030>-10:30<+11>-11,M10.1.0,M4.1.0",
                new[] { "2007-03-24T15:00:00,0", "2007-10-27T15:30:00,1", "2008-04-05T15:00:00,0" },
                new[]
                {
                    "U,2008-04-05T14:59:59,11:00,True",
                    "U,2008-04-05T15:00:00,10:30,False",
                    "U,2008-07-01T00:00:00,10:30,False",
                    "U,2008-10-04T15:29:59,10:30,False",
                    "U,2008-10-04T15:30:00,11:00,True",
                    "U,2008-12-31T13:00:00,11:00,True",
                    "L,2008-07-01T12:00:00,2008-07-01T01:30:00",
                    "L,2008-12-31T23:30:00,2008-12-31T12:30:00",
                }
            };

            // Northern hemisphere zone (America/New_York), with the last explicit transition starting daylight saving time.
            yield return new object[]
            {
                "EST5EDT,M3.2.0,M11.1.0",
                new[] { "2006-04-02T07:00:00,1", "2006-10-29T06:00:00,0", "2007-03-11T07:00:00,1" },
                new[]
                {
                    "U,2007-03-11T06:59:59,-05:00,False",
                    "U,2007-03-11T07:00:00,-04:00,True",
                    "U,2007-07-01T00:00:00,-04:00,True",
                    "U,2007-11-04T05:59:59,-04:00,True",
                    "U,2007-11-04T06:00:00,-05:00,False",
                    "U,2008-03-09T07:00:00,-04:00,True",
                    "L,2007-07-01T12:00:00,2007-07-01T16:00:00",
                }
            };
        }

        [Fact]
        public static void FromSerializedString_PosixRuleAfterLastTransition_ContinuesRecurringTransitions()
        {
            TimeZoneInfo baseZone = TimeZoneInfo.CreateCustomTimeZone(
                "LordHoweSerialized", new TimeSpan(10, 30, 0), "Lord Howe", "Lord Howe Standard Time");

            DateTime standardStart = new DateTime(2037, 4, 4, 15, 0, 0, DateTimeKind.Utc);
            DateTime daylightStart = new DateTime(2037, 10, 3, 15, 30, 0, DateTimeKind.Utc);
            DateTime maxDate = DateTime.MaxValue;
            int utc = (int)DateTimeKind.Utc;
            int unspecified = (int)DateTimeKind.Unspecified;
            long transitionTimeTicks = TimeSpan.FromHours(2).Ticks;
            long daylightDeltaTicks = TimeSpan.FromMinutes(30).Ticks;

            // Simulate Unix serialization: an exact UTC standard-time interval followed by a recurring
            // rule that starts at the last explicit transition.
            string trailer =
                $"!1;2;{standardStart.Ticks};{utc};{daylightStart.AddTicks(-1).Ticks};{utc};0;0;1;D;D;" +
                $"{daylightStart.Ticks};{utc};{maxDate.Ticks};{unspecified};{daylightDeltaTicks};0;0;" +
                $"W;{transitionTimeTicks};10;1;{(int)DayOfWeek.Sunday};" +
                $"W;{transitionTimeTicks};4;1;{(int)DayOfWeek.Sunday};";

            TimeZoneInfo zone = TimeZoneInfo.FromSerializedString(baseZone.ToSerializedString() + trailer);

            DateTimeOffset beforeAprilTransition = new DateTimeOffset(2038, 4, 3, 14, 59, 59, TimeSpan.Zero);
            DateTimeOffset afterAprilTransition = new DateTimeOffset(2038, 4, 3, 15, 0, 0, TimeSpan.Zero);
            DateTimeOffset handoffYearEnd = new DateTimeOffset(2037, 12, 31, 13, 0, 0, TimeSpan.Zero);

            Assert.Equal(TimeSpan.FromHours(11), zone.GetUtcOffset(handoffYearEnd));
            Assert.True(zone.IsDaylightSavingTime(handoffYearEnd));
            Assert.True(zone.IsDaylightSavingTime(beforeAprilTransition));
            Assert.Equal(TimeSpan.FromHours(10) + TimeSpan.FromMinutes(30), zone.GetUtcOffset(afterAprilTransition));
            Assert.False(zone.IsDaylightSavingTime(afterAprilTransition));
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        [MemberData(nameof(PosixRuleAfterLastTransition_TestData))]
        public static void PosixRuleAfterLastTransition_ContinuesFromLastTransitionState(string posixRule, string[] transitions, string[] expectations)
        {
            string zoneFilePath = Path.GetTempPath() + Path.GetRandomFileName();
            File.WriteAllBytes(zoneFilePath, CreateTZifFile(posixRule, transitions));

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo() { UseShellExecute = false };
                psi.Environment.Add("TZ", zoneFilePath);

                RemoteExecutor.Invoke(static (string expectationList) =>
                {
                    TimeZoneInfo local = TimeZoneInfo.Local;

                    foreach (string expectation in expectationList.Split('|'))
                    {
                        string[] parts = expectation.Split(',');
                        DateTime dateTime = DateTime.Parse(parts[1], CultureInfo.InvariantCulture);

                        if (parts[0] == "U")
                        {
                            DateTimeOffset utc = new DateTimeOffset(dateTime, TimeSpan.Zero);
                            Assert.True(TimeSpan.Parse(parts[2], CultureInfo.InvariantCulture) == local.GetUtcOffset(utc), $"Offset at {expectation}");
                            Assert.True(bool.Parse(parts[3]) == local.IsDaylightSavingTime(utc), $"Daylight saving at {expectation}");
                        }
                        else
                        {
                            Assert.False(local.IsAmbiguousTime(dateTime), $"Ambiguous at {expectation}");
                            Assert.Equal(DateTime.Parse(parts[2], CultureInfo.InvariantCulture), TimeZoneInfo.ConvertTimeToUtc(dateTime, local));
                        }
                    }
                }, string.Join("|", expectations), new RemoteInvokeOptions { StartInfo = psi }).Dispose();
            }
            finally
            {
                try { File.Delete(zoneFilePath); } catch { } // don't fail the test if we couldn't delete the file.
            }
        }

        // Creates a TZif version 2 file with the given transitions ("utc-time,type", where type 0 is standard time and 1 is daylight saving time)
        // followed by the given POSIX rule. Both local time types are derived from the POSIX rule.
        private static byte[] CreateTZifFile(string posixRule, string[] transitions)
        {
            Match match = Regex.Match(posixRule, @"^(?:<[^>]+>|[A-Za-z]+)([+-]?\d+(?::\d+)?)(?:<[^>]+>|[A-Za-z]+)([+-]?\d+(?::\d+)?)?,");
            Assert.True(match.Success);
            TimeSpan standardOffset = -ParseOffset(match.Groups[1].Value);
            TimeSpan daylightOffset = match.Groups[2].Success ? -ParseOffset(match.Groups[2].Value) : standardOffset + TimeSpan.FromHours(1);

            using MemoryStream stream = new MemoryStream();

            // Version 1 header and data block with no transitions and a single local time type.
            WriteHeader(stream, transitionCount: 0, typeCount: 1, abbreviationLength: 0);
            stream.Write(new byte[6]);

            WriteHeader(stream, transitions.Length, typeCount: 2, abbreviationLength: 4);
            foreach (string transition in transitions)
            {
                DateTimeOffset time = new DateTimeOffset(DateTime.Parse(transition.Split(',')[0], CultureInfo.InvariantCulture), TimeSpan.Zero);
                WriteBigEndian(stream, time.ToUnixTimeSeconds(), 8);
            }
            foreach (string transition in transitions)
            {
                stream.WriteByte(byte.Parse(transition.Split(',')[1], CultureInfo.InvariantCulture));
            }

            WriteLocalTimeType(stream, standardOffset, isDst: false, abbreviationIndex: 0);
            WriteLocalTimeType(stream, daylightOffset, isDst: true, abbreviationIndex: 2);
            stream.Write("S\0D\0"u8);
            stream.Write(new byte[4]); // standard/wall and UT/local indicators

            stream.WriteByte((byte)'\n');
            stream.Write(System.Text.Encoding.ASCII.GetBytes(posixRule));
            stream.WriteByte((byte)'\n');

            return stream.ToArray();

            static TimeSpan ParseOffset(string value)
            {
                bool negative = value.StartsWith('-');
                string[] parts = value.TrimStart('+', '-').Split(':');
                TimeSpan offset = new TimeSpan(int.Parse(parts[0], CultureInfo.InvariantCulture), parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0, 0);
                return negative ? -offset : offset;
            }

            static void WriteHeader(Stream stream, int transitionCount, int typeCount, int abbreviationLength)
            {
                stream.Write("TZif2"u8);
                stream.Write(new byte[15]);
                WriteBigEndian(stream, transitionCount == 0 ? 0 : typeCount, 4); // UT/local indicators
                WriteBigEndian(stream, transitionCount == 0 ? 0 : typeCount, 4); // standard/wall indicators
                WriteBigEndian(stream, 0, 4); // leap seconds
                WriteBigEndian(stream, transitionCount, 4);
                WriteBigEndian(stream, typeCount, 4);
                WriteBigEndian(stream, abbreviationLength, 4);
            }

            static void WriteLocalTimeType(Stream stream, TimeSpan offset, bool isDst, byte abbreviationIndex)
            {
                WriteBigEndian(stream, (long)offset.TotalSeconds, 4);
                stream.WriteByte(isDst ? (byte)1 : (byte)0);
                stream.WriteByte(abbreviationIndex);
            }

            static void WriteBigEndian(Stream stream, long value, int byteCount)
            {
                for (int i = byteCount - 1; i >= 0; i--)
                {
                    stream.WriteByte((byte)(value >> (8 * i)));
                }
            }
        }

        [ConditionalFact(typeof(TimeZoneInfoTests), nameof(CanRunNJulianRuleTest))]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public static void TZif_StandardOffsetBeyondMax_IsClamped()
        {
            // Standard offset -14:30 with daylight offset -13:30: the standard offset is out of range even though the daylight one is not.
            string zoneFilePath = Path.GetTempPath() + Path.GetRandomFileName();
            File.WriteAllBytes(zoneFilePath, [.. s_timeZoneFileContents, .. "\n<-1430>14:30<-1330>13:30,M3.2.0,M11.1.0\n"u8]);

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo() { UseShellExecute = false };
                psi.Environment.Add("TZ", zoneFilePath);

                RemoteExecutor.Invoke(() =>
                {
                    Assert.Equal(TimeSpan.FromHours(-14), TimeZoneInfo.Local.GetUtcOffset(new DateTime(2020, 1, 15, 0, 0, 0, DateTimeKind.Utc)));
                    Assert.Equal(TimeSpan.FromHours(-13), TimeZoneInfo.Local.GetUtcOffset(new DateTime(2020, 7, 15, 0, 0, 0, DateTimeKind.Utc)));
                }, new RemoteInvokeOptions { StartInfo = psi }).Dispose();
            }
            finally
            {
                try { File.Delete(zoneFilePath); } catch { } // don't fail the test if we couldn't delete the file.
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public static void ArbitraryTZ_UsedAsLocal()
        {
            const string tzId = "America/Monterrey";
            const string tzPath = "/usr/share/zoneinfo/" + tzId;

            if (!File.Exists(tzPath))
            {
                throw new SkipTestException($"The file {tzPath} does not exist.");
            }

            string tmp = Path.GetTempPath() + Path.GetRandomFileName();
            File.WriteAllBytes(tmp, File.ReadAllBytes(tzPath));

            ProcessStartInfo psi = new ProcessStartInfo() { UseShellExecute = false };
            psi.Environment.Add("TZ", tzPath);

            RemoteExecutor.Invoke(() =>
            {
                TimeZoneInfo tzi = TimeZoneInfo.GetSystemTimeZones().FirstOrDefault(t => t.Id == tzId);

                Assert.NotNull(tzi);
                Assert.Equal(tzi.Id, TimeZoneInfo.Local.Id);
            }, new RemoteInvokeOptions { StartInfo = psi }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void TimeZoneInfo_LocalZoneWithInvariantMode()
        {
            string hostTZId = TimeZoneInfo.Local.Id;

            ProcessStartInfo psi = new ProcessStartInfo() { UseShellExecute = false };
            psi.Environment.Add("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT", PlatformDetection.IsInvariantGlobalization ? "0" : "1");

            RemoteExecutor.Invoke((tzId, hostIsRunningInInvariantMode) =>
            {
                bool hostInvariantMode = bool.Parse(hostIsRunningInInvariantMode);

                if (!hostInvariantMode)
                {
                    // If hostInvariantMode is false, means the child process should enable the globalization invariant mode.
                    // We validate here that by trying to create a culture which should throws in such mode.
                    Assert.Throws<CultureNotFoundException>(() => CultureInfo.GetCultureInfo("en-US"));
                }

                Assert.Equal(tzId, TimeZoneInfo.Local.Id);

            }, hostTZId, PlatformDetection.IsInvariantGlobalization.ToString(), new RemoteInvokeOptions { StartInfo = psi }).Dispose();
        }

        [Fact]
        public static void TimeZoneInfo_DaylightDeltaIsNoMoreThan12Hours()
        {
            foreach (TimeZoneInfo tzi in TimeZoneInfo.GetSystemTimeZones())
            {
                foreach (TimeZoneInfo.AdjustmentRule ar in tzi.GetAdjustmentRules())
                {
                    Assert.True(Math.Abs(ar.DaylightDelta.TotalHours) <= 12.0);
                }
            }
        }

        [Theory]
        [MemberData(nameof(SystemTimeZonesTestData))]
        public static void TimeZoneInfo_DisplayNameStartsWithOffset(TimeZoneInfo tzi)
        {
            if (s_UtcAliases.Contains(tzi.Id, StringComparer.OrdinalIgnoreCase))
            {
                // UTC and all of its aliases (Etc/UTC, and others) start with just "(UTC) "
                Assert.StartsWith("(UTC) ", tzi.DisplayName);
            }
            else if (s_GMTAliases.Contains(tzi.Id, StringComparer.OrdinalIgnoreCase))
            {
                Assert.StartsWith("GMT", tzi.DisplayName);
            }
            else
            {
                Assert.False(string.IsNullOrWhiteSpace(tzi.StandardName));
                Match match = Regex.Match(tzi.DisplayName, @"^\(UTC(?<sign>\+|-)(?<amount>[0-9]{2}:[0-9]{2})\) \S.*", RegexOptions.ExplicitCapture);
                Assert.True(match.Success);

                // see https://github.com/dotnet/corefx/pull/33204#issuecomment-438782500
                if (PlatformDetection.IsNotWindowsNanoServer)
                {
                    string offset = (match.Groups["sign"].Value == "-" ? "-" : "") + match.Groups["amount"].Value;
                    TimeSpan ts = TimeSpan.Parse(offset);
                    if (PlatformDetection.IsWindows &&
                        tzi.BaseUtcOffset != ts &&
                        (tzi.Id.Contains("Morocco") || tzi.Id.Contains("Volgograd")))
                    {
                        // Windows data can report display name with UTC+01:00 offset which is not matching the actual BaseUtcOffset.
                        // We special case this in the test to avoid the test failures like:
                        //      01:00 != 00:00:00, dn:(UTC+01:00) Casablanca, sn:Morocco Standard Time
                        //      04:00 != 03:00:00, dn:(UTC+04:00) Volgograd, sn:Volgograd Standard Time
                        if (tzi.Id.Contains("Morocco"))
                        {
                            Assert.True(tzi.BaseUtcOffset == new TimeSpan(0, 0, 0), $"{offset} != {tzi.BaseUtcOffset}, dn:{tzi.DisplayName}, sn:{tzi.StandardName}");
                        }
                        else
                        {
                            // Volgograd, Russia
                            Assert.True(tzi.BaseUtcOffset == new TimeSpan(3, 0, 0), $"{offset} != {tzi.BaseUtcOffset}, dn:{tzi.DisplayName}, sn:{tzi.StandardName}");
                        }
                    }
                    else
                    {
                        Assert.True(tzi.BaseUtcOffset == ts || tzi.GetUtcOffset(DateTime.Now) == ts, $"{offset} != {tzi.BaseUtcOffset}, dn:{tzi.DisplayName}, sn:{tzi.StandardName}");
                    }
                }
            }
        }

        public static IEnumerable<object[]> AlternativeName_TestData()
        {
            yield return new object[] { "Pacific Standard Time", "America/Los_Angeles" };
            yield return new object[] { "AUS Eastern Standard Time", "Australia/Sydney" };
            yield return new object[] { "GMT Standard Time", "Europe/London" };
            yield return new object[] { "Tonga Standard Time", "Pacific/Tongatapu" };
            yield return new object[] { "W. Australia Standard Time", "Australia/Perth" };
            yield return new object[] { "E. South America Standard Time", "America/Sao_Paulo" };
            yield return new object[] { "E. Africa Standard Time", "Africa/Nairobi" };
            yield return new object[] { "W. Europe Standard Time", "Europe/Berlin" };
            yield return new object[] { "Russian Standard Time", "Europe/Moscow" };
            yield return new object[] { "Libya Standard Time", "Africa/Tripoli" };
            yield return new object[] { "South Africa Standard Time", "Africa/Johannesburg" };
            yield return new object[] { "Morocco Standard Time", "Africa/Casablanca" };
            yield return new object[] { "Newfoundland Standard Time", "America/St_Johns" };
            yield return new object[] { "Iran Standard Time", "Asia/Tehran" };

            if (SupportLegacyTimeZoneNames)
            {
                yield return new object[] { "Argentina Standard Time", "America/Argentina/Catamarca" };
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotBrowser), nameof(PlatformDetection.IsNotWasi))]
        [MemberData(nameof(AlternativeName_TestData))]
        public static void UsingAlternativeTimeZoneIdsTest(string windowsId, string ianaId)
        {
            if (PlatformDetection.ICUVersion.Major >= 52 && !PlatformDetection.IsiOS && !PlatformDetection.IstvOS)
            {
                TimeZoneInfo tzi1 = TimeZoneInfo.FindSystemTimeZoneById(ianaId);
                TimeZoneInfo tzi2 = TimeZoneInfo.FindSystemTimeZoneById(windowsId);

                Assert.Equal(tzi1.BaseUtcOffset, tzi2.BaseUtcOffset);
                Assert.NotEqual(tzi1.Id, tzi2.Id);

                Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById(ianaId, out tzi1));
                Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById(windowsId, out tzi2));

                Assert.Equal(tzi1.BaseUtcOffset, tzi2.BaseUtcOffset);
                Assert.NotEqual(tzi1.Id, tzi2.Id);
            }
            else
            {
                Assert.Throws<TimeZoneNotFoundException>(() => TimeZoneInfo.FindSystemTimeZoneById(s_isWindows ? ianaId : windowsId));
                TimeZoneInfo tzi = TimeZoneInfo.FindSystemTimeZoneById(s_isWindows ? windowsId : ianaId);

                Assert.False(TimeZoneInfo.TryFindSystemTimeZoneById(s_isWindows ? ianaId : windowsId, out _));
                Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById(s_isWindows ? windowsId : ianaId, out _));
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsAndroid))]
        [InlineData("GMT+1", 1)]
        [InlineData("GMT-1", -1)]
        [InlineData("GMT+5", 5)]
        [InlineData("GMT-5", -5)]
        [InlineData("GMT+12", 12)]
        [InlineData("GMT-12", -12)]
        public static void AndroidGMTOffsetTimeZoneTest(string id, int expectedOffsetHours)
        {
            TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById(id);
            Assert.Equal(TimeSpan.FromHours(expectedOffsetHours), tz.BaseUtcOffset);
            Assert.False(tz.SupportsDaylightSavingTime);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsAndroid), nameof(PlatformDetection.IsIcuGlobalization))]
        public static void AndroidGMTNameNotMistakenForGMTOffsetTimeZoneTest()
        {
            // "GMT Standard Time" is the Windows time zone for Great Britain (Europe/London)
            // which observes daylight savings time. It should not be treated as a fixed-offset
            // "GMT+/-" time zone.
            Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById("GMT Standard Time", out TimeZoneInfo tz));
            Assert.True(tz.SupportsDaylightSavingTime);

            // In summer, London observes BST (UTC+1)
            var summerDate = new DateTime(2024, 6, 15, 12, 0, 0, DateTimeKind.Utc);
            Assert.Equal(TimeSpan.FromHours(1), tz.GetUtcOffset(summerDate));
        }

        public static bool SupportIanaNamesConversion => PlatformDetection.IsNotMobile && PlatformDetection.ICUVersion.Major >= 52;
        public static bool SupportIanaNamesConversionAndRemoteExecution => SupportIanaNamesConversion && RemoteExecutor.IsSupported;
        public static bool DoesNotSupportIanaNamesConversion => !SupportIanaNamesConversion;

        // This test is executed using the remote execution because it needs to run before creating the time zone cache to ensure testing with that state.
        // There are already other tests that test after creating the cache.
        [ConditionalFact(typeof(TimeZoneInfoTests), nameof(SupportIanaNamesConversionAndRemoteExecution))]
        public static void IsIanaIdWithNotCacheTest()
        {
            RemoteExecutor.Invoke(() =>
            {
                Assert.Equal(!s_isWindows || TimeZoneInfo.Local.Id.Equals("Utc", StringComparison.OrdinalIgnoreCase), TimeZoneInfo.Local.HasIanaId);

                TimeZoneInfo tzi = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");
                Assert.False(tzi.HasIanaId);

                tzi = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
                Assert.True(tzi.HasIanaId);
            }).Dispose();
        }

        [ConditionalFact(typeof(TimeZoneInfoTests), nameof(SupportIanaNamesConversion))]
        public static void IsIanaIdTest()
        {
            bool expected = !s_isWindows;

            Assert.Equal((expected || TimeZoneInfo.Local.Id.Equals("Utc", StringComparison.OrdinalIgnoreCase)), TimeZoneInfo.Local.HasIanaId);

            foreach (TimeZoneInfo tzi in TimeZoneInfo.GetSystemTimeZones())
            {
                Assert.True((expected || tzi.Id.Equals("Utc", StringComparison.OrdinalIgnoreCase)) == tzi.HasIanaId, $"`{tzi.Id}` has wrong IANA Id indicator");
            }

            Assert.False(TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time").HasIanaId, $" should not be IANA Id.");
            Assert.True(TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles").HasIanaId, $"'America/Los_Angeles' should be IANA Id");
        }

        [ConditionalFact(typeof(TimeZoneInfoTests), nameof(DoesNotSupportIanaNamesConversion))]
        [PlatformSpecific(~TestPlatforms.Android)]
        public static void UnsupportedImplicitConversionTest()
        {
            string nonNativeTzName = s_isWindows ? "America/Los_Angeles" : "Pacific Standard Time";

            Assert.Throws<TimeZoneNotFoundException>(() => TimeZoneInfo.FindSystemTimeZoneById(nonNativeTzName));

            Assert.False(TimeZoneInfo.TryFindSystemTimeZoneById(nonNativeTzName, out _));
        }

        [ConditionalTheory(typeof(TimeZoneInfoTests), nameof(SupportIanaNamesConversion))]
        [InlineData("Pacific Standard Time", "America/Los_Angeles")]
        [InlineData("AUS Eastern Standard Time", "Australia/Sydney")]
        [InlineData("GMT Standard Time", "Europe/London")]
        [InlineData("Tonga Standard Time", "Pacific/Tongatapu")]
        [InlineData("W. Australia Standard Time", "Australia/Perth")]
        [InlineData("E. South America Standard Time", "America/Sao_Paulo")]
        [InlineData("E. Africa Standard Time", "Africa/Nairobi")]
        [InlineData("W. Europe Standard Time", "Europe/Berlin")]
        [InlineData("Russian Standard Time", "Europe/Moscow")]
        [InlineData("Libya Standard Time", "Africa/Tripoli")]
        [InlineData("South Africa Standard Time", "Africa/Johannesburg")]
        [InlineData("Morocco Standard Time", "Africa/Casablanca")]
        [InlineData("Argentina Standard Time", "America/Buenos_Aires")]
        [InlineData("Newfoundland Standard Time", "America/St_Johns")]
        [InlineData("Iran Standard Time", "Asia/Tehran")]
        public static void IdsConversionsTest(string windowsId, string ianaId)
        {
            Assert.True(TimeZoneInfo.TryConvertIanaIdToWindowsId(ianaId, out string winId));
            Assert.Equal(windowsId, winId);

            Assert.True(TimeZoneInfo.TryConvertWindowsIdToIanaId(winId, out string ianaConvertedId));
            Assert.Equal(ianaId, ianaConvertedId);
        }

        [ConditionalTheory(typeof(TimeZoneInfoTests), nameof(SupportIanaNamesConversion))]
        [InlineData("Pacific Standard Time", "CA", "America/Vancouver", "America/Los_Angeles")]
        [InlineData("Pacific Standard Time", "US", "America/Los_Angeles")]
        [InlineData("Pacific Standard Time", "\u0600NotValidRegion", "America/Los_Angeles")]
        [InlineData("Central Europe Standard Time", "DJ", "Europe/Budapest")]
        [InlineData("Central Europe Standard Time", "\uFFFFNotValidRegion", "Europe/Budapest")]
        [InlineData("Central Europe Standard Time", "CZ", "Europe/Prague")]
        [InlineData("Central Europe Standard Time", "SI", "Europe/Ljubljana")]
        [InlineData("Central Europe Standard Time", "SK", "Europe/Bratislava")]
        [InlineData("Central Europe Standard Time", "AL", "Europe/Tirane")]
        [InlineData("Central Europe Standard Time", "ME", "Europe/Podgorica")]
        [InlineData("Central Europe Standard Time", "RS", "Europe/Belgrade")]
        // lowercased region name cases:
        [InlineData("Cen. Australia Standard Time", "au", "Australia/Adelaide")]
        [InlineData("AUS Central Standard Time", "au", "Australia/Darwin")]
        [InlineData("E. Australia Standard Time", "au", "Australia/Brisbane")]
        [InlineData("AUS Eastern Standard Time", "au", "Australia/Sydney")]
        [InlineData("Tasmania Standard Time", "au", "Australia/Hobart")]
        [InlineData("Romance Standard Time", "es", "Europe/Madrid")]
        [InlineData("Romance Standard Time", "Es", "Europe/Madrid")]
        [InlineData("Romance Standard Time", "eS", "Europe/Madrid")]
        [InlineData("GMT Standard Time", "gb", "Europe/London")]
        [InlineData("GMT Standard Time", "ie", "Europe/Dublin")]
        [InlineData("W. Europe Standard Time", "it", "Europe/Rome")]
        [InlineData("New Zealand Standard Time", "nz", "Pacific/Auckland")]
        public static void IdsConversionsWithRegionTest(string windowsId, string region, params string[] ianaIds)
        {
            Assert.True(TimeZoneInfo.TryConvertWindowsIdToIanaId(windowsId, region, out string ianaConvertedId));
            Assert.Contains(ianaConvertedId, ianaIds);
        }

        // We test the existence of a specific English time zone name to avoid failures on non-English platforms.
        [ConditionalFact(typeof(TimeZoneInfoTests), nameof(IsEnglishUILanguageAndRemoteExecutorSupported))]
        public static void TestNameWithInvariantCulture()
        {
            RemoteExecutor.Invoke(() =>
            {
                // We call ICU to get the names. When passing invariant culture name to ICU, it fail and we'll use the abbreviated names at that time.
                // We fixed this issue by avoid sending the invariant culture name to ICU and this test is confirming we work fine at that time.
                CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
                TimeZoneInfo.ClearCachedData();

                TimeZoneInfo pacific = TimeZoneInfo.FindSystemTimeZoneById(s_strPacific);

                Assert.True(pacific.StandardName.IndexOf("Pacific", StringComparison.OrdinalIgnoreCase) >= 0, $"'{pacific.StandardName}' is not the expected standard name for Pacific time zone");
                Assert.True(pacific.DaylightName.IndexOf("Pacific", StringComparison.OrdinalIgnoreCase) >= 0, $"'{pacific.DaylightName}' is not the expected daylight name for Pacific time zone");
                Assert.True(pacific.DisplayName.IndexOf("Pacific", StringComparison.OrdinalIgnoreCase) >= 0, $"'{pacific.DisplayName}' is not the expected display name for Pacific time zone");

            }).Dispose();
        }

        private static readonly CultureInfo[] s_CulturesForWindowsNlsDisplayNamesTest = WindowsUILanguageHelper.GetInstalledWin32CulturesWithUniqueLanguages();
        private static bool CanTestWindowsNlsDisplayNames => RemoteExecutor.IsSupported && s_CulturesForWindowsNlsDisplayNamesTest.Length > 1;

        [PlatformSpecific(TestPlatforms.Windows)]
        [ConditionalFact(typeof(TimeZoneInfoTests), nameof(CanTestWindowsNlsDisplayNames))]
        public static void TestWindowsNlsDisplayNames()
        {
            RemoteExecutor.Invoke(() =>
            {
                CultureInfo[] cultures = s_CulturesForWindowsNlsDisplayNamesTest;

                CultureInfo.CurrentUICulture = cultures[0];
                TimeZoneInfo.ClearCachedData();
                TimeZoneInfo tz1 = TimeZoneInfo.FindSystemTimeZoneById(s_strPacific);

                CultureInfo.CurrentUICulture = cultures[1];
                TimeZoneInfo.ClearCachedData();
                TimeZoneInfo tz2 = TimeZoneInfo.FindSystemTimeZoneById(s_strPacific);

                Assert.True(tz1.DisplayName != tz2.DisplayName, $"The display name '{tz1.DisplayName}' should be different between {cultures[0].Name} and {cultures[1].Name}.");
                Assert.True(tz1.StandardName != tz2.StandardName, $"The standard name '{tz1.StandardName}' should be different between {cultures[0].Name} and {cultures[1].Name}.");
                Assert.True(tz1.DaylightName != tz2.DaylightName, $"The daylight name '{tz1.DaylightName}' should be different between {cultures[0].Name} and {cultures[1].Name}.");
            }).Dispose();
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Browser)]
        public static void LocalTimeZoneIsInitializedFromHost()
        {
            // The JavaScript host sets TZ from Intl.DateTimeFormat().resolvedOptions().timeZone before the runtime starts.
            // Without it, TimeZoneInfo.Local is always UTC.
            string tz = Environment.GetEnvironmentVariable("TZ");
            Assert.False(string.IsNullOrEmpty(tz), "The JavaScript host did not set the TZ environment variable.");

            // The host can report an id that the embedded time zone database does not contain. The local time zone is then UTC.
            TimeZoneInfo expected = TimeZoneInfo.TryFindSystemTimeZoneById(tz, out TimeZoneInfo hostTimeZone) ? hostTimeZone : TimeZoneInfo.Utc;
            DateTime utcNow = DateTime.UtcNow;
            Assert.Equal(expected.GetUtcOffset(utcNow), TimeZoneInfo.Local.GetUtcOffset(utcNow));
        }

        [Theory]
        [PlatformSpecific(TestPlatforms.Browser)]
        [InlineData("America/Buenos_Aires", "America/Argentina/Buenos_Aires")]
        [InlineData("America/Catamarca", "America/Argentina/Catamarca")]
        [InlineData("America/Cordoba", "America/Argentina/Cordoba")]
        [InlineData("America/Jujuy", "America/Argentina/Jujuy")]
        [InlineData("America/Mendoza", "America/Argentina/Mendoza")]
        [InlineData("America/Indianapolis", "America/Indiana/Indianapolis")]
        public static void TestTimeZoneIdBackwardCompatibility(string oldId, string currentId)
        {
            TimeZoneInfo oldtz = TimeZoneInfo.FindSystemTimeZoneById(oldId);
            TimeZoneInfo currenttz = TimeZoneInfo.FindSystemTimeZoneById(currentId);

            Assert.Equal(oldtz.StandardName, currenttz.StandardName);
            Assert.Equal(oldtz.DaylightName, currenttz.DaylightName);
            // Note we cannot test the DisplayName, as it will contain the ID.
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotWasmThreadingSupported))]
        [PlatformSpecific(TestPlatforms.Browser)]
        [InlineData("America/Buenos_Aires")]
        [InlineData("America/Catamarca")]
        [InlineData("America/Cordoba")]
        [InlineData("America/Jujuy")]
        [InlineData("America/Mendoza")]
        [InlineData("America/Indianapolis")]
        public static void ChangeLocalTimeZone(string id)
        {
            string originalTZ = Environment.GetEnvironmentVariable("TZ");
            try
            {
                TimeZoneInfo.ClearCachedData();
                Environment.SetEnvironmentVariable("TZ", id);

                TimeZoneInfo localtz = TimeZoneInfo.Local;
                TimeZoneInfo tz = TimeZoneInfo.FindSystemTimeZoneById(id);

                Assert.Equal(tz.StandardName, localtz.StandardName);
                Assert.Equal(tz.DisplayName, localtz.DisplayName);
            }
            finally
            {
                TimeZoneInfo.ClearCachedData();
                Environment.SetEnvironmentVariable("TZ", originalTZ);
            }

            try
            {
                TimeZoneInfo.ClearCachedData();
                Environment.SetEnvironmentVariable("TZ", id);

                TimeZoneInfo localtz = TimeZoneInfo.Local;
                Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById(id, out TimeZoneInfo tz));

                Assert.Equal(tz.StandardName, localtz.StandardName);
                Assert.Equal(tz.DisplayName, localtz.DisplayName);
            }
            finally
            {
                TimeZoneInfo.ClearCachedData();
                Environment.SetEnvironmentVariable("TZ", originalTZ);
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotWasmThreadingSupported))]
        [PlatformSpecific(TestPlatforms.Browser)]
        [InlineData(false)]
        [InlineData(true)]
        public static void TimeZoneDirectoryEnvironmentVariableIsIgnored(bool trailingSeparator)
        {
            string originalTZ = Environment.GetEnvironmentVariable("TZ");
            string originalTZDIR = Environment.GetEnvironmentVariable("TZDIR");
            string directory = Path.Combine("/usr/share/zoneinfo", Path.GetRandomFileName());

            // Initialize TimeZoneInfo before changing TZDIR.
            _ = TimeZoneInfo.Utc;

            try
            {
                Directory.CreateDirectory(Path.Combine(directory, "Asia"));
                File.WriteAllBytes(Path.Combine(directory, "Asia", "Tokyo"), s_timeZoneFileContents);
                File.WriteAllBytes(Path.Combine(directory, "CustomZone"), s_timeZoneFileContents);
                File.WriteAllText(Path.Combine(directory, "zone.tab"), "ZZ\t+0000+00000\tCustomZone\n");

                Environment.SetEnvironmentVariable("TZDIR", trailingSeparator ? directory + "/" : directory);
                Environment.SetEnvironmentVariable("TZ", "Asia/Tokyo");
                TimeZoneInfo.ClearCachedData();

                Assert.Equal("Asia/Tokyo", TimeZoneInfo.Local.Id);
                Assert.Equal(TimeSpan.FromHours(9), TimeZoneInfo.Local.BaseUtcOffset);
                Assert.Equal(TimeSpan.FromHours(9), TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo").BaseUtcOffset);
                Assert.False(TimeZoneInfo.TryFindSystemTimeZoneById("CustomZone", out _));
                Assert.Contains(TimeZoneInfo.GetSystemTimeZones(), zone => zone.Id == "Asia/Tokyo");
                Assert.DoesNotContain(TimeZoneInfo.GetSystemTimeZones(), zone => zone.Id == "CustomZone");

                Environment.SetEnvironmentVariable("TZ", Path.Combine(directory, "CustomZone"));
                TimeZoneInfo.ClearCachedData();
                Assert.Equal(TimeZoneInfo.Utc, TimeZoneInfo.Local);
            }
            finally
            {
                Environment.SetEnvironmentVariable("TZ", originalTZ);
                Environment.SetEnvironmentVariable("TZDIR", originalTZDIR);
                TimeZoneInfo.ClearCachedData();
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Wasi)]
        public static void EmbeddedTimeZoneDatabaseIgnoresTimeZoneDirectoryChanges()
        {
            string originalTZDIR = Environment.GetEnvironmentVariable("TZDIR");
            Assert.True(string.IsNullOrEmpty(originalTZDIR));
            Assert.Equal(TimeSpan.FromHours(9), TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo").BaseUtcOffset);

            try
            {
                Environment.SetEnvironmentVariable("TZDIR", "tz");
                TimeZoneInfo.ClearCachedData();

                Assert.Equal(TimeSpan.FromHours(9), TimeZoneInfo.FindSystemTimeZoneById("Asia/Tokyo").BaseUtcOffset);
                Assert.Contains(TimeZoneInfo.GetSystemTimeZones(), zone => zone.Id == "Asia/Tokyo");
            }
            finally
            {
                Environment.SetEnvironmentVariable("TZDIR", originalTZDIR);
                TimeZoneInfo.ClearCachedData();
            }
        }

        [Fact]
        public static void FijiTimeZoneTest()
        {
            TimeZoneInfo fijiTZ = TimeZoneInfo.FindSystemTimeZoneById(s_strFiji); // "Fiji Standard Time" - "Pacific/Fiji"

            DateTime utcDT = new DateTime(2021, 1, 1, 14, 0, 0, DateTimeKind.Utc);
            Assert.Equal(TimeSpan.FromHours(13), fijiTZ.GetUtcOffset(utcDT));
            Assert.True(fijiTZ.IsDaylightSavingTime(utcDT));

            utcDT = new DateTime(2021, 1, 31, 10, 0, 0, DateTimeKind.Utc);
            Assert.Equal(TimeSpan.FromHours(12), fijiTZ.GetUtcOffset(utcDT));
            Assert.False(fijiTZ.IsDaylightSavingTime(utcDT));

            TimeZoneInfo.AdjustmentRule [] rules = fijiTZ.GetAdjustmentRules();

            // Some machines got some weird TZ data which not including all supported years' rules
            // Avoid the test failures in such case.
            if (rules.Length > 0 && rules[rules.Length - 1].DateStart.Year >= 2023)
            {
                utcDT = new DateTime(2022, 10, 1, 10, 0, 0, DateTimeKind.Utc);
                Assert.Equal(TimeSpan.FromHours(12), fijiTZ.GetUtcOffset(utcDT));
                Assert.False(fijiTZ.IsDaylightSavingTime(utcDT));

                utcDT = new DateTime(2022, 12, 31, 11, 0, 0, DateTimeKind.Utc);
                Assert.Equal(TimeSpan.FromHours(13), fijiTZ.GetUtcOffset(utcDT));
                Assert.True(fijiTZ.IsDaylightSavingTime(utcDT));

                utcDT = new DateTime(2023, 1, 1, 10, 0, 0, DateTimeKind.Utc);
                Assert.Equal(TimeSpan.FromHours(13), fijiTZ.GetUtcOffset(utcDT));
                Assert.True(fijiTZ.IsDaylightSavingTime(utcDT));

                utcDT = new DateTime(2023, 2, 1, 0, 0, 0, DateTimeKind.Utc);
                Assert.Equal(TimeSpan.FromHours(12), fijiTZ.GetUtcOffset(utcDT));
                Assert.False(fijiTZ.IsDaylightSavingTime(utcDT));
            }
        }

        [ConditionalFact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/117731", TestPlatforms.Android)]
        public static void NoBackwardTimeZones()
        {
            if (OperatingSystem.IsAndroid() && !OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                throw new SkipTestException("This test won't work on API level < 26");
            }

            // Clear cached data to always ensure predictable results
            TimeZoneInfo.ClearCachedData();
            if (SupportLegacyTimeZoneNames)
            {
                // Get legacy time zone "UCT" and ensure is not included in list returned by TimeZoneInfo.GetSystemTimeZones
                // to ensure no duplicates display names as we should have "UTC" in the list.
                TimeZoneInfo uct = TimeZoneInfo.FindSystemTimeZoneById("UCT");
            }

            ReadOnlyCollection<TimeZoneInfo> tzCollection = TimeZoneInfo.GetSystemTimeZones();
            Dictionary<String, List<String>> displayNameToIds = new Dictionary<String, List<String>>();

            foreach (TimeZoneInfo timezone in tzCollection)
            {
                if (!displayNameToIds.ContainsKey(timezone.DisplayName))
                {
                    displayNameToIds[timezone.DisplayName] = new List<String>();
                }
                displayNameToIds[timezone.DisplayName].Add(timezone.Id);
            }

            var duplicates = displayNameToIds.Where(kvp => kvp.Value.Count > 1).ToList();
            if (duplicates.Count > 0)
            {
                var duplicateInfo = string.Join(", ", duplicates.Select(kvp =>
                    $"'{kvp.Key}' -> [{string.Join(", ", kvp.Value)}]"));
                Assert.Fail($"Found {duplicates.Count} duplicate display name(s): {duplicateInfo}");
            }

            Assert.Equal(tzCollection.Count, displayNameToIds.Count);
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/90269", TestPlatforms.Android)]
        public static void TestGetSystemTimeZones()
        {
            TimeZoneInfo.ClearCachedData(); // Start clean
            ReadOnlyCollection<TimeZoneInfo> tzCollection1 = TimeZoneInfo.GetSystemTimeZones(skipSorting: true);
            ReadOnlyCollection<TimeZoneInfo> tzCollection2 = TimeZoneInfo.GetSystemTimeZones(skipSorting: false);
            Assert.Equal(tzCollection1.Count, tzCollection2.Count);
            foreach (TimeZoneInfo timezone in tzCollection1)
            {
                Assert.Contains(timezone, tzCollection2);
            }

            TimeZoneInfo.ClearCachedData(); // Start again as clean
            tzCollection1 = TimeZoneInfo.GetSystemTimeZones(skipSorting: false);
            tzCollection2 = TimeZoneInfo.GetSystemTimeZones(skipSorting: true);
            Assert.Equal(tzCollection1.Count, tzCollection2.Count);
            foreach (TimeZoneInfo timezone in tzCollection1)
            {
                Assert.Contains(timezone, tzCollection2);
            }

            TimeZoneInfo.ClearCachedData(); // Start clean
            if (SupportLegacyTimeZoneNames)
            {
                // Get legacy time zone "UCT" and ensure is not included in list returned by TimeZoneInfo.GetSystemTimeZones
                // to ensure no duplicates display names as we should have "UTC" in the list.
                TimeZoneInfo uct = TimeZoneInfo.FindSystemTimeZoneById("UCT");
            }

            ReadOnlyCollection<TimeZoneInfo> tzCollection3 = TimeZoneInfo.GetSystemTimeZones(skipSorting: true);
            ReadOnlyCollection<TimeZoneInfo> tzCollection4 = TimeZoneInfo.GetSystemTimeZones(skipSorting: false);
            Assert.Equal(tzCollection3.Count, tzCollection4.Count);
            Assert.Equal(tzCollection1.Count, tzCollection4.Count);
            foreach (TimeZoneInfo timezone in tzCollection3)
            {
                Assert.Contains(timezone, tzCollection4);
            }

            Assert.DoesNotContain(tzCollection4, t => t.Id == "UCT");
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Android | TestPlatforms.iOS | TestPlatforms.tvOS)]
        [Trait(XunitConstants.Category, "AdditionalTimezoneChecks")]
        public static void LocalTzIsNotUtc()
        {
            Assert.NotEqual(TimeZoneInfo.Utc.StandardName, TimeZoneInfo.Local.StandardName);
        }

        private static bool SupportICUAndRemoteExecution => PlatformDetection.IsIcuGlobalization && RemoteExecutor.IsSupported;

        [InlineData("Pacific Standard Time")]
        [InlineData("America/Los_Angeles")]
        [ConditionalTheory(typeof(TimeZoneInfoTests), nameof(SupportICUAndRemoteExecution))]
        public static void TestZoneNamesUsingAlternativeId(string zoneId)
        {
            RemoteExecutor.Invoke(id =>
            {
                TimeZoneInfo tzi = TimeZoneInfo.FindSystemTimeZoneById(id);
                Assert.False(string.IsNullOrEmpty(tzi.StandardName), $"StandardName for '{id}' is null or empty.");
                Assert.False(string.IsNullOrEmpty(tzi.DaylightName), $"DaylightName for '{id}' is null or empty.");
                Assert.False(string.IsNullOrEmpty(tzi.DisplayName), $"DisplayName for '{id}' is null or empty.");
            }, zoneId).Dispose();
        }

        [InlineData("Eastern Standard Time", "America/New_York")]
        [InlineData("Central Standard Time", "America/Chicago")]
        [InlineData("Mountain Standard Time", "America/Denver")]
        [InlineData("Pacific Standard Time", "America/Los_Angeles")]
        [ConditionalTheory(typeof(TimeZoneInfoTests), nameof(SupportICUAndRemoteExecution))]
        public static void TestTimeZoneNames(string windowsId, string ianaId)
        {
            RemoteExecutor.Invoke(static (wId, iId) =>
            {
                TimeZoneInfo info1, info2;
                if (PlatformDetection.IsWindows)
                {
                    info1 = TimeZoneInfo.FindSystemTimeZoneById(iId);
                    info2 = TimeZoneInfo.FindSystemTimeZoneById(wId);
                }
                else
                {
                    info1 = TimeZoneInfo.FindSystemTimeZoneById(wId);
                    info2 = TimeZoneInfo.FindSystemTimeZoneById(iId);
                }

                Assert.Equal(info1.StandardName, info2.StandardName);
                Assert.Equal(info1.DaylightName, info2.DaylightName);
                Assert.Equal(info1.DisplayName, info2.DisplayName);
            }, windowsId, ianaId).Dispose();
        }

        public static TheoryData<DateTime, string, bool> InvalidTimeTestData => new()
        {
            // Paraguay DST start (invalid time)
            { new DateTime(2024, 10, 6, 0, 0, 0), "America/Asuncion", true },
            // Berlin DST start (invalid time)
            { new DateTime(2025, 3, 30, 2, 30, 0), "Europe/Berlin", true },
            // Lisbon DST start (invalid time)
            { new DateTime(2025, 3, 30, 1, 30, 0), "Europe/Lisbon", true },
            // London DST start (invalid time)
            { new DateTime(2025, 3, 30, 1, 30, 0), "Europe/London", true },
            // Valid time after DST transition in Paraguay
            { new DateTime(2024, 10, 6, 1, 0, 0), "America/Asuncion", false },
            // Valid time in Berlin
            { new DateTime(2025, 4, 19, 15, 0, 0), "Europe/Berlin", false },
            // should not be invalid, but BCL DateTimeZone detects it to be invalid
            { new DateTime(1995, 3, 26, 3, 0, 0), "Europe/Lisbon", false },
            // Kiritimati skipped the whole day of Dec 31st in 1994 due to an offset change
            { new DateTime(1994, 12, 31, 0, 0, 0), "Pacific/Kiritimati", true },
            { new DateTime(1994, 12, 31, 12, 0, 0), "Pacific/Kiritimati", true },
            { new DateTime(1994, 12, 31, 12, 23, 59), "Pacific/Kiritimati", true },
            // Moscow switched to UTC+4 in 2011
            { new DateTime(2011, 3, 27, 2, 0, 0), "Europe/Moscow", true },
        };

        [Theory]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        [MemberData(nameof(InvalidTimeTestData))]
        public static void IsInvalidTimeTestOnLinux(DateTime testTime, string timeZoneId, bool expectedIsInvalid)
        {
            TimeZoneInfo timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            Assert.Equal(expectedIsInvalid, timeZone.IsInvalidTime(testTime));
        }

        public static TheoryData<string, DateTime, DateTime> InvalidLocalTimeToUniversalTimeData => new()
        {
            // Spring-forward gap (invalid local times); expected UTC subtracts the standard offset.
            // Each row lists the time zone, the invalid local wall-clock time, and the expected UTC result.

            // UTC+1 standard offset.
            { "Europe/Berlin", new DateTime(2026, 3, 29, 2, 30, 0), new DateTime(2026, 3, 29, 1, 30, 0) },
            // UTC+0 standard offset.
            { "Europe/Lisbon", new DateTime(2026, 3, 29, 1, 30, 0), new DateTime(2026, 3, 29, 1, 30, 0) },
            { "Europe/London", new DateTime(2026, 3, 29, 1, 30, 0), new DateTime(2026, 3, 29, 1, 30, 0) },
            // Negative (behind UTC) standard offset: EST is UTC-5, so UTC is ahead of the local wall clock.
            { "America/New_York", new DateTime(2026, 3, 8, 2, 30, 0), new DateTime(2026, 3, 8, 7, 30, 0) },
        };

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        [MemberData(nameof(InvalidLocalTimeToUniversalTimeData))]
        public static void ToUniversalTime_InvalidLocalTime_SubtractsStandardOffset(string timeZoneId, DateTime wallClock, DateTime expectedUtcWallClock)
        {
            // Regression test for https://github.com/dotnet/runtime/issues/134846.
            // For a Local DateTime in the spring-forward gap (an invalid time), ToUniversalTime()
            // must subtract the standard UTC offset. The expected result is asserted against an
            // independent literal value and cross-checked with GetUtcOffset and DateTimeOffset.
            RemoteExecutor.Invoke(static (id, ticks, expectedTicks) =>
            {
                Environment.SetEnvironmentVariable("TZ", id);
                TimeZoneInfo.ClearCachedData();

                TimeZoneInfo local = TimeZoneInfo.Local;
                DateTime invalidLocal = DateTime.SpecifyKind(new DateTime(long.Parse(ticks)), DateTimeKind.Local);
                DateTime expectedUtc = new DateTime(long.Parse(expectedTicks), DateTimeKind.Utc);
                Assert.True(local.IsInvalidTime(invalidLocal), $"Expected an invalid time for '{id}'.");

                Assert.Equal(expectedUtc, invalidLocal.ToUniversalTime());
                Assert.Equal(expectedUtc, new DateTimeOffset(invalidLocal).UtcDateTime);

                // The subtracted offset must match the standard (non-daylight) offset reported for this time.
                TimeSpan offset = local.GetUtcOffset(invalidLocal);
                Assert.Equal(expectedUtc, new DateTime(invalidLocal.Ticks - offset.Ticks, DateTimeKind.Utc));
            }, timeZoneId, wallClock.Ticks.ToString(), expectedUtcWallClock.Ticks.ToString()).Dispose();
        }

        public static TheoryData<DateTime, string, bool> AmbiguousTimeTestData => new()
        {
            // DST end in Berlin (ambiguous)
            { new DateTime(2023, 10, 29, 2, 30, 0), "Europe/Berlin", true },
            // DST end in London (ambiguous)
            { new DateTime(2023, 10, 29, 1, 30, 0), "Europe/London", true },
            // DST end in Lisbon (ambiguous)
            { new DateTime(2023, 10, 29, 1, 30, 0), "Europe/Lisbon", true },
            // DST end in Lisbon (not ambiguous due to time zone switch at the same time)
            { new DateTime(1992, 9, 27, 1, 30, 0), "Europe/Lisbon", false },
            // After DST transition in Berlin (not ambiguous)
            { new DateTime(2023, 10, 29, 3, 0, 0), "Europe/Berlin", false },
            // DST end in New York (ambiguous)
            { new DateTime(2023, 11, 5, 1, 30, 0), "America/New_York", true },
            // Normal DST time in Berlin (not ambiguous)
            { new DateTime(2023, 7, 15, 12, 0, 0), "Europe/Berlin", false },
            // Moscow switched to UTC+3 in 2014
            { new DateTime(2014, 10, 26, 1, 0, 0), "Europe/Moscow", true },
        };

        [Theory]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        [MemberData(nameof(AmbiguousTimeTestData))]
        public static void IsAmbiguousTimeTestOnLinux(DateTime testTime, string timeZoneId, bool expectedIsAmbiguous)
        {
            TimeZoneInfo timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            Assert.Equal(expectedIsAmbiguous, timeZone.IsAmbiguousTime(testTime));
        }

        private static bool IsEnglishUILanguage => CultureInfo.CurrentUICulture.Name.Length == 0 || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en";

        private static bool IsEnglishUILanguageAndRemoteExecutorSupported => IsEnglishUILanguage && RemoteExecutor.IsSupported;
        /// <summary>
        /// Gets the offset for the time zone for early times (close to DateTime.MinValue).
        /// </summary>
        /// <remarks>
        /// Windows uses the current daylight savings rules for early times.
        ///
        /// Other Unix distros use V2 tzfiles, which use local mean time (LMT), which is based on the solar time.
        /// The Pacific Standard Time LMT is UTC-07:53.  For Sydney, LMT is UTC+10:04.
        /// </remarks>
        private static TimeSpan GetEarlyTimesOffset(string timeZoneId)
        {
            if (timeZoneId == s_strPacific)
            {
                if (s_isWindows)
                {
                    return TimeSpan.FromHours(-8);
                }
                else
                {
                    return new TimeSpan(7, 53, 0).Negate();
                }
            }
            else if (timeZoneId == s_strSydney)
            {
                if (s_isWindows)
                {
                    return TimeSpan.FromHours(11);
                }
                else
                {
                    return new TimeSpan(10, 4, 0);
                }
            }
            else
            {
                throw new NotSupportedException(string.Format("The timeZoneId '{0}' is not supported by GetEarlyTimesOffset.", timeZoneId));
            }
        }

        private static TimeZoneInfo TryGetSystemTimeZone(string id)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
                return null;
            }
        }


        //  This helper class is used to retrieve information about installed OS languages from Windows.
        //  Its methods returns empty when run on non-Windows platforms.
        private static class WindowsUILanguageHelper
        {
            public static CultureInfo[] GetInstalledWin32CulturesWithUniqueLanguages() =>
                GetInstalledWin32Cultures()
                    .GroupBy(c => c.TwoLetterISOLanguageName)
                    .Select(g => g.First())
                    .ToArray();

            public static unsafe CultureInfo[] GetInstalledWin32Cultures()
            {
                if (!OperatingSystem.IsWindows())
                {
                    return new CultureInfo[0];
                }

                var list = new List<CultureInfo>();

#if !TARGET_BROWSER
                GCHandle handle = GCHandle.Alloc(list);
                try
                {
                    EnumUILanguages(
                        &EnumUiLanguagesCallback,
                        MUI_ALL_INSTALLED_LANGUAGES | MUI_LANGUAGE_NAME,
                        GCHandle.ToIntPtr(handle));
                }
                finally
                {
                    handle.Free();
                }
#endif

                return list.ToArray();
            }

#if !TARGET_BROWSER
            [UnmanagedCallersOnly]
            private static unsafe int EnumUiLanguagesCallback(char* lpUiLanguageString, IntPtr lParam)
            {
                // native string is null terminated
                var cultureName = new string(lpUiLanguageString);

                string tzResourceFilePath = Path.Join(Environment.SystemDirectory, cultureName, "tzres.dll.mui");
                if (!File.Exists(tzResourceFilePath))
                {
                    // If Windows installed a UI language but did not include the time zone resources DLL for that language,
                    // then skip this language as .NET will not be able to get the localized resources for that language.
                    return 1;
                }

                try
                {
                    var handle = GCHandle.FromIntPtr(lParam);
                    var list = (List<CultureInfo>)handle.Target;
                    list!.Add(CultureInfo.GetCultureInfo(cultureName));
                    return 1;
                }
                catch
                {
                    return 0;
                }
            }

            private const uint MUI_LANGUAGE_NAME = 0x8;
            private const uint MUI_ALL_INSTALLED_LANGUAGES = 0x20;

            [DllImport("Kernel32.dll", CharSet = CharSet.Auto)]
            private static extern unsafe bool EnumUILanguages(delegate* unmanaged<char*, IntPtr, int> lpUILanguageEnumProc, uint dwFlags, IntPtr lParam);
#endif
        }
    }
}
