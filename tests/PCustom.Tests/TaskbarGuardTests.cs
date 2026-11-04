using PCustom.Core.Dock;

namespace PCustom.Tests;

public class TaskbarGuardTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcustom-guard-" + Guid.NewGuid());
    private string GuardPath => Path.Combine(_dir, "PCustom", TaskbarGuardFile.FileName);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Missing_guard_reads_as_null_and_restores_the_fallback()
    {
        Assert.Null(TaskbarGuardFile.Read(GuardPath));
        Assert.Equal(0, TaskbarGuardFile.StateToRestore(null));
    }

    [Fact]
    public void Round_trip_keeps_the_original_state()
    {
        var at = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc);
        TaskbarGuardFile.Write(GuardPath, new TaskbarGuard(3, 1234, at));
        var g = TaskbarGuardFile.Read(GuardPath);
        Assert.Equal(new TaskbarGuard(3, 1234, at), g);
        Assert.Equal(3, TaskbarGuardFile.StateToRestore(g));
        Assert.False(File.Exists(GuardPath + ".tmp"));
    }

    [Fact]
    public void Corrupt_guard_still_counts_and_restores_the_fallback()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(GuardPath)!);
        File.WriteAllText(GuardPath, "{ torn");
        var g = TaskbarGuardFile.Read(GuardPath);
        Assert.NotNull(g);
        Assert.Equal(TaskbarGuardFile.UnknownState, g!.OriginalState);
        Assert.Equal(TaskbarGuardFile.FallbackState, TaskbarGuardFile.StateToRestore(g));
    }

    [Fact]
    public void Delete_removes_it_and_tolerates_a_missing_file()
    {
        TaskbarGuardFile.Write(GuardPath, new TaskbarGuard(2, 1, DateTime.UtcNow));
        TaskbarGuardFile.Delete(GuardPath);
        Assert.False(File.Exists(GuardPath));
        TaskbarGuardFile.Delete(GuardPath);
    }

    [Fact]
    public void Candidate_paths_include_the_msix_redirected_copies()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Packages", "PCustom_vv8hhyfc46ywj"));
        Directory.CreateDirectory(Path.Combine(_dir, "Packages", "Other_123"));
        var paths = TaskbarGuardFile.CandidatePaths(_dir);
        Assert.Equal(new[]
        {
            Path.Combine(_dir, "PCustom", TaskbarGuardFile.FileName),
            Path.Combine(_dir, "Packages", "PCustom_vv8hhyfc46ywj", "LocalCache", "Local", "PCustom", TaskbarGuardFile.FileName),
        }, paths);
    }
}
