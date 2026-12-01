// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.Globalization.Tests
{
    public class KoreanLunisolarCalendarTests : EastAsianLunisolarCalendarTestBase
    {
        public override Calendar Calendar => new KoreanLunisolarCalendar();

        public override DateTime MinSupportedDateTime => new DateTime(0918, 02, 19);

        public override DateTime MaxSupportedDateTime => new DateTime(2051, 02, 10, 23, 59, 59).AddTicks(9999999);

        [Fact]
        public void CorrectedMonths()
        {
            // 951
            Assert.Equal(30, Calendar.GetDaysInMonth(951, 6));
            Assert.Equal(new DateOnly(951, 7, 12), new DateOnly(951, 6, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(951, 7));
            Assert.Equal(new DateOnly(951, 8, 11), new DateOnly(951, 7, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(951, 11));
            Assert.Equal(new DateOnly(951, 12, 7), new DateOnly(951, 11, 1, Calendar));

            // 952
            Assert.Equal(29, Calendar.GetDaysInMonth(952, 1));
            Assert.Equal(new DateOnly(952, 2, 4), new DateOnly(952, 1, 1, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(952, 2));
            Assert.Equal(new DateOnly(952, 3, 4), new DateOnly(952, 2, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(952, 3));
            Assert.Equal(new DateOnly(952, 4, 3), new DateOnly(952, 3, 1, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(952, 4));
            Assert.Equal(new DateOnly(952, 5, 2), new DateOnly(952, 4, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(952, 5));
            Assert.Equal(new DateOnly(952, 6, 1), new DateOnly(952, 5, 1, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(952, 6));
            Assert.Equal(new DateOnly(952, 6, 30), new DateOnly(952, 6, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(952, 7));
            Assert.Equal(new DateOnly(952, 7, 30), new DateOnly(952, 7, 1, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(952, 8));
            Assert.Equal(new DateOnly(952, 8, 28), new DateOnly(952, 8, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(952, 10));
            Assert.Equal(new DateOnly(952, 10, 27), new DateOnly(952, 10, 1, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(952, 11));
            Assert.Equal(new DateOnly(952, 11, 25), new DateOnly(952, 11, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(952, 12));
            Assert.Equal(new DateOnly(952, 12, 25), new DateOnly(952, 12, 1, Calendar));

            // 1000
            Assert.Equal(30, Calendar.GetDaysInMonth(1000, 1));
            Assert.Equal(new DateOnly(1000, 2, 13), new DateOnly(1000, 1, 1, Calendar));

            // 1100
            Assert.Equal(30, Calendar.GetDaysInMonth(1100, 1));
            Assert.Equal(new DateOnly(1100, 2, 18), new DateOnly(1100, 1, 1, Calendar));

            // 1187
            Assert.Equal(30, Calendar.GetDaysInMonth(1187, 7));
            Assert.Equal(new DateOnly(1187, 8, 13), new DateOnly(1187, 7, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(1187, 9));
            Assert.Equal(new DateOnly(1187, 10, 11), new DateOnly(1187, 9, 1, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(1187, 10));
            Assert.Equal(new DateOnly(1187, 11, 9), new DateOnly(1187, 10, 1, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(1187, 11));
            Assert.Equal(new DateOnly(1187, 12, 9), new DateOnly(1187, 11, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(1187, 12));
            Assert.Equal(new DateOnly(1188, 1, 8), new DateOnly(1187, 12, 1, Calendar));

            // 1188
            Assert.Equal(30, Calendar.GetDaysInMonth(1188, 1));
            Assert.Equal(new DateOnly(1188, 2, 6), new DateOnly(1188, 1, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(1188, 4));
            Assert.Equal(new DateOnly(1188, 5, 6), new DateOnly(1188, 4, 1, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(1188, 5));
            Assert.Equal(new DateOnly(1188, 6, 4), new DateOnly(1188, 5, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(1188, 6));
            Assert.Equal(new DateOnly(1188, 7, 4), new DateOnly(1188, 6, 1, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(1188, 8));
            Assert.Equal(new DateOnly(1188, 8, 31), new DateOnly(1188, 8, 1, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(1188, 9));
            Assert.Equal(new DateOnly(1188, 9, 30), new DateOnly(1188, 9, 1, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(1188, 11));
            Assert.Equal(new DateOnly(1188, 11, 27), new DateOnly(1188, 11, 1, Calendar));

            // 1300
            Assert.Equal(30, Calendar.GetDaysInMonth(1300, 2));
            Assert.Equal(new DateOnly(1300, 2, 28), new DateOnly(1300, 2, 1, Calendar));
        }
    }
}
