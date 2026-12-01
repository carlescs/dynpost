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
/// git-ignored, keyed by plan path. Entries that can't be read are skipped.
/// </summary>
/// <example>
/// <code>
/// {
///   "plans/checkout-smoke.run.yaml": { "enabled": true, "everyMinutes": 30, "since": "2026-12-01T09:00:00+00:00" },
///   "plans/nightly.run.yaml": { "enabled": true, "at": "02:30", "days": ["mon", "tue"], "since": "2026-12-01T09:00:00+00:00" }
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

            var kind = entry.EveryMinutes is not null ? RunSchedules.Interval : RunSchedules.Weekly;
            var rule = RunSchedules.ParseRule(new RunScheduleDto(entry.Enabled, kind, entry.EveryMinutes, entry.At, entry.Days));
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
            stored[path] = new Entry(schedule.Enabled, dto.EveryMinutes, dto.At, dto.Days, schedule.Since);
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

    private sealed record Entry(
        bool Enabled,
        int? EveryMinutes,
        string? At,
        IReadOnlyList<string>? Days,
        DateTimeOffset? Since);
}
