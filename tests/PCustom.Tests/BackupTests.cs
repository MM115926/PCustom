using PCustom.Core.Settings;
using Xunit;

namespace PCustom.Tests;

public sealed class BackupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pcustom-backup-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void One_copy_a_day()
    {
        var day = new DateTime(2026, 11, 5, 9, 0, 0);
        Assert.NotNull(SettingsBackup.Daily(_dir, "{}", day));
        Assert.Null(SettingsBackup.Daily(_dir, "{\"x\":1}", day.AddHours(5)));
        Assert.Equal("{}", File.ReadAllText(Assert.Single(SettingsBackup.Automatic(_dir))));
    }

    [Fact]
    public void Old_copies_are_dropped_and_exports_are_left_alone()
    {
        Directory.CreateDirectory(_dir);
        var export = Path.Combine(_dir, "mis ajustes.json");
        File.WriteAllText(export, "{}");
        var start = new DateTime(2026, 1, 1);
        for (var i = 0; i < SettingsBackup.Keep + 5; i++) SettingsBackup.Daily(_dir, "{}", start.AddDays(i));
        var kept = SettingsBackup.Automatic(_dir).ToList();
        Assert.Equal(SettingsBackup.Keep, kept.Count);
        Assert.EndsWith($"{start.AddDays(SettingsBackup.Keep + 4):yyyy-MM-dd}.json", kept[0]);
        Assert.True(File.Exists(export));
    }

    [Fact]
    public void Exported_settings_read_back()
    {
        var settings = new AppSettings();
        settings.Cards.Tint = "#0F172A";
        settings.Desk.Boxes.Add(new PCustom.Core.Desk.BoxSettings { Title = "Fotos", Folder = _dir });
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "export.json");
        File.WriteAllText(file, SettingsStore.Serialize(settings));
        var back = SettingsBackup.Read(file);
        Assert.NotNull(back);
        Assert.Equal("#0F172A", back!.Cards.Tint);
        Assert.Equal("Fotos", Assert.Single(back.Desk.Boxes).Title);
    }

    [Theory]
    [InlineData("no es json")]
    [InlineData("{\"Edge\":\"Right\"}")]
    [InlineData("[1,2,3]")]
    public void Other_files_are_refused(string content)
    {
        Directory.CreateDirectory(_dir);
        var file = Path.Combine(_dir, "otro.json");
        File.WriteAllText(file, content);
        Assert.Null(SettingsBackup.Read(file));
    }

    [Fact]
    public void A_corrupt_settings_file_is_kept_aside()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{roto");
        new SettingsStore(path).Load();
        Assert.Single(Directory.GetFiles(_dir, "settings.json.corrupt-*.json"));
    }
}
