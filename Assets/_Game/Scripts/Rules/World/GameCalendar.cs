using System.Globalization;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The game calendar — a port of the engine's DateTime model (timeevent.c/datetime): whole
    /// <see cref="Days"/> elapsed plus milliseconds within the day. Arcanum's calendar has 30-day months
    /// and 12-month (360-day) years starting in <see cref="StartYear"/>; a new game begins at the hour
    /// the module's <c>rules/gameinit.mes</c> names (15:00 in Arcanum; the engine's built-in
    /// <c>datetime_start_time_in_milliseconds</c> is 10:00). <see cref="TimeOfDay"/> owns an instance and
    /// advances it at the engine's eight game seconds a real second; systems
    /// stamp moments with <see cref="TotalMs"/>.
    /// </summary>
    public sealed class GameCalendar
    {
        public const int UsualStartYear = 1885; // datetime_start_year, of a module that names none
        public const long MsPerHour = 3600000;
        public const long MsPerDay = 86400000;
        public const int DaysPerMonth = 30;     // datetime_get_day: days % 30 + 1
        public const int MonthsPerYear = 12;    // datetime_get_month: days / 30 % 12 + 1

        /// <summary>The year the story begins in, line 4 of the module's <c>rules/gameinit.mes</c>.</summary>
        public int StartYear { get; set; } = UsualStartYear;

        /// <summary>Whole game days elapsed since the campaign started.</summary>
        public int Days { get; private set; }

        /// <summary>Milliseconds into the current day (kept as double — per-frame advances are fractional).</summary>
        public double MsOfDay { get; private set; }

        public int Day => Days % DaysPerMonth + 1;
        public int Month => Days / DaysPerMonth % MonthsPerYear + 1;
        public int Year => StartYear + Days / (DaysPerMonth * MonthsPerYear);
        public int Hour => (int)(MsOfDay / MsPerHour);
        public int Minute => (int)(MsOfDay / 60000) % 60;

        /// <summary>Hour of day as a float (0–24) — the value <see cref="TimeOfDay"/> lights by.</summary>
        public float HourF => (float)(MsOfDay / MsPerHour);

        /// <summary>The moment as total game milliseconds — the timestamp format the engine stores in
        /// per-PC datetime arrays (blessings, curses, …).</summary>
        public long TotalMs => Days * MsPerDay + (long)MsOfDay;

        /// <summary>Advance the clock; day rollover carries into the date.</summary>
        public void Advance(double milliseconds)
        {
            if (milliseconds <= 0) return;
            MsOfDay += milliseconds;
            while (MsOfDay >= MsPerDay)
            {
                MsOfDay -= MsPerDay;
                Days++;
            }
        }

        /// <summary>Exact restore from a save (or legacy hour-only sessions with <paramref name="days"/> 0).</summary>
        public void Set(int days, double msOfDay)
        {
            Days = days < 0 ? 0 : days;
            MsOfDay = msOfDay < 0 ? 0 : msOfDay % MsPerDay;
        }

        /// <summary>Rewind-safe hour set within the current day (legacy <c>TimeOfDay.Hour</c> writes) —
        /// prefer <see cref="Advance"/>, which moves the date forward.</summary>
        public void SetHourOfDay(float hour) => MsOfDay = (hour % 24f + 24f) % 24f * MsPerHour;

        /// <summary>The date, its parts in the order the player's system has them in (datetime_format_date, 0x45AC70).</summary>
        public string FormatDate(CultureInfo culture = null)
        {
            foreach (char part in (culture ?? CultureInfo.CurrentCulture).DateTimeFormat.ShortDatePattern)
            {
                if (part == 'd') return $"{Day}/{Month}/{Year}";
                if (part == 'y') return $"{Year}/{Month}/{Day}";
                if (part == 'M') break;
            }

            return $"{Month}/{Day}/{Year}";
        }

        /// <summary>The hour (datetime_format_time, 0x45AC20).</summary>
        public string FormatTime() => $"{Hour:00}:{Minute:00}:{(int)(MsOfDay / 1000) % 60:00}";

        /// <summary>Splits a stored <see cref="TotalMs"/> stamp into the engine's calendar fields
        /// (datetime_get_year / _month / _day / _hour / _minute).</summary>
        public static void Split(long totalMs, int startYear, out int year, out int month, out int day, out int hour, out int minute)
        {
            int days = (int)(totalMs / MsPerDay);
            long msOfDay = totalMs % MsPerDay;
            day = days % DaysPerMonth + 1;
            month = days / DaysPerMonth % MonthsPerYear + 1;
            year = startYear + days / (DaysPerMonth * MonthsPerYear);
            hour = (int)(msOfDay / MsPerHour);
            minute = (int)(msOfDay / 60000) % 60;
        }
    }
}
