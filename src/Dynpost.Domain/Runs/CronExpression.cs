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

            var fieldBounds = new FieldBounds(min, max, names);
            if (!TryRange(range, stepText is not null, fieldBounds, out var bounds, out problem))
            {
                return false;
            }

            for (var value = bounds.From; value <= bounds.To; value += step)
            {
                values[value] = true;
            }
        }

        return true;
    }

    /// <summary>The values an item's range covers: <c>*</c>, <c>a-b</c> or one value (to the end when it has a step).</summary>
    private static bool TryRange(string range, bool stepped, FieldBounds field, out (int From, int To) bounds, out string? problem)
    {
        problem = null;
        if (range == "*")
        {
            bounds = (field.Min, field.Max);
            return true;
        }

        if (range.Split('-') is [var a, var b])
        {
            if (!TryValue(a, field, out var from) || !TryValue(b, field, out var to) || to < from)
            {
                bounds = default;
                problem = $"has a range outside {field.Min}-{field.Max}";
                return false;
            }

            bounds = (from, to);
            return true;
        }

        if (TryValue(range, field, out var single))
        {
            // "5/15" runs from 5 to the end, every 15.
            bounds = (single, stepped ? field.Max : single);
            return true;
        }

        bounds = default;
        problem = $"isn't a value between {field.Min} and {field.Max}";
        return false;
    }

    private static bool TryValue(string text, FieldBounds field, out int value)
    {
        var index = field.Names is null ? -1 : Array.IndexOf(field.Names, text);
        if (index >= 0)
        {
            value = field.Names == MonthNames ? index + 1 : index;
            return true;
        }

        return int.TryParse(text, out value) && value >= field.Min && value <= field.Max;
    }

    private readonly record struct FieldBounds(int Min, int Max, string[]? Names);
}
