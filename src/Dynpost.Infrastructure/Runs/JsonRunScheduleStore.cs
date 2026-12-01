using System.Text.Json;
using System.Text.Json.Serialization;
using Dynpost.Application.Common;
using Dynpost.Application.Runs;
using Dynpost.Domain.Runs;
using Dynpost.Domain.Workspaces;
using Dynpost.Infrastructure.Environments;
using static Dynpost.Infrastructure.Workspaces.WorkspaceFiles;

namespace Dynpost.Infrastructure.Runs;

/// <summary>
/// Keeps the schedules of the workspace's run plans in <c>.dynpost/schedules.json</c>, which is
/// git-ignored, keyed by plan path. Entries that can't be read are skipped. Entries written before
/// schedules had kinds (an interval, or <c>at</c> one time on some days) are still read.
/// </summary>
/// <example>
/// <code>
/// {
///   "plans/checkout-smoke.run.yaml": { "enabled": true, "kind": "interval", "everyMinutes": 30, "since": "2026-12-01T09:00:00+00:00" },
///   "plans/office-hours.run.yaml": { "enabled": true, "kind": "interval", "everyMinutes": 15, "from": "09:00", "to": "18:00", "days": ["mon", "fri"], "since": "…" },
///   "plans/nightly.run.yaml": { "enabled": true, "kind": "times", "times": ["02:30", "14:30"], "days": ["mon", "tue"], "since": "…" },
///   "plans/hourly.run.yaml": { "enabled": true, "kind": "hours", "minute": 5, "hours": [9, 13, 17], "days": ["mon"], "since": "…" },
///   "plans/cron.run.yaml": { "enabled": true, "kind": "cron", "cron": "*/10 9-17 * * 1-5", "since": "…" }
/// }
/// </code>
/// </example>
public sealed class JsonRunScheduleStore : IRunScheduleStore
{
    public const string FileName = "schedules.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<Result<IReadOnlyDictionary<string, RunSchedule>>> ReadAsync(string root, CancellationToken cancellationToken = default)
    {
        string? text;
        try
        {
            text = await ReadIfExistsAsync(LocalWorkspaceFolder.FilePath(root, FileName), cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Error(ErrorCodes.Io, $"Could not read the schedules file: {ex.Message}");
        }

        var schedules = new Dictionary<string, RunSchedule>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text))
        {
            return schedules;
        }

        Dictionary<string, Entry?> stored;
        try
        {
            stored = JsonSerializer.Deserialize<Dictionary<string, Entry?>>(text, JsonOptions) ?? [];
        }
        catch (JsonException ex)
        {
            return new Error(
                ErrorCodes.InvalidFile,
                $"'{WorkspaceLayout.LocalFolder}/{FileName}' is not a valid schedules file. {ex.Message}");
        }

        foreach (var (path, entry) in stored)
        {
            if (entry is null)
            {
                continue;
            }

            var kind = entry.Kind ?? (entry.EveryMinutes is not null ? RunSchedules.Interval : RunSchedules.Times);
            var times = entry.Times ?? (entry.At is null ? null : [entry.At]);
            var rule = RunSchedules.ParseRule(new RunScheduleDto(
                entry.Enabled, kind, entry.EveryMinutes, entry.From, entry.To, times, entry.Minute, entry.Hours, entry.Days, entry.Cron));
            if (rule.IsSuccess)
            {
                schedules[path] = new RunSchedule(rule.Value, entry.Enabled, entry.Since ?? DateTimeOffset.UnixEpoch);
            }
        }

        return schedules;
    }

    public async Task<Result<Unit>> WriteAsync(
        string root,
        IReadOnlyDictionary<string, RunSchedule> schedules,
        CancellationToken cancellationToken = default)
    {
        var stored = new SortedDictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var (path, schedule) in schedules)
        {
            var dto = RunSchedules.ToDto(schedule, schedule.Since, TimeZoneInfo.Utc);
            stored[path] = new Entry(
                schedule.Enabled, dto.Kind, dto.EveryMinutes, dto.From, dto.To, dto.Times, dto.Minute, dto.Hours, dto.Days, dto.Cron, null, schedule.Since);
        }

        try
        {
            if (stored.Count == 0)
            {
                LocalWorkspaceFolder.Delete(root, FileName);
                return Unit.Value;
            }

            var json = JsonSerializer.Serialize(stored, JsonOptions) + "\n";
            await LocalWorkspaceFolder.WriteAsync(root, FileName, json, cancellationToken);
            return Unit.Value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new Error(ErrorCodes.Io, $"Could not save the schedules file: {ex.Message}");
        }
    }

    /// <param name="At">The one time of day of schedules saved before they had kinds; read, never written.</param>
    private sealed record Entry(
        bool Enabled,
        string? Kind,
        int? EveryMinutes,
        string? From,
        string? To,
        IReadOnlyList<string>? Times,
        int? Minute,
        IReadOnlyList<int>? Hours,
        IReadOnlyList<string>? Days,
        string? Cron,
        string? At,
        DateTimeOffset? Since);
}
