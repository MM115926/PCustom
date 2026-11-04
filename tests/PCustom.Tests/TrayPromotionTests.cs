using PCustom.Core.Dock;

namespace PCustom.Tests;

public class TrayPromotionTests
{
    private static readonly Dictionary<Guid, string> Folders = new()
    {
        [new Guid("6D809377-6AF0-444B-8957-A3773F02200E")] = @"C:\Program Files",
        [new Guid("7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E")] = @"C:\Program Files (x86)",
    };

    [Fact]
    public void Resolves_known_folder_prefixes_and_keeps_plain_paths()
    {
        Assert.Equal(@"C:\Program Files\Microsoft OneDrive\OneDrive.exe",
            TrayPromotion.ResolvePath(@"{6D809377-6AF0-444B-8957-A3773F02200E}\Microsoft OneDrive\OneDrive.exe", Folders));
        Assert.Equal(@"C:\Users\u\AnyDesk.exe", TrayPromotion.ResolvePath(@"C:\Users\u\AnyDesk.exe", Folders));
        Assert.Null(TrayPromotion.ResolvePath(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\Narrator.exe", Folders));
        Assert.Null(TrayPromotion.ResolvePath(@"{bad}\x.exe", Folders));
        Assert.Null(TrayPromotion.ResolvePath("", Folders));
    }

    [Fact]
    public void Only_promoted_entries_are_returned_case_insensitively()
    {
        var set = TrayPromotion.PromotedPaths(new (string?, int?)[]
        {
            (@"{6D809377-6AF0-444B-8957-A3773F02200E}\Microsoft OneDrive\OneDrive.exe", 1),
            (@"{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}\Steam\steam.exe", null),
            (@"C:\Tools\x.exe", 0),
        }, Folders);
        Assert.Single(set);
        Assert.Contains(@"c:\program files\microsoft onedrive\onedrive.exe", set);
    }
}
