using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MasterHub.Core.LiveValues;

/// <summary>
/// The days a repeating calendar event falls on (RFC 5545 <c>RRULE</c>): every day, week, month or year, narrowed or widened by
/// <c>BYMONTH</c>, <c>BYMONTHDAY</c>, <c>BYDAY</c> ("second Tuesday" = <c>2TU</c>, "last Friday" = <c>-1FR</c>) and <c>BYSETPOS</c>.
/// Weeks start on Monday.
/// </summary>
internal sealed class IcsRepeat
{
    private static readonly string[] s_dayCodes = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };   // in the order of DayOfWeek
    private static readonly HashSet<string> s_known = new(StringComparer.OrdinalIgnoreCase)
        { "FREQ", "INTERVAL", "COUNT", "UNTIL", "WKST", "BYDAY", "BYMONTH", "BYMONTHDAY", "BYSETPOS" };

    private readonly string _frequency;
    private readonly DateTime _first;
    private readonly List<(int Nth, DayOfWeek Day)> _days = new();   // Nth 0 = every such weekday, negative = counted from the end
    private readonly List<int> _months = new();
    private readonly List<int> _monthDays = new();
    private readonly List<int> _positions = new();

    private IcsRepeat(string frequency, DateTime first)
    {
        _frequency = frequency;
        _first = first.Date;
    }

    /// <summary><c>null</c> when the rule says something this reader does not know (hourly repeats, week numbers, a mistyped day).</summary>
    public static IcsRepeat? Read(IReadOnlyDictionary<string, string> rule, DateTime first)
    {
        string frequency = rule.TryGetValue("FREQ", out var f) ? f.Trim().ToUpperInvariant() : "";
        if (frequency is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY") || rule.Keys.Any(k => !s_known.Contains(k))) return null;

        var repeat = new IcsRepeat(frequency, first);
        bool ok = Numbers(rule, "BYMONTH", 1, 12, false, repeat._months)
                  && Numbers(rule, "BYMONTHDAY", 1, 31, true, repeat._monthDays)
                  && Numbers(rule, "BYSETPOS", 1, 366, true, repeat._positions)
                  && repeat.ReadDays(rule.TryGetValue("BYDAY", out var by) ? by : "");
        return ok ? repeat : null;
    }

    /// <summary>The days in the period <paramref name="offset"/> days, weeks, months or years after the first one, in order; <c>null</c> after year 9999.</summary>
    public IReadOnlyList<DateTime>? Period(long offset, out DateTime start)
    {
        start = default;
        double daysAhead = offset * (_frequency switch { "DAILY" => 1d, "WEEKLY" => 7d, "MONTHLY" => 31d, _ => 366d });
        if (daysAhead > (DateTime.MaxValue - _first).TotalDays - 800) return null;
        int n = (int)offset;

        IEnumerable<DateTime> days;
        switch (_frequency)
        {
            case "DAILY":
                start = _first.AddDays(n);
                days = new[] { start }.Where(d => InMonths(d) && OnMonthDay(d) && OnWeekday(d));
                break;
            case "WEEKLY":
                start = _first.AddDays(-(((int)_first.DayOfWeek + 6) % 7)).AddDays(n * 7L);   // the Monday
                days = Span(start, 7).Where(d => InMonths(d) && (_days.Count > 0 ? OnWeekday(d) : d.DayOfWeek == _first.DayOfWeek));
                break;
            case "MONTHLY":
                start = new DateTime(_first.Year, _first.Month, 1).AddMonths(n);
                days = InMonths(start) ? OfMonth(start) : Array.Empty<DateTime>();
                break;
            default:
                start = new DateTime(_first.Year + n, 1, 1);
                days = OfYear(start);
                break;
        }

        var list = days.Order().ToList();
        if (_positions.Count == 0) return list;
        return _positions.Select(p => p > 0 ? p - 1 : list.Count + p).Where(i => i >= 0 && i < list.Count).Distinct().Order().Select(i => list[i]).ToList();
    }

    private IEnumerable<DateTime> OfMonth(DateTime month)
    {
        var all = Span(month, DateTime.DaysInMonth(month.Year, month.Month));
        if (_days.Count == 0 && _monthDays.Count == 0) return all.Where(d => d.Day == _first.Day);   // the 31st: only in months that have one
        return all.Where(d => OnMonthDay(d) && IsNthWeekday(d, d.Day, DateTime.DaysInMonth(d.Year, d.Month)));
    }

    private IEnumerable<DateTime> OfYear(DateTime year)
    {
        var months = Enumerable.Range(0, 12).Select(year.AddMonths);
        if (_months.Count > 0) return months.Where(InMonths).SelectMany(OfMonth);
        if (_monthDays.Count > 0) return months.SelectMany(OfMonth);
        if (_days.Count == 0) return OfMonth(year.AddMonths(_first.Month - 1));

        int length = DateTime.IsLeapYear(year.Year) ? 366 : 365;
        return Span(year, length).Where(d => IsNthWeekday(d, d.DayOfYear, length));   // "20MO" without a month: the 20th Monday of the year
    }

    private static IEnumerable<DateTime> Span(DateTime start, int days) => Enumerable.Range(0, days).Select(i => start.AddDays(i));

    private bool InMonths(DateTime day) => _months.Count == 0 || _months.Contains(day.Month);

    private bool OnMonthDay(DateTime day) =>
        _monthDays.Count == 0 || _monthDays.Contains(day.Day) || _monthDays.Contains(day.Day - DateTime.DaysInMonth(day.Year, day.Month) - 1);

    private bool OnWeekday(DateTime day) => _days.Count == 0 || _days.Any(d => d.Day == day.DayOfWeek);

    /// <summary>Whether a day is one of the wanted weekdays, counted inside a month or a year of <paramref name="length"/> days.</summary>
    private bool IsNthWeekday(DateTime day, int number, int length)
    {
        if (_days.Count == 0) return true;
        int fromStart = (number - 1) / 7 + 1, fromEnd = -((length - number) / 7 + 1);
        return _days.Any(d => d.Day == day.DayOfWeek && (d.Nth == 0 || d.Nth == fromStart || d.Nth == fromEnd));
    }

    private bool ReadDays(string text)
    {
        foreach (string token in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int day = token.Length < 2 ? -1 : Array.IndexOf(s_dayCodes, token[^2..].ToUpperInvariant());
            int nth = 0;
            if (day < 0 || (token.Length > 2 && !int.TryParse(token[..^2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out nth))) return false;
            _days.Add((nth, (DayOfWeek)day));
        }
        return true;
    }

    private static bool Numbers(IReadOnlyDictionary<string, string> rule, string name, int min, int max, bool fromEndToo, List<int> into)
    {
        if (!rule.TryGetValue(name, out var text)) return true;
        foreach (string token in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n)) return false;
            int size = fromEndToo ? Math.Abs(n) : n;
            if (size < min || size > max) return false;
            into.Add(n);
        }
        return true;
    }
}
