using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCustom.App.Diagnostics;

/// <summary>Agent checks: renders a window's content to a PNG next to the logs (works with the screen locked).</summary>
internal static class DebugSnap
{
    public static void Save(FrameworkElement element, string name)
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(element);
            var w = (int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX);
            var h = (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY);
            if (w <= 0 || h <= 0) return;
            var bitmap = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var backed = new DrawingVisual();
            using (var dc = backed.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x3A, 0x5A, 0x7A)), null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
                dc.DrawRectangle(new VisualBrush(element), null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            }
            bitmap.Render(backed);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCustom", "logs");
            Directory.CreateDirectory(folder);
            using var file = File.Create(Path.Combine(folder, $"snap-{name}.png"));
            encoder.Save(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Error("debug snap", ex);
        }
    }
}
