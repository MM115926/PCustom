using System.Windows.Controls;
using System.Windows.Media;
using PCustom.Core.Desk;

namespace PCustom.App.Desk;

/// <summary>A box's card: its fill and edge.</summary>
internal static class DeskLook
{
    private static readonly Color Tint = Color.FromRgb(0x1E, 0x1E, 0x22);

    public static void Apply(Border card, BoxSettings box)
    {
        card.Background = new SolidColorBrush(Color.FromArgb(0xB8, Tint.R, Tint.G, Tint.B));
        card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
    }
}
