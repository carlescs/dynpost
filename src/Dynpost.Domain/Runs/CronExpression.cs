namespace Dynpost.Domain.Runs;

/// <summary>
/// A standard five-field cron expression: minute (0-59), hour (0-23), day of the month (1-31),
/// month (1-12 or <c>jan</c>-<c>dec</c>) and day of the week (0-7, 0 and 7 being Sunday, or
/// <c>sun</c>-<c>sat</c>). Each field is <c>*</c> or a comma-separated list of values and ranges
/// (<c>1-5</c>), each optionally stepped (<c>*/15</c>, <c>8-18/2</c>). <c>@hourly</c>,
/// <c>@daily</c>, <c>@weekly</c>, <c>@monthly</c> and <c>@yearly</c> are short for the usual
/// expressions. As in Vixie cron, a time matches when both day fields match, or either of them
/// when neither is <c>*</c>.
/// </summary>
public sealed record CronExpression
{
    private static readonly string[] MonthNames = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];
    private static readonly string[] DayNames = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];

    private readonly bool[] _minutes;
    private readonly bool[] _hours;
    private readonly bool[] _daysOfMonth;
    private readonly bool[] _months;
    private readonly bool[] _daysOfWeek;
    private readonly bool _anyDayOfMonth;
    private readonly bool _anyDayOfWeek;

    private CronExpression(string text, bool[][] fields, bool anyDayOfMonth, bool anyDayOfWeek)
    {
        Text = text;
        (_minutes, _hours, _daysOfMonth, _months, _daysOfWeek) = (fields[0], fields[1], fields[2], fields[3], fields[4]);
        _anyDayOfMonth = anyDayOfMonth;
        _anyDayOfWeek = anyDayOfWeek;
        TimesOfDay = Enumerable.Range(0, 24).Where(h => _hours[h])
            .SelectMany(h => Enumerable.Range(0, 60).Where(m => _minutes[m]).Select(m => new TimeOnly(h, m)))
            .ToList();
    }

    /// <summary>The expression as written, with its spaces normalized.</summary>
    public string Text { get; }

    /// <summary>The times of day it matches, in order.</summary>
    public IReadOnlyList<TimeOnly> TimesOfDay { get; }

    public bool Equals(CronExpression? other) => other is not null && Text == other.Text;

    public override int GetHashCode() => Text.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => Text;

    /// <summary>Whether the expression matches a day.</summary>
    public bool MatchesDate(DateOnly date)
    {
        if (!_months[date.Month])
        {
            return false;
        }

        var dayOfMonth = _daysOfMonth[date.Day];
        var dayOfWeek = _daysOfWeek[(int)date.DayOfWeek];
        return _anyDayOfMonth || _anyDayOfWeek ? dayOfMonth && dayOfWeek : dayOfMonth || dayOfWeek;
    }

    /// <summary>Parses an expression; <paramref name="error"/> says what is wrong when it can't be.</summary>
    public static bool TryParse(string? text, out CronExpression? expression, out string? error)
    {
        expression = null;
        var trimmed = (text ?? string.Empty).Trim().ToLowerInvariant();
        trimmed = trimmed switch
        {
            "@hourly" => "0 * * * *",
            "@daily" or "@midnight" => "0 0 * * *",
            "@weekly" => "0 0 * * 0",
            "@monthly" => "0 0 1 * *",
            "@yearly" or "@annually" => "0 0 1 1 *",
            _ => trimmed,
        };
        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5)
        {
            error = "A cron expression has five fields: minute, hour, day of the month, month and day of the week.";
            return false;
        }

        (string Name, int Min, int Max, string[]? Names)[] specs =
        [
            ("minute", 0, 59, null),
            ("hour", 0, 23, null),
            ("day of the month", 1, 31, null),
            ("month", 1, 12, MonthNames),
            ("day of the week", 0, 7, DayNames),
        ];
        var fields = new bool[5][];
        for (var i = 0; i < 5; i++)
        {
            if (!TryParseField(parts[i], specs[i].Min, specs[i].Max, specs[i].Names, out fields[i], out var problem))
            {
                error = $"The {specs[i].Name} field '{parts[i]}' {problem}.";
                return false;
            }
        }

        // 7 is Sunday too.
        if (fields[4][7])
        {
            fields[4][0] = true;
        }

        expression = new CronExpression(string.Join(' ', parts), fields, parts[2].StartsWith('*'), parts[4].StartsWith('*'));
        error = null;
        return true;
    }

    private static bool TryParseField(string field, int min, int max, string[]? names, out bool[] values, out string? problem)
    {
        values = new bool[max + 1];
        problem = null;
        foreach (var item in field.Split(','))
        {
            var (range, stepText) = item.Split('/') switch
            {
                [var r] => (r, null),
                [var r, var s] => (r, s),
                _ => (string.Empty, string.Empty),
            };
            var step = 1;
            if (stepText is not null && (!int.TryParse(stepText, out step) || step < 1))
            {
                problem = "has a step that isn't a positive number";
                return false;
            }

            if (!TryRange(range, stepText is not null, min, max, names, out var from, out var to, out problem))
            {
                return false;
            }

            for (var value = from; value <= to; value += step)
            {
                values[value] = true;
            }
        }

        return true;
    }

    /// <summary>The values an item's range covers: <c>*</c>, <c>a-b</c> or one value (to the end when it has a step).</summary>
    private static bool TryRange(string range, bool stepped, int min, int max, string[]? names, out int from, out int to, out string? problem)
    {
        problem = null;
        if (range == "*")
        {
            (from, to) = (min, max);
            return true;
        }

        if (range.Split('-') is [var a, var b])
        {
            to = 0;
            if (!TryValue(a, min, max, names, out from) || !TryValue(b, min, max, names, out to) || to < from)
            {
                problem = $"has a range outside {min}-{max}";
                return false;
            }

            return true;
        }

        if (TryValue(range, min, max, names, out from))
        {
            // "5/15" runs from 5 to the end, every 15.
            to = stepped ? max : from;
            return true;
        }

        to = 0;
        problem = $"isn't a value between {min} and {max}";
        return false;
    }

    private static bool TryValue(string text, int min, int max, string[]? names, out int value)
    {
        var index = names is null ? -1 : Array.IndexOf(names, text);
        if (index >= 0)
        {
            value = names == MonthNames ? index + 1 : index;
            return true;
        }

        return int.TryParse(text, out value) && value >= min && value <= max;
    }
}
