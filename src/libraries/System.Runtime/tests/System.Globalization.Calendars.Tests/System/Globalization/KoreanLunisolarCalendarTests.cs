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

            // 1129
            Assert.Equal(29, Calendar.GetDaysInMonth(1129, 9));
            Assert.Equal(30, Calendar.GetDaysInMonth(1129, 10));
            Assert.Equal(new DateOnly(1129, 10, 22), new DateOnly(1129, 10, 1, Calendar));
            Assert.Equal(new DateOnly(1129, 11, 20), new DateOnly(1129, 10, 30, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(1129, 13));
            Assert.Equal(new DateOnly(1130, 1, 19), new DateOnly(1129, 13, 1, Calendar));
            Assert.Equal(new DateOnly(1130, 2, 16), new DateOnly(1129, 13, 29, Calendar));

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

            // 1270
            Assert.Equal(29, Calendar.GetDaysInMonth(1270, 10));
            Assert.Equal(30, Calendar.GetDaysInMonth(1270, 11));
            Assert.Equal(new DateOnly(1270, 11, 22), new DateOnly(1270, 11, 1, Calendar));
            Assert.Equal(new DateOnly(1270, 12, 21), new DateOnly(1270, 11, 30, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(1270, 13));
            Assert.Equal(new DateOnly(1271, 1, 20), new DateOnly(1270, 13, 1, Calendar));
            Assert.Equal(new DateOnly(1271, 2, 17), new DateOnly(1270, 13, 29, Calendar));

            // 1300
            Assert.Equal(30, Calendar.GetDaysInMonth(1300, 2));
            Assert.Equal(new DateOnly(1300, 2, 28), new DateOnly(1300, 2, 1, Calendar));

            // 1397
            Assert.Equal(29, Calendar.GetDaysInMonth(1397, 2));
            Assert.Equal(30, Calendar.GetDaysInMonth(1397, 3));
            Assert.Equal(new DateOnly(1397, 4, 6), new DateOnly(1397, 3, 1, Calendar));
            Assert.Equal(new DateOnly(1397, 5, 5), new DateOnly(1397, 3, 30, Calendar));

            // 1399
            Assert.Equal(30, Calendar.GetDaysInMonth(1399, 4));
            Assert.Equal(29, Calendar.GetDaysInMonth(1399, 5));
            Assert.Equal(new DateOnly(1399, 6, 12), new DateOnly(1399, 4, 30, Calendar));
            Assert.Equal(new DateOnly(1399, 7, 11), new DateOnly(1399, 5, 29, Calendar));

            // 1430
            Assert.Equal(30, Calendar.GetDaysInMonth(1430, 3));
            Assert.Equal(29, Calendar.GetDaysInMonth(1430, 4));
            Assert.Equal(new DateOnly(1430, 5, 1), new DateOnly(1430, 3, 30, Calendar));
            Assert.Equal(new DateOnly(1430, 5, 30), new DateOnly(1430, 4, 29, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(1430, 13));
            Assert.Equal(new DateOnly(1431, 1, 23), new DateOnly(1430, 13, 1, Calendar));
            Assert.Equal(new DateOnly(1431, 2, 20), new DateOnly(1430, 13, 29, Calendar));

            // 1440
            Assert.Equal(29, Calendar.GetDaysInMonth(1440, 11));
            Assert.Equal(30, Calendar.GetDaysInMonth(1440, 12));
            Assert.Equal(new DateOnly(1441, 1, 2), new DateOnly(1440, 12, 1, Calendar));
            Assert.Equal(new DateOnly(1441, 1, 31), new DateOnly(1440, 12, 30, Calendar));

            // 1444
            Assert.Equal(29, Calendar.GetDaysInMonth(1444, 12));
            Assert.Equal(30, Calendar.GetDaysInMonth(1444, 13));
            Assert.Equal(new DateOnly(1445, 1, 17), new DateOnly(1444, 13, 1, Calendar));
            Assert.Equal(new DateOnly(1445, 2, 15), new DateOnly(1444, 13, 30, Calendar));

            // 1530
            Assert.Equal(30, Calendar.GetDaysInMonth(1530, 1));
            Assert.Equal(29, Calendar.GetDaysInMonth(1530, 2));
            Assert.Equal(new DateOnly(1530, 3, 9), new DateOnly(1530, 1, 30, Calendar));
            Assert.Equal(new DateOnly(1530, 4, 7), new DateOnly(1530, 2, 29, Calendar));

            // 1602
            Assert.Equal(29, Calendar.GetDaysInMonth(1602, 9));
            Assert.Equal(30, Calendar.GetDaysInMonth(1602, 10));
            Assert.Equal(new DateOnly(1602, 10, 15), new DateOnly(1602, 10, 1, Calendar));
            Assert.Equal(new DateOnly(1602, 11, 13), new DateOnly(1602, 10, 30, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(1602, 13));
            Assert.Equal(new DateOnly(1603, 1, 12), new DateOnly(1602, 13, 1, Calendar));
            Assert.Equal(new DateOnly(1603, 2, 10), new DateOnly(1602, 13, 30, Calendar));

            // 1652
            Assert.Equal(29, Calendar.GetDaysInMonth(1652, 8));
            Assert.Equal(30, Calendar.GetDaysInMonth(1652, 10));
            Assert.Equal(new DateOnly(1652, 10, 2), new DateOnly(1652, 9, 1, Calendar));
            Assert.Equal(new DateOnly(1652, 11, 30), new DateOnly(1652, 10, 30, Calendar));

            // 1677
            Assert.Equal(29, Calendar.GetDaysInMonth(1677, 9));
            Assert.Equal(30, Calendar.GetDaysInMonth(1677, 10));
            Assert.Equal(new DateOnly(1677, 10, 26), new DateOnly(1677, 10, 1, Calendar));
            Assert.Equal(new DateOnly(1677, 11, 24), new DateOnly(1677, 10, 30, Calendar));

            // 1698
            Assert.Equal(29, Calendar.GetDaysInMonth(1698, 10));
            Assert.Equal(30, Calendar.GetDaysInMonth(1698, 11));
            Assert.Equal(new DateOnly(1698, 12, 2), new DateOnly(1698, 11, 1, Calendar));
            Assert.Equal(new DateOnly(1698, 12, 31), new DateOnly(1698, 11, 30, Calendar));

            // 1699
            Assert.Equal(29, Calendar.GetDaysInMonth(1699, 1));
            Assert.Equal(30, Calendar.GetDaysInMonth(1699, 2));
            Assert.Equal(new DateOnly(1699, 3, 1), new DateOnly(1699, 2, 1, Calendar));
            Assert.Equal(new DateOnly(1699, 3, 30), new DateOnly(1699, 2, 30, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(1699, 13));
            Assert.Equal(new DateOnly(1700, 1, 20), new DateOnly(1699, 13, 1, Calendar));
            Assert.Equal(new DateOnly(1700, 2, 18), new DateOnly(1699, 13, 30, Calendar));

            // 1709
            Assert.Equal(29, Calendar.GetDaysInMonth(1709, 1));
            Assert.Equal(30, Calendar.GetDaysInMonth(1709, 2));
            Assert.Equal(new DateOnly(1709, 3, 11), new DateOnly(1709, 2, 1, Calendar));
            Assert.Equal(new DateOnly(1709, 4, 9), new DateOnly(1709, 2, 30, Calendar));

            // 1727
            Assert.Equal(29, Calendar.GetDaysInMonth(1727, 3));
            Assert.Equal(30, Calendar.GetDaysInMonth(1727, 4));
            Assert.Equal(new DateOnly(1727, 4, 21), new DateOnly(1727, 4, 1, Calendar));
            Assert.Equal(new DateOnly(1727, 5, 20), new DateOnly(1727, 4, 30, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(1727, 13));
            Assert.Equal(new DateOnly(1728, 1, 11), new DateOnly(1727, 13, 1, Calendar));
            Assert.Equal(new DateOnly(1728, 2, 9), new DateOnly(1727, 13, 30, Calendar));

            // 1730
            Assert.Equal(30, Calendar.GetDaysInMonth(1730, 3));
            Assert.Equal(29, Calendar.GetDaysInMonth(1730, 4));
            Assert.Equal(new DateOnly(1730, 5, 16), new DateOnly(1730, 3, 30, Calendar));
            Assert.Equal(new DateOnly(1730, 6, 14), new DateOnly(1730, 4, 29, Calendar));

            // 1751
            Assert.Equal(30, Calendar.GetDaysInMonth(1751, 11));
            Assert.Equal(29, Calendar.GetDaysInMonth(1751, 12));
            Assert.Equal(new DateOnly(1751, 12, 17), new DateOnly(1751, 11, 30, Calendar));
            Assert.Equal(new DateOnly(1752, 1, 15), new DateOnly(1751, 12, 29, Calendar));
            Assert.Equal(30, Calendar.GetDaysInMonth(1751, 13));
            Assert.Equal(new DateOnly(1752, 1, 16), new DateOnly(1751, 13, 1, Calendar));
            Assert.Equal(new DateOnly(1752, 2, 14), new DateOnly(1751, 13, 30, Calendar));

            // 1778
            Assert.Equal(30, Calendar.GetDaysInMonth(1778, 3));
            Assert.Equal(29, Calendar.GetDaysInMonth(1778, 4));
            Assert.Equal(new DateOnly(1778, 4, 26), new DateOnly(1778, 3, 30, Calendar));
            Assert.Equal(new DateOnly(1778, 5, 25), new DateOnly(1778, 4, 29, Calendar));
            Assert.Equal(29, Calendar.GetDaysInMonth(1778, 13));
            Assert.Equal(new DateOnly(1779, 1, 18), new DateOnly(1778, 13, 1, Calendar));
            Assert.Equal(new DateOnly(1779, 2, 15), new DateOnly(1778, 13, 29, Calendar));
        }
    }
}
