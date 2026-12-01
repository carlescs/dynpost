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
        var schedules = new Dictionary<string, RunSchedule>
        {
            ["plans/nightly.run.yaml"] = new(new WeeklyRule(new TimeOnly(2, 30), [DayOfWeek.Tuesday, DayOfWeek.Monday]), true, Since),
            ["plans/smoke.run.yaml"] = new(new IntervalRule(TimeSpan.FromMinutes(30)), false, Since),
        };

        await _store.WriteAsync(_root, schedules);
        var read = await _store.ReadAsync(_root);

        Assert.Equal(schedules.OrderBy(p => p.Key), read.Value.OrderBy(p => p.Key));
        Assert.Equal(
            """
            {
              "plans/nightly.run.yaml": {
                "enabled": true,
                "at": "02:30",
                "days": [
                  "mon",
                  "tue"
                ],
                "since": "2026-12-01T09:00:00+00:00"
              },
              "plans/smoke.run.yaml": {
                "enabled": false,
                "everyMinutes": 30,
                "since": "2026-12-01T09:00:00+00:00"
              }
            }

            """.ReplaceLineEndings("\n"),
            await File.ReadAllTextAsync(FilePath));
        Assert.Contains(".dynpost/", await File.ReadAllTextAsync(Path.Combine(_root, ".gitignore")));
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
