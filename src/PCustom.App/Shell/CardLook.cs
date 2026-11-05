using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCustom.App.Diagnostics;
using PCustom.App.Interop;
using PCustom.Core.Settings;

namespace PCustom.App.Shell;

/// <summary>
/// The look shared by the desktop cards (boxes, clock, info panel): tint, corners, a background
/// picture (its own or a slice of one panoramic picture) and frosted glass behind.
/// </summary>
internal static class CardLook
{
    private const int WcaAccentPolicy = 19;
    private const int AccentDisabled = 0;
    private const int AccentBlurBehind = 3;
    private const int SmXVirtual = 76, SmYVirtual = 77, SmCxVirtual = 78, SmCyVirtual = 79;
    private const int MaxDecodeWidth = 3840;
    private static readonly Dictionary<string, BitmapSource?> Pictures = new(StringComparer.OrdinalIgnoreCase);

    public static Color Tint(CardSettings cards, double alpha)
    {
        var (r, g, b) = CardSettings.ParseTint(cards.Tint) ?? (0x1E, 0x1E, 0x22);
        return Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), r, g, b);
    }

    /// <summary>
    /// The card's fill: the tint at <paramref name="opacity"/>, or the picture (cropped to the card, or
    /// the card's slice of the panoramic one) under a veil of the tint.
    /// </summary>
    public static Brush Fill(CardSettings cards, double opacity, string? ownImage, FrameworkElement card)
    {
        var path = ownImage ?? cards.Image;
        var picture = path is null ? null : Picture(path);
        if (picture is null) return Frozen(new SolidColorBrush(Tint(cards, opacity)));

        var w = Math.Max(1, card.ActualWidth);
        var h = Math.Max(1, card.ActualHeight);
        (double X, double Y, double W, double H) crop;
        if (cards.Panoramic && ownImage is null && PresentationSource.FromVisual(card) is not null)
        {
            var topLeft = card.PointToScreen(new Point(0, 0));
            var bottomRight = card.PointToScreen(new Point(w, h));
            crop = CardSettings.PanoramicCrop(picture.PixelWidth, picture.PixelHeight,
                Native.GetSystemMetrics(SmXVirtual), Native.GetSystemMetrics(SmYVirtual),
                Native.GetSystemMetrics(SmCxVirtual), Native.GetSystemMetrics(SmCyVirtual),
                topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
        }
        else
        {
            crop = CardSettings.PanoramicCrop(picture.PixelWidth, picture.PixelHeight, 0, 0, w, h, 0, 0, w, h);
        }

        var area = new RectangleGeometry(new Rect(0, 0, 1, 1));
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(new ImageBrush(picture)
        {
            Viewbox = new Rect(crop.X, crop.Y, crop.W, crop.H), ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Stretch = Stretch.Fill,
        }, null, area));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Tint(cards, cards.ImageShade)), null, area));
        return Frozen(new DrawingBrush(group) { Stretch = Stretch.Fill, Opacity = Math.Clamp(opacity * 1.4, 0.35, 1) });
    }

    /// <summary>Whether the fill depends on where the card is or how big it is (so moving or resizing redraws it).</summary>
    public static bool FollowsPlace(CardSettings cards, string? ownImage) => (ownImage ?? cards.Image) is not null;

    /// <summary>
    /// Frosted glass behind the card, clipped to its rounded shape, or none. <paramref name="card"/>
    /// is where the card sits in the window, in device pixels.
    /// </summary>
    public static void Glass(IntPtr hwnd, bool on, Rect card, double cornerPx)
    {
        if (hwnd == IntPtr.Zero) return;
        var accent = new Native.AccentPolicy { AccentState = on ? AccentBlurBehind : AccentDisabled };
        var size = Marshal.SizeOf(accent);
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new Native.WindowCompositionAttributeData { Attribute = WcaAccentPolicy, Data = ptr, SizeOfData = size };
            Native.SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
        if (!on)
        {
            SetWindowRgn(hwnd, IntPtr.Zero, true);
            return;
        }
        // The blur fills the window's region: cut it to the card so nothing frosts outside the corners.
        var d = (int)Math.Round(cornerPx * 2);
        var region = CreateRoundRectRgn((int)Math.Round(card.Left), (int)Math.Round(card.Top),
            (int)Math.Round(card.Right) + 1, (int)Math.Round(card.Bottom) + 1, d, d);
        if (region != IntPtr.Zero && SetWindowRgn(hwnd, region, true) == 0) DeleteObject(region);
    }

    /// <summary>Where <paramref name="card"/> sits inside its window, in device pixels.</summary>
    public static Rect PixelBounds(FrameworkElement card)
    {
        if (PresentationSource.FromVisual(card) is not { CompositionTarget: { } target } source || source.RootVisual is not Visual root) return Rect.Empty;
        var box = card.TransformToAncestor(root).TransformBounds(new Rect(0, 0, card.ActualWidth, card.ActualHeight));
        var m = target.TransformToDevice;
        return new Rect(box.X * m.M11, box.Y * m.M22, box.Width * m.M11, box.Height * m.M22);
    }

    public static double Scale(FrameworkElement card) =>
        PresentationSource.FromVisual(card)?.CompositionTarget?.TransformToDevice.M11 ?? 1;

    /// <summary>A picture file, decoded once (null when it cannot be read).</summary>
    public static BitmapSource? Picture(string path)
    {
        if (Pictures.TryGetValue(path, out var known)) return known;
        BitmapSource? picture = null;
        try
        {
            if (File.Exists(path))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.UriSource = new Uri(path);
                image.DecodePixelWidth = MaxDecodeWidth;
                image.EndInit();
                image.Freeze();
                picture = image;
            }
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Log.Error("cards: picture", ex);
        }
        if (Pictures.Count > 16) Pictures.Clear();
        Pictures[path] = picture;
        return picture;
    }

    /// <summary>Asks for a picture file; null when cancelled.</summary>
    public static string? ChoosePicture(Window? owner)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Imagen de fondo",
            Filter = "Imágenes|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.jfif|Todos los archivos|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
    }

    private static T Frozen<T>(T brush) where T : Freezable
    {
        brush.Freeze();
        return brush;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
}
