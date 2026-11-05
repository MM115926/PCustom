using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCustom.App.Shell;
using PCustom.Core.Desk;
using PCustom.Core.Settings;

namespace PCustom.App.Desk;

/// <summary>A box's card: the shared card look, with the box's own picture if it has one.</summary>
internal static class DeskLook
{
    public static void Apply(Border card, BoxSettings box, CardSettings cards, IntPtr hwnd)
    {
        card.CornerRadius = new CornerRadius(cards.Corner);
        card.Background = CardLook.Fill(cards, cards.Opacity, box.Image, card);
        card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        CardLook.Glass(hwnd, cards.Glass, CardLook.PixelBounds(card), cards.Corner * CardLook.Scale(card));
    }
}
