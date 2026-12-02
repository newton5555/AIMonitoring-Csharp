using AIMonitoring.Agents.Antigravity;
using AIMonitoring.Core;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace AIMonitoring.Tests;

public sealed class AntigravitySessionTests
{
    [Fact]
    public async Task ReadsStepStateWithoutTreatingCompletedStepsAsWaiting()
    {
        using var root = new TempRoot();
        var now = DateTimeOffset.UtcNow;
        Write("active", 2, now.AddMinutes(-1));
        Write("stale", 2, now.AddMinutes(-11));
        Write("done", 3, now.AddMinutes(-1));
        Write("unmapped", 8, now.AddMinutes(-1));
        Write("historical", 8, now.AddDays(-54));
        using var duplicateRoot = new TempRoot();
        Write("active", 3, now.AddMinutes(-2), directory: duplicateRoot.Path);
        Write("schema-mismatch", null, now.AddMinutes(-1), createSteps: false);
        var source = new AntigravitySessionSource([root.Path, duplicateRoot.Path, Path.Combine(root.Path, "missing")], "fixture", new FakeTimeProvider(now));

        var observation = Assert.IsType<AgentObservation>(await source.CollectAsync(default));
        Assert.Equal("fixture/sessions", source.Key.Subject);
        Assert.Equal(1, observation.Coverage!.FailedFiles);
        var sessions = observation.Sessions.ToDictionary(x => x.SessionId, x => x.Activity);
        Assert.Equal(SessionActivity.Working, sessions["active"]);
        Assert.Equal(SessionActivity.Idle, sessions["stale"]);
        Assert.Equal(SessionActivity.Idle, sessions["done"]);
        Assert.Equal(SessionActivity.Unknown, sessions["unmapped"]);
        Assert.Equal(SessionActivity.Idle, sessions["historical"]);
        Assert.Equal(now.AddMinutes(-1).ToUnixTimeSeconds(),
            observation.Sessions.Single(s => s.SessionId == "active").LastActivityAt!.Value.ToUnixTimeSeconds());
        Assert.Equal(SessionActivity.Unknown, sessions["schema-mismatch"]);

        void Write(string name, int? status, DateTimeOffset modified, bool createSteps = true, string? directory = null)
        {
            var path = Path.Combine(directory ?? root.Path, name + ".db");
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path, Pooling = false
            }.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = createSteps
                    ? "CREATE TABLE steps (idx INTEGER PRIMARY KEY, status INTEGER); INSERT INTO steps VALUES (1, $status);"
                    : "CREATE TABLE other (value INTEGER);";
                command.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
                command.ExecuteNonQuery();
            }
            File.SetLastWriteTimeUtc(path, modified.UtcDateTime);
        }
    }

    private sealed class TempRoot : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("aimonitoring-agy-test-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
