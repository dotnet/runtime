// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using Xunit;

namespace System.Globalization.Tests
{
    public class JapaneseCalendarTests : CalendarTestBase
    {
        public override Calendar Calendar => new JapaneseCalendar();

        public override DateTime MinSupportedDateTime => new DateTime(1868, 10, 23);

        public override bool SkipErasTest => true;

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
    }
}
