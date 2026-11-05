namespace PCustom.Core.Desk;

/// <summary>
/// Boxes gathered as tabs of one window. A group is its first box (the one with its own window,
/// <see cref="BoxSettings.GroupOf"/> null) plus every box pointing at it; groups never nest.
/// </summary>
public static class BoxGroups
{
    /// <summary>The boxes that get a window, in list order.</summary>
    public static IReadOnlyList<BoxSettings> Leaders(IEnumerable<BoxSettings> boxes) =>
        boxes.Where(b => b.GroupOf is null).ToList();

    /// <summary>The tabs of a window: the first box, then its members in list order.</summary>
    public static IReadOnlyList<BoxSettings> Tabs(IEnumerable<BoxSettings> boxes, BoxSettings leader)
    {
        var list = new List<BoxSettings> { leader };
        list.AddRange(boxes.Where(b => b.GroupOf == leader.Id));
        return list;
    }

    /// <summary>The tab a window shows (its stored one if still there, else the first).</summary>
    public static BoxSettings Active(IEnumerable<BoxSettings> boxes, BoxSettings leader)
    {
        var tabs = Tabs(boxes, leader);
        return tabs.FirstOrDefault(b => b.Id == leader.ActiveTab) ?? tabs[0];
    }

    /// <summary>Moves <paramref name="box"/> (and its whole group) into the group of <paramref name="target"/>.</summary>
    public static void Join(List<BoxSettings> boxes, BoxSettings box, BoxSettings target)
    {
        var leader = LeaderOf(boxes, target);
        var moving = LeaderOf(boxes, box);
        if (leader.Id == moving.Id) return;
        foreach (var b in Tabs(boxes, moving).ToList()) b.GroupOf = leader.Id;
        moving.ActiveTab = null;
        leader.ActiveTab = box.Id;
    }

    /// <summary>
    /// Takes one box out of its group to a window of its own (at the group's spot, slightly offset).
    /// When the group's first box leaves, the next one takes over the window.
    /// </summary>
    public static void Leave(List<BoxSettings> boxes, BoxSettings box)
    {
        var leader = LeaderOf(boxes, box);
        var tabs = Tabs(boxes, leader);
        if (tabs.Count < 2) return;
        if (box.Id == leader.Id)
        {
            var heir = tabs[1];
            heir.GroupOf = null;
            CopySpot(leader, heir);
            foreach (var b in tabs.Skip(2)) b.GroupOf = heir.Id;
            heir.ActiveTab = heir.Id;
            leader.ActiveTab = null;
        }
        else
        {
            box.GroupOf = null;
            CopySpot(leader, box);
            if (leader.ActiveTab == box.Id) leader.ActiveTab = leader.Id;
        }
        box.X = Math.Min(0.98, box.X + 0.02);
        box.Y = Math.Min(0.98, box.Y + 0.03);
    }

    /// <summary>Every box of the group gets its own window again.</summary>
    public static void Dissolve(List<BoxSettings> boxes, BoxSettings leader)
    {
        var tabs = Tabs(boxes, leader);
        for (var i = 1; i < tabs.Count; i++)
        {
            tabs[i].GroupOf = null;
            CopySpot(leader, tabs[i]);
            tabs[i].X = Math.Min(0.98, leader.X + 0.02 * i);
            tabs[i].Y = Math.Min(0.98, leader.Y + 0.03 * i);
        }
        leader.ActiveTab = null;
    }

    /// <summary>Removes a box; a group it led passes to its next box.</summary>
    public static void Remove(List<BoxSettings> boxes, BoxSettings box)
    {
        if (box.GroupOf is null && Tabs(boxes, box).Count > 1) Leave(boxes, box);
        boxes.Remove(box);
        foreach (var b in boxes.Where(b => b.ActiveTab == box.Id)) b.ActiveTab = null;
    }

    public static BoxSettings LeaderOf(IEnumerable<BoxSettings> boxes, BoxSettings box) =>
        box.GroupOf is { } id ? boxes.FirstOrDefault(b => b.Id == id && b.GroupOf is null) ?? box : box;

    /// <summary>Points members of missing or nested leaders back at a real window.</summary>
    public static void Repair(List<BoxSettings> boxes)
    {
        var ids = boxes.ToDictionary(b => b.Id);
        foreach (var b in boxes)
        {
            if (b.GroupOf is null) continue;
            if (!ids.TryGetValue(b.GroupOf, out var leader)) b.GroupOf = null;
            else if (leader.GroupOf is not null) b.GroupOf = ids.ContainsKey(leader.GroupOf) && ids[leader.GroupOf].GroupOf is null ? leader.GroupOf : null;
        }
    }

    private static void CopySpot(BoxSettings from, BoxSettings to)
    {
        to.Monitor = from.Monitor;
        to.X = from.X;
        to.Y = from.Y;
        to.Width = from.Width;
        to.Height = from.Height;
        to.Collapsed = false;
    }
}
