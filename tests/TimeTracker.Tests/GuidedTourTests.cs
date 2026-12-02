using TimeTracker.Core;
using Xunit;

namespace TimeTracker.Tests;

public sealed class GuidedTourTests
{
    [Fact]
    public void FirstLaunchAndReplayUseTheCompleteOrderedTour()
    {
        var steps = GuidedTour.ForStartup(GuidedTour.FirstTourVersion, null);
        Assert.Equal(GuidedTour.FullTour().ToArray(), steps.ToArray());
        Assert.Equal(new[] { "tracking", "stop", "notes", "day", "editing", "report", "settings", "tray" },
            steps.Select(step => step.Anchor));
    }

    [Fact]
    public void UpdateIncludesOnlyChangesSincePreviousVersion()
    {
        var steps = GuidedTour.ForStartup(GuidedTour.FirstTourVersion, new Version(1, 3, 0));
        Assert.Equal("settings", Assert.Single(steps).Anchor);
        Assert.Equal(new[] { "stop", "day", "settings" },
            GuidedTour.ForStartup(GuidedTour.FirstTourVersion, new Version(1, 2, 0)).Select(step => step.Anchor));
        Assert.Empty(GuidedTour.ForStartup(new Version(1, 4, 1), GuidedTour.FirstTourVersion));
        Assert.Equal("report", Assert.Single(GuidedTour.ForStartup(new Version(1, 5, 0), new Version(1, 4, 3))).Anchor);
        Assert.Empty(GuidedTour.ForStartup(GuidedTour.FirstTourVersion, new Version(1, 5, 0)));
    }

    [Fact]
    public void AcknowledgedVersionSurvivesReopeningTheStore()
    {
        var folder = Directory.CreateTempSubdirectory("timetracker-tour-test-");
        var path = Path.Combine(folder.FullName, "tour.sqlite");
        try
        {
            using var store = new TimeStore(path);
            Assert.Null(store.GetGuidedTourVersion());
            store.SetGuidedTourVersion(GuidedTour.FirstTourVersion);
            using var reopened = new TimeStore(path);
            Assert.Equal(GuidedTour.FirstTourVersion, reopened.GetGuidedTourVersion());
        }
        finally
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Default Timeout=2");
            Microsoft.Data.Sqlite.SqliteConnection.ClearPool(connection);
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void PreviewStoresAreIsolatedAndHaveNoDatabaseFile()
    {
        using var first = TimeStore.CreateInMemory();
        using var second = TimeStore.CreateInMemory();
        var start = first.Start(DateTimeOffset.UtcNow);
        Assert.Equal(start, first.OpenSession());
        Assert.Null(second.OpenSession());
        Assert.Throws<InvalidOperationException>(first.DeleteDatabase);
        first.SetGuidedTourVersion(GuidedTour.FirstTourVersion);
        Assert.Null(second.GetGuidedTourVersion());
    }
}
