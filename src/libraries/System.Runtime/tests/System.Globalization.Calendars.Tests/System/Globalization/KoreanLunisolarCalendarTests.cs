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
            Calendar calendar = Calendar;

            // 951
            AssertLeapMonth(951, 0, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(951, 6));
            Assert.Equal(29, calendar.GetDaysInMonth(951, 7));
            Assert.Equal(29, calendar.GetDaysInMonth(951, 11));
            AssertDateConversion(new DateTime(951, 7, 12), 951, 6, 1, calendar);
            AssertDateConversion(new DateTime(951, 8, 11), 951, 7, 1, calendar);
            AssertDateConversion(new DateTime(951, 12, 6), 951, 10, 30, calendar);
            AssertDateConversion(new DateTime(951, 12, 7), 951, 11, 1, calendar);
            AssertDateConversion(new DateTime(952, 1, 4), 951, 11, 29, calendar);
            AssertDateConversion(new DateTime(952, 1, 5), 951, 12, 1, calendar);
            AssertDateConversion(new DateTime(952, 2, 3), 951, 12, 30, calendar);

            // 952
            AssertLeapMonth(952, 0, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(952, 1));
            Assert.Equal(30, calendar.GetDaysInMonth(952, 2));
            Assert.Equal(29, calendar.GetDaysInMonth(952, 3));
            Assert.Equal(30, calendar.GetDaysInMonth(952, 4));
            Assert.Equal(29, calendar.GetDaysInMonth(952, 5));
            Assert.Equal(30, calendar.GetDaysInMonth(952, 6));
            Assert.Equal(29, calendar.GetDaysInMonth(952, 7));
            Assert.Equal(30, calendar.GetDaysInMonth(952, 8));
            Assert.Equal(29, calendar.GetDaysInMonth(952, 10));
            Assert.Equal(30, calendar.GetDaysInMonth(952, 11));
            Assert.Equal(29, calendar.GetDaysInMonth(952, 12));
            AssertDateConversion(new DateTime(952, 2, 4), 952, 1, 1, calendar);
            AssertDateConversion(new DateTime(952, 3, 3), 952, 1, 29, calendar);
            AssertDateConversion(new DateTime(952, 3, 4), 952, 2, 1, calendar);
            AssertDateConversion(new DateTime(952, 4, 3), 952, 3, 1, calendar);
            AssertDateConversion(new DateTime(952, 5, 2), 952, 4, 1, calendar);
            AssertDateConversion(new DateTime(952, 6, 1), 952, 5, 1, calendar);
            AssertDateConversion(new DateTime(952, 6, 30), 952, 6, 1, calendar);
            AssertDateConversion(new DateTime(952, 7, 30), 952, 7, 1, calendar);
            AssertDateConversion(new DateTime(952, 8, 28), 952, 8, 1, calendar);
            AssertDateConversion(new DateTime(952, 9, 26), 952, 8, 30, calendar);
            AssertDateConversion(new DateTime(952, 9, 27), 952, 9, 1, calendar);
            AssertDateConversion(new DateTime(952, 10, 26), 952, 9, 30, calendar);
            AssertDateConversion(new DateTime(952, 10, 27), 952, 10, 1, calendar);
            AssertDateConversion(new DateTime(952, 11, 25), 952, 11, 1, calendar);
            AssertDateConversion(new DateTime(952, 12, 24), 952, 11, 30, calendar);
            AssertDateConversion(new DateTime(952, 12, 25), 952, 12, 1, calendar);
            AssertDateConversion(new DateTime(953, 1, 22), 952, 12, 29, calendar);

            // 953
            AssertLeapMonth(953, 2, calendar);
            AssertDateConversion(new DateTime(953, 1, 23), 953, 1, 1, calendar);
            AssertDateConversion(new DateTime(953, 2, 21), 953, 1, 30, calendar);
            AssertDateConversion(new DateTime(953, 2, 22), 953, 2, 1, calendar);
            AssertDateConversion(new DateTime(953, 3, 22), 953, 2, 29, calendar);
            AssertDateConversion(new DateTime(953, 3, 23), 953, 3, 1, calendar);
            AssertDateConversion(new DateTime(954, 1, 12), 953, 12, 30, calendar);
            AssertDateConversion(new DateTime(954, 1, 13), 953, 13, 1, calendar);
            AssertDateConversion(new DateTime(954, 2, 10), 953, 13, 29, calendar);

            // 1000
            AssertLeapMonth(1000, 0, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(1000, 1));
            AssertDateConversion(new DateTime(1000, 2, 13), 1000, 1, 1, calendar);

            // 1100
            AssertLeapMonth(1100, 0, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(1100, 1));
            AssertDateConversion(new DateTime(1100, 2, 18), 1100, 1, 1, calendar);

            // 1129
            AssertLeapMonth(1129, 9, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1129, 9));
            Assert.Equal(30, calendar.GetDaysInMonth(1129, 10));
            Assert.Equal(29, calendar.GetDaysInMonth(1129, 13));
            AssertDateConversion(new DateTime(1129, 10, 22), 1129, 10, 1, calendar);
            AssertDateConversion(new DateTime(1129, 11, 20), 1129, 10, 30, calendar);
            AssertDateConversion(new DateTime(1130, 1, 19), 1129, 13, 1, calendar);
            AssertDateConversion(new DateTime(1130, 2, 16), 1129, 13, 29, calendar);

            // 1187
            AssertLeapMonth(1187, 0, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(1187, 7));
            Assert.Equal(29, calendar.GetDaysInMonth(1187, 9));
            Assert.Equal(30, calendar.GetDaysInMonth(1187, 10));
            Assert.Equal(30, calendar.GetDaysInMonth(1187, 11));
            Assert.Equal(29, calendar.GetDaysInMonth(1187, 12));
            AssertDateConversion(new DateTime(1187, 8, 13), 1187, 7, 1, calendar);
            AssertDateConversion(new DateTime(1187, 10, 11), 1187, 9, 1, calendar);
            AssertDateConversion(new DateTime(1187, 11, 9), 1187, 10, 1, calendar);
            AssertDateConversion(new DateTime(1187, 12, 8), 1187, 10, 30, calendar);
            AssertDateConversion(new DateTime(1187, 12, 9), 1187, 11, 1, calendar);
            AssertDateConversion(new DateTime(1188, 1, 7), 1187, 11, 30, calendar);
            AssertDateConversion(new DateTime(1188, 1, 8), 1187, 12, 1, calendar);
            AssertDateConversion(new DateTime(1188, 2, 5), 1187, 12, 29, calendar);

            // 1188
            AssertLeapMonth(1188, 0, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(1188, 1));
            Assert.Equal(29, calendar.GetDaysInMonth(1188, 4));
            Assert.Equal(30, calendar.GetDaysInMonth(1188, 5));
            Assert.Equal(29, calendar.GetDaysInMonth(1188, 6));
            Assert.Equal(30, calendar.GetDaysInMonth(1188, 8));
            Assert.Equal(29, calendar.GetDaysInMonth(1188, 9));
            Assert.Equal(30, calendar.GetDaysInMonth(1188, 11));
            AssertDateConversion(new DateTime(1188, 2, 6), 1188, 1, 1, calendar);
            AssertDateConversion(new DateTime(1188, 4, 5), 1188, 2, 30, calendar);
            AssertDateConversion(new DateTime(1188, 4, 6), 1188, 3, 1, calendar);
            AssertDateConversion(new DateTime(1188, 5, 5), 1188, 3, 30, calendar);
            AssertDateConversion(new DateTime(1188, 5, 6), 1188, 4, 1, calendar);
            AssertDateConversion(new DateTime(1188, 6, 4), 1188, 5, 1, calendar);
            AssertDateConversion(new DateTime(1188, 7, 4), 1188, 6, 1, calendar);
            AssertDateConversion(new DateTime(1188, 8, 31), 1188, 8, 1, calendar);
            AssertDateConversion(new DateTime(1188, 9, 30), 1188, 9, 1, calendar);
            AssertDateConversion(new DateTime(1188, 11, 27), 1188, 11, 1, calendar);
            AssertDateConversion(new DateTime(1188, 12, 26), 1188, 11, 30, calendar);
            AssertDateConversion(new DateTime(1188, 12, 27), 1188, 12, 1, calendar);
            AssertDateConversion(new DateTime(1189, 1, 25), 1188, 12, 30, calendar);

            // 1189
            AssertLeapMonth(1189, 6, calendar);
            AssertDateConversion(new DateTime(1189, 1, 26), 1189, 1, 1, calendar);
            AssertDateConversion(new DateTime(1189, 2, 23), 1189, 1, 29, calendar);
            AssertDateConversion(new DateTime(1189, 2, 24), 1189, 2, 1, calendar);
            AssertDateConversion(new DateTime(1189, 6, 22), 1189, 5, 30, calendar);
            AssertDateConversion(new DateTime(1189, 6, 23), 1189, 6, 1, calendar);
            AssertDateConversion(new DateTime(1189, 7, 21), 1189, 6, 29, calendar);
            AssertDateConversion(new DateTime(1189, 7, 22), 1189, 7, 1, calendar);
            AssertDateConversion(new DateTime(1190, 1, 14), 1189, 12, 29, calendar);
            AssertDateConversion(new DateTime(1190, 1, 15), 1189, 13, 1, calendar);
            AssertDateConversion(new DateTime(1190, 2, 13), 1189, 13, 30, calendar);

            // 1270
            AssertLeapMonth(1270, 12, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1270, 10));
            Assert.Equal(30, calendar.GetDaysInMonth(1270, 11));
            Assert.Equal(29, calendar.GetDaysInMonth(1270, 13));
            AssertDateConversion(new DateTime(1270, 11, 22), 1270, 11, 1, calendar);
            AssertDateConversion(new DateTime(1270, 12, 21), 1270, 11, 30, calendar);
            AssertDateConversion(new DateTime(1271, 1, 20), 1270, 13, 1, calendar);
            AssertDateConversion(new DateTime(1271, 2, 17), 1270, 13, 29, calendar);

            // 1300
            AssertLeapMonth(1300, 9, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(1300, 2));
            AssertDateConversion(new DateTime(1300, 2, 28), 1300, 2, 1, calendar);

            // 1397
            AssertLeapMonth(1397, 0, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1397, 2));
            Assert.Equal(30, calendar.GetDaysInMonth(1397, 3));
            AssertDateConversion(new DateTime(1397, 4, 6), 1397, 3, 1, calendar);
            AssertDateConversion(new DateTime(1397, 5, 5), 1397, 3, 30, calendar);

            // 1399
            AssertLeapMonth(1399, 0, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(1399, 4));
            Assert.Equal(29, calendar.GetDaysInMonth(1399, 5));
            AssertDateConversion(new DateTime(1399, 6, 12), 1399, 4, 30, calendar);
            AssertDateConversion(new DateTime(1399, 7, 11), 1399, 5, 29, calendar);

            // 1430
            AssertLeapMonth(1430, 13, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(1430, 3));
            Assert.Equal(29, calendar.GetDaysInMonth(1430, 4));
            Assert.Equal(29, calendar.GetDaysInMonth(1430, 13));
            AssertDateConversion(new DateTime(1430, 5, 1), 1430, 3, 30, calendar);
            AssertDateConversion(new DateTime(1430, 5, 30), 1430, 4, 29, calendar);
            AssertDateConversion(new DateTime(1431, 1, 23), 1430, 13, 1, calendar);
            AssertDateConversion(new DateTime(1431, 2, 20), 1430, 13, 29, calendar);

            // 1440
            AssertLeapMonth(1440, 0, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1440, 11));
            Assert.Equal(30, calendar.GetDaysInMonth(1440, 12));
            AssertDateConversion(new DateTime(1441, 1, 2), 1440, 12, 1, calendar);
            AssertDateConversion(new DateTime(1441, 1, 31), 1440, 12, 30, calendar);

            // 1444
            AssertLeapMonth(1444, 8, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1444, 12));
            Assert.Equal(30, calendar.GetDaysInMonth(1444, 13));
            AssertDateConversion(new DateTime(1445, 1, 17), 1444, 13, 1, calendar);
            AssertDateConversion(new DateTime(1445, 2, 15), 1444, 13, 30, calendar);

            // 1530
            AssertLeapMonth(1530, 0, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(1530, 1));
            Assert.Equal(29, calendar.GetDaysInMonth(1530, 2));
            AssertDateConversion(new DateTime(1530, 3, 9), 1530, 1, 30, calendar);
            AssertDateConversion(new DateTime(1530, 4, 7), 1530, 2, 29, calendar);

            // 1602
            AssertLeapMonth(1602, 3, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1602, 9));
            Assert.Equal(30, calendar.GetDaysInMonth(1602, 10));
            Assert.Equal(30, calendar.GetDaysInMonth(1602, 13));
            AssertDateConversion(new DateTime(1602, 10, 15), 1602, 10, 1, calendar);
            AssertDateConversion(new DateTime(1602, 11, 13), 1602, 10, 30, calendar);
            AssertDateConversion(new DateTime(1603, 1, 12), 1602, 13, 1, calendar);
            AssertDateConversion(new DateTime(1603, 2, 10), 1602, 13, 30, calendar);

            // 1652
            AssertLeapMonth(1652, 0, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1652, 8));
            Assert.Equal(30, calendar.GetDaysInMonth(1652, 10));
            AssertDateConversion(new DateTime(1652, 10, 2), 1652, 9, 1, calendar);
            AssertDateConversion(new DateTime(1652, 11, 30), 1652, 10, 30, calendar);

            // 1677
            AssertLeapMonth(1677, 0, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1677, 9));
            Assert.Equal(30, calendar.GetDaysInMonth(1677, 10));
            AssertDateConversion(new DateTime(1677, 10, 26), 1677, 10, 1, calendar);
            AssertDateConversion(new DateTime(1677, 11, 24), 1677, 10, 30, calendar);

            // 1698
            AssertLeapMonth(1698, 0, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1698, 10));
            Assert.Equal(30, calendar.GetDaysInMonth(1698, 11));
            AssertDateConversion(new DateTime(1698, 12, 2), 1698, 11, 1, calendar);
            AssertDateConversion(new DateTime(1698, 12, 31), 1698, 11, 30, calendar);

            // 1699
            AssertLeapMonth(1699, 8, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1699, 1));
            Assert.Equal(30, calendar.GetDaysInMonth(1699, 2));
            Assert.Equal(30, calendar.GetDaysInMonth(1699, 13));
            AssertDateConversion(new DateTime(1699, 3, 1), 1699, 2, 1, calendar);
            AssertDateConversion(new DateTime(1699, 3, 30), 1699, 2, 30, calendar);
            AssertDateConversion(new DateTime(1700, 1, 20), 1699, 13, 1, calendar);
            AssertDateConversion(new DateTime(1700, 2, 18), 1699, 13, 30, calendar);

            // 1709
            AssertLeapMonth(1709, 0, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1709, 1));
            Assert.Equal(30, calendar.GetDaysInMonth(1709, 2));
            AssertDateConversion(new DateTime(1709, 3, 11), 1709, 2, 1, calendar);
            AssertDateConversion(new DateTime(1709, 4, 9), 1709, 2, 30, calendar);

            // 1727
            AssertLeapMonth(1727, 4, calendar);
            Assert.Equal(29, calendar.GetDaysInMonth(1727, 3));
            Assert.Equal(30, calendar.GetDaysInMonth(1727, 4));
            Assert.Equal(30, calendar.GetDaysInMonth(1727, 13));
            AssertDateConversion(new DateTime(1727, 4, 21), 1727, 4, 1, calendar);
            AssertDateConversion(new DateTime(1727, 5, 20), 1727, 4, 30, calendar);
            AssertDateConversion(new DateTime(1728, 1, 11), 1727, 13, 1, calendar);
            AssertDateConversion(new DateTime(1728, 2, 9), 1727, 13, 30, calendar);

            // 1730
            AssertLeapMonth(1730, 0, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(1730, 3));
            Assert.Equal(29, calendar.GetDaysInMonth(1730, 4));
            AssertDateConversion(new DateTime(1730, 5, 16), 1730, 3, 30, calendar);
            AssertDateConversion(new DateTime(1730, 6, 14), 1730, 4, 29, calendar);

            // 1751
            AssertLeapMonth(1751, 6, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(1751, 11));
            Assert.Equal(29, calendar.GetDaysInMonth(1751, 12));
            Assert.Equal(30, calendar.GetDaysInMonth(1751, 13));
            AssertDateConversion(new DateTime(1751, 12, 17), 1751, 11, 30, calendar);
            AssertDateConversion(new DateTime(1752, 1, 15), 1751, 12, 29, calendar);
            AssertDateConversion(new DateTime(1752, 1, 16), 1751, 13, 1, calendar);
            AssertDateConversion(new DateTime(1752, 2, 14), 1751, 13, 30, calendar);

            // 1778
            AssertLeapMonth(1778, 7, calendar);
            Assert.Equal(30, calendar.GetDaysInMonth(1778, 3));
            Assert.Equal(29, calendar.GetDaysInMonth(1778, 4));
            Assert.Equal(29, calendar.GetDaysInMonth(1778, 13));
            AssertDateConversion(new DateTime(1778, 4, 26), 1778, 3, 30, calendar);
            AssertDateConversion(new DateTime(1778, 5, 25), 1778, 4, 29, calendar);
            AssertDateConversion(new DateTime(1779, 1, 18), 1778, 13, 1, calendar);
            AssertDateConversion(new DateTime(1779, 2, 15), 1778, 13, 29, calendar);
        }

        private static void AssertLeapMonth(int year, int expectedLeapMonth, Calendar calendar)
        {
            int expectedMonthsInYear = expectedLeapMonth > 0 ? 13 : 12;
            Assert.Equal(expectedLeapMonth, calendar.GetLeapMonth(year));
            Assert.Equal(expectedMonthsInYear, calendar.GetMonthsInYear(year));
            for (int month = 1; month <= expectedMonthsInYear; month++)
            {
                Assert.Equal(month == expectedLeapMonth, calendar.IsLeapMonth(year, month));
            }
        }

        private static void AssertDateConversion(DateTime gregorianDateTime, int expectedCalendarYear, int expectedCalendarMonth, int expectedCalendarDay, Calendar calendar)
        {
            Assert.Equal(gregorianDateTime, new DateTime(expectedCalendarYear, expectedCalendarMonth, expectedCalendarDay, calendar));
            Assert.Equal(expectedCalendarYear, calendar.GetYear(gregorianDateTime));
            Assert.Equal(expectedCalendarMonth, calendar.GetMonth(gregorianDateTime));
            Assert.Equal(expectedCalendarDay, calendar.GetDayOfMonth(gregorianDateTime));
        }
    }
}
