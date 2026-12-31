using System.Globalization;
using Arcanum.Runtime.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The engine datetime port (timeevent.c): 30-day months, 12-month years from 1885.</summary>
    public class GameCalendarTests
    {
        [Test]
        public void StartsAtDayOneOfYearOne()
        {
            var c = new GameCalendar();
            Assert.That(c.Day, Is.EqualTo(1));
            Assert.That(c.Month, Is.EqualTo(1));
            Assert.That(c.Year, Is.EqualTo(1885));
        }

        [Test]
        public void AdvanceCarriesDays()
        {
            var c = new GameCalendar();
            c.Advance(30 * GameCalendar.MsPerHour); // 30h → day 2, 06:00
            Assert.That(c.Days, Is.EqualTo(1));
            Assert.That(c.Hour, Is.EqualTo(6));
            Assert.That(c.Day, Is.EqualTo(2));
        }

        [Test]
        public void EngineDateFormulas()
        {
            // datetime_get_day/month/year: day = days%30+1, month = days/30%12+1, year = 1885+days/360.
            var c = new GameCalendar();
            c.Set(389, 0); // 389 days = 1 year + 29 days
            Assert.That(c.Year, Is.EqualTo(1886));
            Assert.That(c.Month, Is.EqualTo(1));
            Assert.That(c.Day, Is.EqualTo(30));
        }

        [Test]
        public void TheHourHasItsSeconds()
        {
            var c = new GameCalendar();
            c.Set(65, 12.5 * GameCalendar.MsPerHour);
            c.Advance(65000);
            Assert.That(c.FormatTime(), Is.EqualTo("12:31:05"));
        }

        [TestCase("M/d/yyyy", "3/6/1885")]
        [TestCase("dd.MM.yyyy", "6/3/1885")]
        [TestCase("yyyy-MM-dd", "1885/3/6")]
        public void TheDateHasTheOrderOfTheSystem(string pattern, string expected)
        {
            var c = new GameCalendar();
            c.Set(65, 0); // day 66 = month 3, day 6
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.DateTimeFormat.ShortDatePattern = pattern;
            Assert.That(c.FormatDate(culture), Is.EqualTo(expected));
        }

        [Test]
        public void SetHourOfDayKeepsTheDate()
        {
            var c = new GameCalendar();
            c.Set(40, 0);
            c.SetHourOfDay(23.5f);
            Assert.That(c.Days, Is.EqualTo(40));
            Assert.That(c.Hour, Is.EqualTo(23));
            Assert.That(c.Minute, Is.EqualTo(30));
        }

        [Test]
        public void AModuleBeginsInItsOwnYear()
        {
            var c = new GameCalendar { StartYear = 1950 };
            c.Set(400, 0);
            Assert.AreEqual(1951, c.Year);
            GameCalendar.Split(c.TotalMs, 1950, out int year, out int month, out int day, out _, out _);
            Assert.AreEqual((1951, 2, 11), (year, month, day));
        }
    }
}
