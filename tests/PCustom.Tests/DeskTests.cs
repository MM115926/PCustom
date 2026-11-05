using PCustom.Core.Desk;
using PCustom.Core.Settings;
using Xunit;

namespace PCustom.Tests;

public class DeskTests
{
    private static readonly string Desktop = Path.Combine("C:", "Users", "u", "Desktop");
    private static readonly string Boxes = Path.Combine("C:", "Users", "u", "Documents", "PCustom", "Cajas");

    [Theory]
    [InlineData("foto.JPG", false, FileCategories.Images)]
    [InlineData("informe.pdf", false, FileCategories.Documents)]
    [InlineData("setup.exe", false, FileCategories.Installers)]
    [InlineData("Chrome.lnk", false, FileCategories.Shortcuts)]
    [InlineData("datos.zip", false, FileCategories.Archives)]
    [InlineData("raro.xyz", false, FileCategories.Other)]
    [InlineData("sin extension", false, FileCategories.Other)]
    [InlineData("Proyecto", true, FileCategories.Folders)]
    public void Categories_by_extension(string name, bool folder, string expected) =>
        Assert.Equal(expected, FileCategories.Of(name, folder));

    [Theory]
    [InlineData("desktop.ini")]
    [InlineData("video.mp4.crdownload")]
    [InlineData("~$informe.docx")]
    [InlineData("archivo.part")]
    public void Transient_files_are_never_moved(string name)
    {
        Assert.True(FileCategories.IsTransient(name));
        var plan = DesktopOrganizer.Plan(new[] { (Path.Combine(Desktop, name), false) }, c => Path.Combine(Boxes, c), _ => false, false);
        Assert.Empty(plan);
    }

    [Fact]
    public void Plan_sends_each_kind_to_its_folder_and_skips_kinds_without_one()
    {
        var items = new[]
        {
            (Path.Combine(Desktop, "a.png"), false),
            (Path.Combine(Desktop, "b.pdf"), false),
            (Path.Combine(Desktop, "c.mp3"), false),
        };
        var plan = DesktopOrganizer.Plan(items, c => c == FileCategories.Music ? null : Path.Combine(Boxes, c), _ => false, false);
        Assert.Equal(2, plan.Count);
        Assert.Contains(plan, m => m.Target == Path.Combine(Boxes, FileCategories.Images, "a.png"));
        Assert.Contains(plan, m => m.Target == Path.Combine(Boxes, FileCategories.Documents, "b.pdf"));
    }

    [Fact]
    public void Plan_picks_free_names_for_taken_ones_and_for_each_other()
    {
        var target = Path.Combine(Boxes, FileCategories.Images);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(target, "x.png") };
        var items = new[] { (Path.Combine(Desktop, "x.png"), false), (Path.Combine(Desktop, "sub", "x.png"), false) };
        var plan = DesktopOrganizer.Plan(items, _ => target, taken.Contains, false);
        Assert.Equal(new[] { Path.Combine(target, "x (2).png"), Path.Combine(target, "x (3).png") },
            plan.Select(m => m.Target).OrderBy(t => t).ToArray());
    }

    [Fact]
    public void Folders_move_only_when_asked_and_never_a_box_folder()
    {
        var boxFolder = Path.Combine(Desktop, "MiCaja");
        var items = new[] { (Path.Combine(Desktop, "Fotos viejas"), true), (boxFolder, true) };
        Assert.Empty(DesktopOrganizer.Plan(items, c => Path.Combine(Boxes, c), _ => false, includeFolders: false));
        var plan = DesktopOrganizer.Plan(items, c => Path.Combine(Boxes, c), _ => false, includeFolders: true, excluded: new[] { boxFolder });
        Assert.Single(plan);
        Assert.Equal(Path.Combine(Boxes, FileCategories.Folders, "Fotos viejas"), plan[0].Target);
    }

    [Fact]
    public void Items_already_in_their_folder_stay()
    {
        var plan = DesktopOrganizer.Plan(new[] { (Path.Combine(Desktop, "a.png"), false) }, _ => Desktop, _ => false, false);
        Assert.Empty(plan);
    }

    [Theory]
    [InlineData("Mis: cosas?", "Mis cosas")]
    [InlineData("  ", "Caja")]
    [InlineData("Fin.", "Fin")]
    public void Folder_names_are_cleaned(string title, string expected) =>
        Assert.Equal(expected, DesktopOrganizer.SafeFolderName(title));

    private static List<BoxSettings> Three() => new()
    {
        new BoxSettings { Id = "a", Title = "A", Folder = "C:\\a", X = 0.1, Y = 0.1 },
        new BoxSettings { Id = "b", Title = "B", Folder = "C:\\b", X = 0.5, Y = 0.5 },
        new BoxSettings { Id = "c", Title = "C", Folder = "C:\\c" },
    };

    [Fact]
    public void Join_makes_tabs_and_shows_the_joined_box()
    {
        var boxes = Three();
        BoxGroups.Join(boxes, boxes[1], boxes[0]);
        Assert.Equal(new[] { "a", "c" }, BoxGroups.Leaders(boxes).Select(b => b.Id));
        Assert.Equal(new[] { "a", "b" }, BoxGroups.Tabs(boxes, boxes[0]).Select(b => b.Id));
        Assert.Equal("b", BoxGroups.Active(boxes, boxes[0]).Id);
    }

    [Fact]
    public void Joining_a_group_brings_all_its_tabs()
    {
        var boxes = Three();
        BoxGroups.Join(boxes, boxes[1], boxes[0]);
        BoxGroups.Join(boxes, boxes[0], boxes[2]);
        Assert.Equal(new[] { "c" }, BoxGroups.Leaders(boxes).Select(b => b.Id));
        Assert.Equal(new[] { "c", "a", "b" }, BoxGroups.Tabs(boxes, boxes[2]).Select(b => b.Id));
    }

    [Fact]
    public void When_the_first_box_leaves_the_next_one_keeps_the_window_and_spot()
    {
        var boxes = Three();
        BoxGroups.Join(boxes, boxes[1], boxes[0]);
        BoxGroups.Join(boxes, boxes[2], boxes[0]);
        BoxGroups.Leave(boxes, boxes[0]);
        Assert.Null(boxes[1].GroupOf);
        Assert.Equal("b", boxes[2].GroupOf);
        Assert.Equal(0.1, boxes[1].X);
        Assert.Null(boxes[0].GroupOf);
        Assert.NotEqual(0.1, boxes[0].X);
    }

    [Fact]
    public void Removing_a_leader_keeps_its_tabs()
    {
        var boxes = Three();
        BoxGroups.Join(boxes, boxes[1], boxes[0]);
        BoxGroups.Remove(boxes, boxes[0]);
        Assert.Equal(new[] { "b", "c" }, BoxGroups.Leaders(boxes).Select(b => b.Id));
    }

    [Fact]
    public void Dissolve_gives_every_box_its_window()
    {
        var boxes = Three();
        BoxGroups.Join(boxes, boxes[1], boxes[0]);
        BoxGroups.Join(boxes, boxes[2], boxes[0]);
        BoxGroups.Dissolve(boxes, boxes[0]);
        Assert.Equal(3, BoxGroups.Leaders(boxes).Count);
    }

    [Fact]
    public void Normalize_repairs_broken_groups_and_values()
    {
        var desk = new DeskSettings
        {
            Boxes =
            {
                new BoxSettings { Id = "a", Folder = "C:\\a", GroupOf = "missing", Width = double.NaN, Title = " " },
                new BoxSettings { Id = "a", Folder = "C:\\dup" },
                new BoxSettings { Id = "b", Folder = "" },
            },
            OrganizeDelaySeconds = 0,
            CategoryBoxes = { [FileCategories.Images] = "gone" },
        };
        desk.Normalize();
        Assert.Single(desk.Boxes);
        Assert.Null(desk.Boxes[0].GroupOf);
        Assert.Equal(320, desk.Boxes[0].Width);
        Assert.Equal("Caja", desk.Boxes[0].Title);
        Assert.Equal(DeskSettings.MinOrganizeDelaySeconds, desk.OrganizeDelaySeconds);
        Assert.Empty(desk.CategoryBoxes);
    }

    [Fact]
    public void Boxes_round_trip_through_the_settings_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pcustom-desk-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(path);
            var s = new AppSettings();
            s.Desk.Boxes.Add(new BoxSettings { Id = "x", Title = "Fotos", Folder = "C:\\f", Collapsed = true, IconSize = 72 });
            s.Desk.AutoOrganize = true;
            store.Save(s);
            var back = store.Load();
            Assert.True(back.Desk.AutoOrganize);
            Assert.Equal("Fotos", back.Desk.Boxes.Single().Title);
            Assert.True(back.Desk.Boxes[0].Collapsed);
            Assert.Equal(72, back.Desk.Boxes[0].IconSize);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
