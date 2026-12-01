using Dynpost.Domain.Runs;
using Dynpost.Infrastructure.Runs;

namespace Dynpost.Infrastructure.Tests.Runs;

public sealed class JsonRunScheduleStoreTests : IDisposable
{
    private static readonly DateTimeOffset Since = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("dynpost-schedules-").FullName;
    private readonly JsonRunScheduleStore _store = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string FilePath => Path.Combine(_root, ".dynpost", JsonRunScheduleStore.FileName);

    [Fact]
    public async Task Schedules_RoundTripThroughTheLocalFolder()
    {
        Assert.True(CronExpression.TryParse("*/10 9-17 * * 1-5", out var cron, out _));
        var schedules = new Dictionary<string, RunSchedule>
        {
            ["plans/cron.run.yaml"] = new(new CronRule(cron!), true, Since),
            ["plans/hours.run.yaml"] = new(new HoursRule(5, [9, 13], [DayOfWeek.Monday]), true, Since),
            ["plans/nightly.run.yaml"] = new(new TimesRule([new TimeOnly(2, 30)], [DayOfWeek.Tuesday, DayOfWeek.Monday]), true, Since),
            ["plans/smoke.run.yaml"] = new(new IntervalRule(TimeSpan.FromMinutes(30)), false, Since),
            ["plans/window.run.yaml"] = new(new WindowRule(TimeSpan.FromMinutes(15), new TimeOnly(9, 0), new TimeOnly(18, 0), [DayOfWeek.Friday]), true, Since),
        };

        await _store.WriteAsync(_root, schedules);
        var read = await _store.ReadAsync(_root);

        Assert.Equal(schedules.OrderBy(p => p.Key), read.Value.OrderBy(p => p.Key));
        var json = await File.ReadAllTextAsync(FilePath);
        Assert.Contains(
            """
              "plans/nightly.run.yaml": {
                "enabled": true,
                "kind": "times",
                "times": [
                  "02:30"
                ],
                "days": [
                  "mon",
                  "tue"
                ],
                "since": "2026-12-01T09:00:00+00:00"
              },
            """.ReplaceLineEndings("\n"),
            json);
        Assert.DoesNotContain("nextRuns", json);
        Assert.Contains(".dynpost/", await File.ReadAllTextAsync(Path.Combine(_root, ".gitignore")));
    }

    [Fact]
    public async Task SchedulesSavedBeforeKinds_AreStillRead()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, """
            {
              "plans/a.run.yaml": { "enabled": true, "at": "02:30", "days": ["mon"], "since": "2026-12-01T09:00:00+00:00" },
              "plans/b.run.yaml": { "enabled": true, "everyMinutes": 15, "since": "2026-12-01T09:00:00+00:00" }
            }
            """);

        var read = (await _store.ReadAsync(_root)).Value;

        Assert.Equal(new TimesRule([new TimeOnly(2, 30)], [DayOfWeek.Monday]), read["plans/a.run.yaml"].Rule);
        Assert.Equal(new IntervalRule(TimeSpan.FromMinutes(15)), read["plans/b.run.yaml"].Rule);
    }

    [Fact]
    public async Task NoSchedules_RemovesTheFile_AndAMissingFileReadsEmpty()
    {
        await _store.WriteAsync(_root, new Dictionary<string, RunSchedule>
        {
            ["plans/smoke.run.yaml"] = new(new IntervalRule(TimeSpan.FromMinutes(30)), true, Since),
        });

        await _store.WriteAsync(_root, new Dictionary<string, RunSchedule>());

        Assert.False(File.Exists(FilePath));
        Assert.Empty((await _store.ReadAsync(_root)).Value);
    }

    [Fact]
    public async Task EntriesThatCantBeRead_AreSkipped()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, """
            {
              "plans/a.run.yaml": { "enabled": true, "at": "nonsense", "days": ["mon"] },
              "plans/b.run.yaml": { "enabled": true, "everyMinutes": 15 }
            }
            """);

        var read = await _store.ReadAsync(_root);

        Assert.Equal(["plans/b.run.yaml"], read.Value.Keys);
    }
}
