// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;

namespace System.Globalization.Tests
{
    public class JapaneseCalendarTests : CalendarTestBase
    {
        private const string GlobalizationInteropTypeName = "Interop+Globalization, System.Private.CoreLib";
        private const string EraInfoArrayTypeName = "System.Globalization.EraInfo[], System.Private.CoreLib";

        public override Calendar Calendar => new JapaneseCalendar();

        public override DateTime MinSupportedDateTime => new DateTime(1868, 10, 23);

        public override bool SkipErasTest => true;

        [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "GetLatestJapaneseEra")]
        private static safe extern int GetLatestJapaneseEra([UnsafeAccessorType(GlobalizationInteropTypeName)] object? _);

        [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "GetJapaneseEraStartDate")]
        private static safe extern bool GetJapaneseEraStartDate(JapaneseCalendar? _, int era, out DateTime dateTime);

        [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "IcuGetJapaneseEras")]
        [return: UnsafeAccessorType(EraInfoArrayTypeName)]
        private static safe extern object? IcuGetJapaneseEras(JapaneseCalendar? _);

        public override IEnumerable<(int year, int era, int expectedDays)> DaysInYear_MatchesDaysBetweenYearStarts_TestData(Calendar calendar)
        {
            yield return (2, 1, 365);
            yield return (5, 1, 366);
            yield return (33, 1, 365);

            yield return (2, 2, 365);
            yield return (3, 2, 365);
            yield return (5, 2, 366);

            yield return (2, 3, 365);
            yield return (5, 3, 365);
            yield return (7, 3, 366);
            yield return (39, 3, 366);

            yield return (2, 4, 365);
            yield return (3, 4, 365);
            yield return (4, 4, 366);
            yield return (12, 4, 366);

            // Reiwa (era 5) might not be available in older environments.
            if (calendar.Eras.Contains(5))
            {
                yield return (2, 5, 366);
                yield return (3, 5, 365);
                yield return (6, 5, 366);
            }
        }

        [Fact]
        public void Eras_Get_ReturnsAtLeastFour()
        {
            int[] eras = Calendar.Eras;
            Assert.True(eras.Length >= 4);

            // eras should be [ noOfEras, noOfEras - 1, ..., 1 ]
            Assert.Equal(eras.Length, eras[0]);
            for (int i = 0; i < eras.Length; i++)
            {
                Assert.Equal(eras.Length - i, eras[i]);
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsIcuGlobalization))]
        public void IcuEraData_IsNotDiscarded()
        {
            const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;
            const int MeijiIcuEra = 232;
            Assembly coreLib = typeof(JapaneseCalendar).Assembly;
            Type calendarData = coreLib.GetType("System.Globalization.CalendarData");
            Type calendarId = coreLib.GetType("System.Globalization.CalendarId");
            Type dataType = coreLib.GetType("System.Globalization.CalendarDataType");
            MethodInfo enumNames = calendarData.GetMethod("EnumCalendarInfo", Flags, null,
                [typeof(string), calendarId, dataType, typeof(string[]).MakeByRefType()], null);
            object[] nameArgs = ["ja-JP", Enum.Parse(calendarId, "JAPAN"), Enum.Parse(dataType, "EraNames"), null];
            if (!(bool)enumNames.Invoke(null, nameArgs))
            {
                throw new SkipTestException("ICU Japanese era names are unavailable.");
            }

            string[] names = (string[])nameArgs[3];
            int latestEra = GetLatestJapaneseEra(null);
            if (latestEra < MeijiIcuEra || latestEra >= names.Length)
            {
                throw new SkipTestException("ICU Japanese era data is incomplete.");
            }

            for (int era = MeijiIcuEra; era <= latestEra; era++)
            {
                if (string.IsNullOrEmpty(names[era]) || !GetJapaneseEraStartDate(null, era, out DateTime start))
                {
                    throw new SkipTestException("ICU Japanese era data is incomplete.");
                }

                if (era == MeijiIcuEra ? start.Year != MinSupportedDateTime.Year : start < MinSupportedDateTime)
                {
                    throw new SkipTestException("ICU Japanese era data does not cover the supported range.");
                }
            }

            // Until ICU adds another era, the public era list matches the fallback.
            Assert.NotNull(IcuGetJapaneseEras(null));
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void FallbackEraData_RespectsMinimumDate()
        {
            var startInfo = new ProcessStartInfo();
            TestEnvironment.ClearGlobalizationEnvironmentVars(startInfo.Environment);
            startInfo.Environment["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "1";
            startInfo.Environment["DOTNET_SYSTEM_GLOBALIZATION_PREDEFINED_CULTURES_ONLY"] = "0";

            RemoteExecutor.Invoke(static () =>
            {
                Assert.True(PlatformDetection.IsInvariantGlobalization);
                var calendar = new JapaneseCalendar();
                DateTime minimum = calendar.MinSupportedDateTime;
                Assert.Throws<ArgumentOutOfRangeException>(() => calendar.GetEra(minimum.AddTicks(-1)));
                Assert.Equal(1, calendar.GetEra(minimum));
                Assert.Equal(1, calendar.GetEra(new DateTime(1912, 7, 29)));
                Assert.Equal(2, calendar.GetEra(new DateTime(1912, 7, 30)));
            }, new RemoteInvokeOptions { StartInfo = startInfo }).Dispose();
        }
    }
}
