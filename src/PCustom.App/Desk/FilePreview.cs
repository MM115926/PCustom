using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using ManagedShell.ShellFolders;

namespace PCustom.App.Desk;

/// <summary>The card shown while Ctrl is held over a box's file: a big thumbnail, or the first lines of a text file, and its details.</summary>
internal static class FilePreview
{
    private const int TextLines = 18;
    private const long TextLimit = 64 * 1024;
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".log", ".ini", ".cfg", ".json", ".xml", ".csv", ".yml", ".yaml", ".cs", ".py", ".js", ".ts", ".html",
        ".css", ".ps1", ".bat", ".cmd", ".sh", ".sql", ".java", ".c", ".cpp", ".h", ".go", ".rs", ".toml",
    };

    public static UIElement For(ShellFile file)
    {
        var panel = new StackPanel { MaxWidth = 340 };
        var path = file.Path;
        var text = !file.IsFolder && TextExtensions.Contains(Path.GetExtension(path)) ? FirstLines(path) : null;
        if (text is not null)
        {
            panel.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 6, 8, 6),
                Child = new TextBlock
                {
                    Text = text, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 10.5, TextWrapping = TextWrapping.NoWrap,
                    Foreground = (Brush)Application.Current.FindResource("TextPrimary"), MaxWidth = 324, TextTrimming = TextTrimming.CharacterEllipsis,
                },
            });
        }
        else
        {
            var image = new Image { Width = 256, Height = 256, Stretch = Stretch.Uniform };
            image.SetBinding(Image.SourceProperty, new Binding(nameof(ShellItem.JumboIcon)) { Source = file, Mode = BindingMode.OneWay });
            panel.Children.Add(image);
        }
        panel.Children.Add(new TextBlock
        {
            Text = file.DisplayName, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.FindResource("TextPrimary"),
        });
        panel.Children.Add(new TextBlock
        {
            Text = Details(path, file.IsFolder), FontSize = 10.5, Foreground = (Brush)Application.Current.FindResource("TextSubtle"),
        });
        return panel;
    }

    private static string? FirstLines(string path)
    {
        try
        {
            if (new FileInfo(path).Length > TextLimit * 16) return null;
            using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var lines = new List<string>();
            while (lines.Count < TextLines && reader.ReadLine() is { } line) lines.Add(line.Length > 90 ? line[..90] + "…" : line);
            return lines.Count == 0 ? "(vacío)" : string.Join("\n", lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Details(string path, bool isFolder)
    {
        try
        {
            if (isFolder)
            {
                var count = Directory.EnumerateFileSystemEntries(path).Take(1000).Count();
                return $"Carpeta · {(count >= 1000 ? "más de 1000" : count.ToString())} elementos";
            }
            var info = new FileInfo(path);
            return $"{Size(info.Length)} · modificado {info.LastWriteTime:d MMM yyyy, HH:mm}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB",
    };
}
