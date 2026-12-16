// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using Xunit;

namespace System.Globalization.Tests
{
    public class JapaneseLunisolarTests : EastAsianLunisolarCalendarTestBase
    {
        public override Calendar Calendar => new JapaneseLunisolarCalendar();

        public override DateTime MinSupportedDateTime => new DateTime(1960, 01, 28);

        public override DateTime MaxSupportedDateTime => new DateTime(2050, 01, 22, 23, 59, 59).AddTicks(9999999);

        public override bool SkipErasTest => true;

        public override IEnumerable<(int year, int era, int expectedDays)> DaysInYear_MatchesDaysBetweenYearStarts_TestData(Calendar calendar)
        {
            yield return (35, 3, 384);
            yield return (60, 3, 354);
            yield return (36, 3, 355);
            yield return (38, 3, 384);
            yield return (41, 3, 383);
            yield return (50, 3, 354);
            yield return (59, 3, 384);

            yield return (2, 4, 384);
            yield return (5, 4, 383);
            yield return (12, 4, 354);
            yield return (16, 4, 384);
            yield return (30, 4, 354);

            // Reiwa (era 5) might not be available in older environments.
            if (calendar.Eras.Contains(5))
            {
                yield return (2, 5, 384);
                yield return (3, 5, 354);
                yield return (4, 5, 355);
                yield return (5, 5, 384);
            }
        }

        [Fact]
        public void Eras_Get_ReturnsAtLeastTwo()
        {
            int[] eras = Calendar.Eras;
            Assert.True(eras.Length >= 2);
        }
    }
}
