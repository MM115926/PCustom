using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ManagedShell.ShellFolders;
using ManagedShell.ShellFolders.Enums;
using PCustom.App.Diagnostics;
using PCustom.App.Dock;
using PCustom.App.Interop;
using PCustom.App.Launcher;
using PCustom.Core.Desk;
using PCustom.Core.Shell;

namespace PCustom.App.Desk;

/// <summary>
/// One box on the desktop: a real folder's files, in a card that stays under every window (and
/// over the desktop icons). Drag files in and out, double click opens, right click gives Windows'
/// own menu. Its title drags it; the corner resizes it; it folds to a capsule; boxes of a group
/// are tabs (the wheel or Ctrl+Tab switches). Holding Ctrl over a file shows a preview.
/// </summary>
internal sealed class BoxWindow : Window
{
    private const int WmWindowPosChanging = 0x0046;
    private const int WmMoving = 0x0216;
    private const int VkMenu = 0x12;
    private const uint SwpNoZOrder = 0x0004;
    private const int GwlpHwndParent = -8;
    private static readonly IntPtr HwndBottom = new(1);
    private const int VkControl = 0x11;
    private const double TitleHeight = 30;
    private const int DragThresholdPx = 5;
    private static readonly TimeSpan PreviewDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan CapsuleGrace = TimeSpan.FromMilliseconds(450);

    private readonly DeskHost _host;
    private readonly BoxSettings _leader;
    private readonly Border _card;
    private readonly DockPanel _titleBar = new() { Height = TitleHeight, Background = Brushes.Transparent, LastChildFill = true };
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _count = new() { FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
    private readonly TextBlock _fold = new()
    {
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(4, 0, 2, 0), Cursor = Cursors.Hand, ToolTip = "Plegar o desplegar",
    };
    private Panel _items = new WrapPanel { Margin = new Thickness(4, 2, 4, 4) };
    private readonly Canvas _bandLayer = new() { IsHitTestVisible = false };
    private readonly System.Windows.Shapes.Rectangle _band = new()
    {
        Visibility = Visibility.Collapsed, StrokeThickness = 1, RadiusX = 3, RadiusY = 3,
        Fill = Frozen(Color.FromArgb(0x30, 0x3D, 0x7E, 0xF0)), Stroke = Frozen(Color.FromArgb(0xAA, 0x3D, 0x7E, 0xF0)),
    };
    private Point? _bandFrom;
    private HashSet<string> _bandBase = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TextBlock> _names = new(StringComparer.OrdinalIgnoreCase);
    private bool _renaming;
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _empty = new()
    {
        FontSize = 11.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(16),
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
    };
    private readonly Grid _body = new() { Background = Brushes.Transparent, AllowDrop = true };
    private readonly Thumb _grip = new() { Width = 16, Height = 16, Cursor = Cursors.SizeNWSE, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
    private static readonly Duration FoldDuration = TimeSpan.FromMilliseconds(170);
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer _pointer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DockFlyout _preview = new();
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private IntPtr _hwnd;
    private ShellFolder? _folder;
    private string? _folderPath;
    private bool _peek;
    private DateTime _outsideSince = DateTime.MaxValue;
    private FrameworkElement? _hoverItem;
    private DateTime _hoverSince;
    private Point _pressAt;
    private FrameworkElement? _pressItem;
    private bool _busy;
    private bool _debugPreview;
    private ContextMenu? _lastMenu;

    public BoxWindow(DeskHost host, BoxSettings leader)
    {
        _host = host;
        _leader = leader;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Title = "PCustom Caja";
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Foreground = (Brush)Application.Current.FindResource("TextPrimary");
        _count.Foreground = _fold.Foreground = _empty.Foreground = (Brush)Application.Current.FindResource("TextSubtle");

        DockPanel.SetDock(_fold, System.Windows.Controls.Dock.Right);
        DockPanel.SetDock(_count, System.Windows.Controls.Dock.Right);
        _titleBar.Children.Add(_fold);
        _titleBar.Children.Add(_count);
        _titleBar.Children.Add(_tabs);
        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _items, Focusable = false,
        };
        _body.Children.Add(_scroll);
        _body.Children.Add(_empty);
        _bandLayer.Children.Add(_band);
        _body.Children.Add(_bandLayer);
        _grip.Style = (Style)Application.Current.FindResource("BoxGrip");
        _body.Children.Add(_grip);
        var layout = new DockPanel();
        DockPanel.SetDock(_titleBar, System.Windows.Controls.Dock.Top);
        layout.Children.Add(_titleBar);
        layout.Children.Add(_body);
        _card = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Child = layout, ClipToBounds = true,
        };
        Content = _card;
        _card.SizeChanged += (_, _) => ApplyLook();
        LocationChanged += (_, _) =>
        {
            if (_host.Cards.Panoramic && _host.Cards.Image is not null && Active.Image is null) ApplyLook();
        };

        _titleBar.MouseLeftButtonDown += OnTitleDown;
        _titleBar.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowBoxMenu(_titleBar);
        };
        _titleBar.MouseWheel += (_, e) =>
        {
            e.Handled = true;
            SwitchTab(e.Delta < 0 ? 1 : -1);
        };
        _fold.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            SetCollapsed(!_leader.Collapsed);
        };
        Opacity = 0;
        Loaded += (_, _) => BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
        _grip.DragDelta += OnGripDrag;
        _grip.DragCompleted += (_, _) => SaveSize();
        _body.MouseRightButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            e.Handled = true;
            ShowFolderMenu();
        };
        _body.MouseLeftButtonDown += OnBodyDown;
        _body.MouseMove += OnBodyMove;
        _body.MouseLeftButtonUp += (_, _) => EndBand();
        _body.LostMouseCapture += (_, _) => EndBand();
        _body.DragOver += OnDragOver;
        _body.Drop += OnDrop;
        KeyDown += OnKey;
        _refresh.Tick += (_, _) =>
        {
            _refresh.Stop();
            // Not under the name being typed; it renders once the rename ends.
            if (!_renaming) RenderItems();
        };
        _pointer.Tick += (_, _) => OnPointer();
        Focusable = true;
    }

    public string LeaderId => _leader.Id;

    public void SetShown(bool shown)
    {
        if (!shown) _preview.Dismiss();
        Visibility = shown ? Visibility.Visible : Visibility.Hidden;
    }

    /// <summary>The window on screen, in device pixels.</summary>
    public Native.RECT ScreenRect()
    {
        Native.GetWindowRect(_hwnd, out var r);
        return r;
    }

    private BoxSettings Active => BoxGroups.Active(_host.Desk.Boxes, _leader);

    // Folded as stored and not opened for a moment by the pointer.
    private bool IsFolded => _leader.Collapsed && !_peek;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_TOOLWINDOW));
        // Owned by the desktop window: Win+D (show desktop) leaves it in place.
        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero) Native.SetWindowLongPtr(_hwnd, GwlpHwndParent, progman);
        HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
        Refresh();
        _pointer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _pointer.Stop();
        _refresh.Stop();
        _preview.Close();
        CloseFolder();
        base.OnClosed(e);
    }

    /// <summary>Follows the settings: tabs, folder, size, place, look.</summary>
    public void Refresh()
    {
        if (_hwnd == IntPtr.Zero) return;
        _host.RestoreLayout(_leader);
        ApplyLook();
        RenderTabs();
        OpenFolder(Active.Folder);
        ApplyFold();
        Place();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmWindowPosChanging)
        {
            // Always at the bottom of the window stack, even when clicked.
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & SwpNoZOrder) == 0)
            {
                pos.hwndInsertAfter = HwndBottom;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        else if (msg == WmMoving && _host.Desk.Snap && (TaskbarNative.GetAsyncKeyState(VkMenu) & 0x8000) == 0)
        {
            var r = Marshal.PtrToStructure<Native.RECT>(lParam);
            if (SnapRect(ref r))
            {
                Marshal.StructureToPtr(r, lParam, false);
                handled = true;
                return new IntPtr(1);
            }
        }
        else if (msg == Native.WM_DISPLAYCHANGE || (msg == Native.WM_SETTINGCHANGE && wParam == Native.SPI_SETWORKAREA))
        {
            // Another set of monitors: back to where the box was for it.
            Dispatcher.InvokeAsync(() =>
            {
                if (_host.RestoreLayout(_leader)) ApplyFold();
                Place();
            });
        }
        return IntPtr.Zero;
    }

    // Magnetic edges: near another box or the screen's edge, the dragged box sticks to it (Alt drags freely).
    private bool SnapRect(ref Native.RECT r)
    {
        var w = r.Right - r.Left;
        var h = r.Bottom - r.Top;
        var cx = r.Left + w / 2;
        var cy = r.Top + Math.Min(h / 2, 15);
        var m = Monitors.Enumerate().FirstOrDefault(a => cx >= a.WorkArea.Left && cx < a.WorkArea.Right && cy >= a.WorkArea.Top && cy < a.WorkArea.Bottom);
        if (m is null) return false;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var wa = m.WorkArea;
        var (left, top) = BoxSnap.Snap(new BoxSnap.Rect(r.Left, r.Top, w, h),
            _host.OtherBoxRects(this).Select(o => new BoxSnap.Rect(o.Left, o.Top, o.Right - o.Left, o.Bottom - o.Top)),
            new BoxSnap.Rect(wa.Left, wa.Top, wa.Right - wa.Left, wa.Bottom - wa.Top), 14 * scale, 8 * scale);
        var x = (int)Math.Round(left);
        var y = (int)Math.Round(top);
        if (x == r.Left && y == r.Top) return false;
        (r.Left, r.Top, r.Right, r.Bottom) = (x, y, x + w, y + h);
        return true;
    }

    // ---- Tabs ----

    private void RenderTabs()
    {
        _tabs.Children.Clear();
        var tabs = BoxGroups.Tabs(_host.Desk.Boxes, _leader);
        var active = Active;
        foreach (var box in tabs)
        {
            var on = box.Id == active.Id;
            var tab = new TextBlock
            {
                Text = box.Title, FontSize = 12, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                Opacity = on || tabs.Count == 1 ? 1 : 0.55, Margin = new Thickness(10, 0, tabs.Count > 1 ? 2 : 0, 0),
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = tabs.Count > 1 ? 120 : 400, Tag = box, Background = Brushes.Transparent,
            };
            if (tabs.Count > 1) tab.MouseLeftButtonUp += (_, e) =>
            {
                if (_draggedTitle) return;
                e.Handled = true;
                ShowTab((BoxSettings)((FrameworkElement)e.Source).Tag);
            };
            _tabs.Children.Add(tab);
        }
    }

    private void ShowTab(BoxSettings box)
    {
        if (_leader.ActiveTab == box.Id) return;
        _leader.ActiveTab = box.Id;
        _selected.Clear();
        _host.Save();
        RenderTabs();
        OpenFolder(box.Folder);
    }

    private void SwitchTab(int step)
    {
        var tabs = BoxGroups.Tabs(_host.Desk.Boxes, _leader);
        if (tabs.Count < 2) return;
        var i = tabs.ToList().FindIndex(b => b.Id == Active.Id);
        ShowTab(tabs[((i + step) % tabs.Count + tabs.Count) % tabs.Count]);
    }

    // ---- Folder contents ----

    private void OpenFolder(string path)
    {
        if (path == _folderPath && _folder is not null) return;
        CloseFolder();
        _folderPath = path;
        if (!Directory.Exists(path))
        {
            RenderItems();
            return;
        }
        try
        {
            _folder = new ShellFolder(path, _hwnd, true, true);
            ((INotifyCollectionChanged)_folder.Files).CollectionChanged += OnFilesChanged;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Log.Error($"desk: open {path}", ex);
            _folder = null;
        }
        RenderItems();
    }

    private void CloseFolder()
    {
        if (_folder is null) return;
        ((INotifyCollectionChanged)_folder.Files).CollectionChanged -= OnFilesChanged;
        _folder.Dispose();
        _folder = null;
    }

    private void OnFilesChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.InvokeAsync(() =>
        {
            _refresh.Stop();
            _refresh.Start();
        });

    // The box's files in its order, without what its filter leaves out.
    private List<(ShellFile File, BoxEntry Entry)> Files()
    {
        if (_folder is null) return new();
        var box = Active;
        var all = _folder.Files.ToList().Where(f => f is not null).Select(f => (File: f, Entry: EntryOf(f))).ToList();
        return BoxOrder.Arrange(all, x => x.Entry, box.Sort, box.SortDescending, box.Filter, DateTime.Now);
    }

    private static BoxEntry EntryOf(ShellFile f)
    {
        try
        {
            if (f.IsFolder) return new BoxEntry(Path.GetFileName(f.Path), true, Directory.GetLastWriteTime(f.Path), 0);
            var info = new FileInfo(f.Path);
            return new BoxEntry(info.Name, false, info.LastWriteTime, info.Exists ? info.Length : 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new BoxEntry(f.DisplayName, f.IsFolder, DateTime.MinValue, 0);
        }
    }

    private void RenderItems()
    {
        var box = Active;
        Panel panel = box.ListView ? new StackPanel { Margin = new Thickness(4, 2, 4, 4) } : new WrapPanel { Margin = new Thickness(4, 2, 4, 4) };
        _names.Clear();
        _hoverItem = null;
        var files = Files();
        var icon = box.IconSize;
        foreach (var (file, entry) in files) panel.Children.Add(box.ListView ? RowFor(file, entry) : ItemFor(file, icon));
        _items = panel;
        _scroll.Content = panel;
        _selected.RemoveWhere(p => files.All(f => !string.Equals(f.File.Path, p, StringComparison.OrdinalIgnoreCase)));
        Highlight();
        var total = _folder?.Files.Count ?? 0;
        _count.Text = files.Count == 0 ? "" : files.Count.ToString();
        _empty.Text = !Directory.Exists(_folderPath ?? "") ? "No se encuentra la carpeta.\nClic derecho en el título para cambiarla."
            : files.Count > 0 ? ""
            : total > 0 ? box.Filter == BoxFilter.Today ? "Nada de hoy todavía" : "Nada de esta semana"
            : "Arrastra archivos aquí";
        _empty.Visibility = _empty.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // One line of the list view: icon, name, date, size.
    private FrameworkElement RowFor(ShellFile file, BoxEntry entry)
    {
        var subtle = (Brush)Application.Current.FindResource("TextSubtle");
        var image = new Image { Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        image.SetBinding(Image.SourceProperty, new Binding(nameof(ShellItem.SmallIcon)) { Source = file, Mode = BindingMode.OneWay });
        var name = new TextBlock { Text = file.DisplayName, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var when = new TextBlock
        {
            Text = entry.Modified == DateTime.MinValue ? "" : When(entry.Modified), FontSize = 10.5, Foreground = subtle,
            Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        var size = new TextBlock
        {
            Text = entry.IsFolder ? "" : BoxOrder.Size(entry.Size), FontSize = 10.5, Foreground = subtle, MinWidth = 50,
            TextAlignment = TextAlignment.Right, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(name, 1);
        Grid.SetColumn(when, 2);
        Grid.SetColumn(size, 3);
        grid.Children.Add(image);
        grid.Children.Add(name);
        grid.Children.Add(when);
        grid.Children.Add(size);
        var item = new Border
        {
            Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(2, 1, 2, 1), CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent, Child = grid, Tag = file,
        };
        _names[file.Path] = name;
        Hook(item, file);
        return item;
    }

    private static string When(DateTime t)
    {
        var es = System.Globalization.CultureInfo.GetCultureInfo("es-ES");
        if (t.Date == DateTime.Today) return t.ToString("HH:mm", es);
        if (t.Date == DateTime.Today.AddDays(-1)) return "ayer " + t.ToString("HH:mm", es);
        return t.Year == DateTime.Today.Year ? t.ToString("d MMM", es) : t.ToString("dd/MM/yy", es);
    }

    private FrameworkElement ItemFor(ShellFile file, double icon)
    {
        var image = new Image { Width = icon, Height = icon, Stretch = Stretch.Uniform };
        image.SetBinding(Image.SourceProperty, new Binding(icon <= 32 ? nameof(ShellItem.LargeIcon) : icon <= 48 ? nameof(ShellItem.ExtraLargeIcon) : nameof(ShellItem.JumboIcon)) { Source = file, Mode = BindingMode.OneWay });
        var name = new TextBlock
        {
            Text = file.DisplayName, FontSize = 11, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 30, Margin = new Thickness(0, 3, 0, 0),
        };
        var stack = new StackPanel();
        stack.Children.Add(image);
        stack.Children.Add(name);
        var item = new Border
        {
            Width = icon + 36, Padding = new Thickness(4), Margin = new Thickness(2), CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent, Child = stack, Tag = file, ToolTip = null,
        };
        _names[file.Path] = name;
        Hook(item, file);
        return item;
    }

    private void Hook(Border item, ShellFile file)
    {
        item.MouseEnter += (_, _) =>
        {
            _hoverItem = item;
            _hoverSince = DateTime.Now;
            if (!_selected.Contains(file.Path)) item.Background = HoverFill;
        };
        item.MouseLeave += (_, _) =>
        {
            if (_hoverItem == item) _hoverItem = null;
            _preview.Dismiss();
            item.Background = _selected.Contains(file.Path) ? SelectedFill : Brushes.Transparent;
        };
        item.MouseLeftButtonDown += OnItemDown;
        item.MouseMove += OnItemMove;
        item.MouseLeftButtonUp += (_, _) => _pressItem = null;
        item.MouseRightButtonUp += OnItemRightClick;
    }

    // ---- Rubber-band selection on the empty part of the box ----

    private void OnBodyDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled) return;
        TakeKeyboard();
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) _selected.Clear();
        Highlight();
        _bandBase = new HashSet<string>(_selected, StringComparer.OrdinalIgnoreCase);
        _bandFrom = e.GetPosition(_body);
        _body.CaptureMouse();
        e.Handled = true;
    }

    private void OnBodyMove(object sender, MouseEventArgs e)
    {
        if (_bandFrom is not { } from || e.LeftButton != MouseButtonState.Pressed) return;
        var to = e.GetPosition(_body);
        if (_band.Visibility != Visibility.Visible && Math.Abs(to.X - from.X) < DragThresholdPx && Math.Abs(to.Y - from.Y) < DragThresholdPx) return;
        var rect = new Rect(from, to);
        Canvas.SetLeft(_band, rect.X);
        Canvas.SetTop(_band, rect.Y);
        _band.Width = rect.Width;
        _band.Height = rect.Height;
        _band.Visibility = Visibility.Visible;
        _selected.Clear();
        _selected.UnionWith(_bandBase);
        foreach (FrameworkElement item in _items.Children)
        {
            var bounds = item.TransformToAncestor(_body).TransformBounds(new Rect(item.RenderSize));
            if (bounds.IntersectsWith(rect)) _selected.Add(((ShellFile)item.Tag).Path);
        }
        Highlight();
    }

    private void EndBand()
    {
        _bandFrom = null;
        _band.Visibility = Visibility.Collapsed;
        if (_body.IsMouseCaptured) _body.ReleaseMouseCapture();
    }

    private static readonly Brush HoverFill = Frozen(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
    private static readonly Brush SelectedFill = Frozen(Color.FromArgb(0x44, 0x3D, 0x7E, 0xF0));

    private void Highlight()
    {
        foreach (FrameworkElement item in _items.Children)
        {
            var path = ((ShellFile)item.Tag).Path;
            ((Border)item).Background = _selected.Contains(path) ? SelectedFill : item == _hoverItem ? HoverFill : Brushes.Transparent;
        }
    }

    private List<ShellFile> SelectedFiles() =>
        _items.Children.OfType<FrameworkElement>().Select(i => (ShellFile)i.Tag).Where(f => _selected.Contains(f.Path)).ToList();

    // ---- Items: select, open, drag out, menu ----

    private void OnItemDown(object sender, MouseButtonEventArgs e)
    {
        var item = (FrameworkElement)sender;
        var file = (ShellFile)item.Tag;
        e.Handled = true;
        TakeKeyboard();
        _preview.Dismiss();
        if (e.ClickCount == 2)
        {
            Open(file.Path);
            return;
        }
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            if (!_selected.Remove(file.Path)) _selected.Add(file.Path);
        }
        else if (!_selected.Contains(file.Path))
        {
            _selected.Clear();
            _selected.Add(file.Path);
        }
        Highlight();
        _pressItem = item;
        _pressAt = e.GetPosition(this);
    }

    private void OnItemMove(object sender, MouseEventArgs e)
    {
        if (_pressItem is null || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - _pressAt;
        if (Math.Abs(d.X) < DragThresholdPx && Math.Abs(d.Y) < DragThresholdPx) return;
        var paths = SelectedFiles().Select(f => f.Path).ToArray();
        _pressItem = null;
        if (paths.Length == 0) return;
        _preview.Dismiss();
        _busy = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, paths);
            DragDrop.DoDragDrop(this, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (COMException ex)
        {
            Log.Error("desk: drag out", ex);
        }
        finally
        {
            _busy = false;
        }
    }

    private void OnItemRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var file = (ShellFile)((FrameworkElement)sender).Tag;
        if (!_selected.Contains(file.Path))
        {
            _selected.Clear();
            _selected.Add(file.Path);
            Highlight();
        }
        var files = SelectedFiles();
        if (_folder is null || files.Count == 0) return;
        _preview.Dismiss();
        _busy = true;
        try
        {
            // Windows' own menu (open with, send to, the apps' entries…); rename is done here.
            _ = new ShellItemContextMenu(files.Cast<ShellItem>().ToArray(), _folder, _hwnd, (verb, items, _) =>
            {
                if (verb != CommonContextMenuVerb.Rename) return false;
                Dispatcher.InvokeAsync(() => Rename(items.FirstOrDefault()?.Path));
                return true;
            }, true);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            Log.Error("desk: item menu", ex);
        }
        finally
        {
            _busy = false;
        }
    }

    private static void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("desk: open item", ex);
        }
    }

    // In place, over the item's name: Enter or a click elsewhere keeps it, Esc leaves it as it was.
    private void Rename(string? path)
    {
        if (path is null || _renaming || !_names.TryGetValue(path, out var label) || label.Parent is not Panel holder) return;
        var isFolder = Directory.Exists(path);
        var current = Path.GetFileName(path);
        var edit = new TextBox
        {
            Text = current, FontSize = label.FontSize, Padding = new Thickness(1), BorderThickness = new Thickness(1),
            Background = Frozen(Color.FromRgb(0x2B, 0x2B, 0x30)), Foreground = Brushes.White, CaretBrush = Brushes.White,
            BorderBrush = Frozen(Color.FromRgb(0x3D, 0x7E, 0xF0)), SelectionBrush = Frozen(Color.FromRgb(0x3D, 0x7E, 0xF0)),
            TextWrapping = label.TextWrapping, TextAlignment = label.TextAlignment, Margin = label.Margin, MaxHeight = 60,
        };
        Grid.SetColumn(edit, Grid.GetColumn(label));
        holder.Children.Insert(holder.Children.IndexOf(label) + 1, edit);
        label.Visibility = Visibility.Collapsed;
        _renaming = true;
        _preview.Dismiss();
        var done = false;
        void Finish(bool keep)
        {
            if (done) return;
            done = true;
            var name = edit.Text.Trim();
            holder.Children.Remove(edit);
            label.Visibility = Visibility.Visible;
            _renaming = false;
            if (keep && name.Length > 0 && name != current) Move(path, name, isFolder);
            _refresh.Stop();
            _refresh.Start();
        }
        edit.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Finish(true);
            else if (e.Key == Key.Escape) Finish(false);
            else return;
            e.Handled = true;
            TakeKeyboard();
        };
        edit.LostKeyboardFocus += (_, _) => Finish(true);
        TakeKeyboard();
        Dispatcher.InvokeAsync(() =>
        {
            if (done) return;
            edit.Focus();
            Keyboard.Focus(edit);
            edit.Select(0, isFolder ? current.Length : Path.GetFileNameWithoutExtension(current).Length);
        }, DispatcherPriority.Input);
    }

    private void Move(string path, string name, bool isFolder)
    {
        var target = Path.Combine(Path.GetDirectoryName(path)!, name);
        try
        {
            if (isFolder) Directory.Move(path, target);
            else File.Move(path, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            DarkDialog.Inform(this, "No se pudo cambiar el nombre", ex.Message);
        }
    }

    // A click makes the box the active window, so Delete, Enter, F2 and Ctrl+C/X/V/A reach it
    // (it still stays under every other window).
    private void TakeKeyboard()
    {
        if (!IsActive) Activate();
        Focus();
        Keyboard.Focus(this);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (ctrl && e.Key == Key.Tab)
        {
            SwitchTab((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1);
            e.Handled = true;
            return;
        }
        var files = SelectedFiles();
        switch (e.Key)
        {
            case Key.Enter when files.Count > 0:
                foreach (var f in files) Open(f.Path);
                break;
            case Key.F2 when files.Count == 1:
                Rename(files[0].Path);
                break;
            case Key.Delete when files.Count > 0:
                DeskFiles.Recycle(files.Select(f => f.Path));
                break;
            case Key.A when ctrl:
                foreach (var f in Files()) _selected.Add(f.File.Path);
                Highlight();
                break;
            case Key.C when ctrl && files.Count > 0:
                DeskFiles.ToClipboard(files.Select(f => f.Path), cut: false);
                break;
            case Key.X when ctrl && files.Count > 0:
                DeskFiles.ToClipboard(files.Select(f => f.Path), cut: true);
                break;
            case Key.V when ctrl && Directory.Exists(_folderPath ?? ""):
                DeskFiles.Paste(_folderPath!);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // ---- Drop in ----

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DeskFiles.DropEffect(e, _folderPath);
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_folderPath is null || !Directory.Exists(_folderPath) || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        var effect = DeskFiles.DropEffect(e, _folderPath);
        if (effect == DragDropEffects.None) return;
        DeskFiles.Transfer(paths, _folderPath, effect == DragDropEffects.Move);
    }

    // ---- Menus ----

    private void ShowFolderMenu()
    {
        var menu = new ContextMenu();
        if (Directory.Exists(_folderPath ?? ""))
        {
            if (DeskFiles.CanPaste()) menu.Items.Add(Item("Pegar", () => DeskFiles.Paste(_folderPath!)));
            menu.Items.Add(Item("Nueva carpeta", () => DeskFiles.NewFolder(_folderPath!)));
            menu.Items.Add(Item("Nueva caja…", NewBox));
            menu.Items.Add(Item("Abrir la carpeta", () => Open(_folderPath!)));
            menu.Items.Add(new Separator());
        }
        AddBoxItems(menu);
        Present(menu, _body);
    }

    private void ShowBoxMenu(UIElement over)
    {
        var menu = new ContextMenu();
        AddBoxItems(menu);
        Present(menu, over);
    }

    private void AddBoxItems(ContextMenu menu)
    {
        var box = Active;
        var boxes = _host.Desk.Boxes;
        var tabs = BoxGroups.Tabs(boxes, _leader);
        menu.Items.Add(Item("Cambiar nombre…", () =>
        {
            _busy = true;
            var title = TextPrompt.Ask(this, "Nombre de la caja", box.Title, box.Title.Length);
            _busy = false;
            if (string.IsNullOrWhiteSpace(title)) return;
            box.Title = title.Trim();
            _host.Changed();
        }));
        menu.Items.Add(Item(_leader.Collapsed ? "Desplegar" : "Plegar (cápsula)", () => SetCollapsed(!_leader.Collapsed)));
        var icons = new MenuItem { Header = "Tamaño de los iconos" };
        foreach (var (label, size) in new[] { ("Pequeños", 32.0), ("Medianos", 48.0), ("Grandes", 72.0) })
        {
            var choice = Item(label, () =>
            {
                box.IconSize = size;
                _host.Save();
                RenderItems();
            });
            choice.IsChecked = Math.Abs(box.IconSize - size) < 1;
            icons.Items.Add(choice);
        }
        menu.Items.Add(icons);
        var shape = new MenuItem { Header = "Forma" };
        foreach (var (label, ratio) in new[] { ("Cuadrada", 1.0), ("Ancha", 1.8), ("Alta", 1 / 1.5) })
        {
            var choice = Item(label, () => SetShape(ratio));
            choice.IsChecked = Math.Abs(_leader.Width / Math.Max(1, _leader.Height) - ratio) < 0.08;
            shape.Items.Add(choice);
        }
        menu.Items.Add(shape);
        var sort = new MenuItem { Header = "Ordenar por" };
        foreach (var (label, key) in new[] { ("Nombre", BoxSort.Name), ("Fecha de modificación", BoxSort.Date), ("Tipo", BoxSort.Type), ("Tamaño", BoxSort.Size) })
        {
            var choice = Item(label, () =>
            {
                box.Sort = key;
                SaveView();
            });
            choice.IsChecked = box.Sort == key;
            sort.Items.Add(choice);
        }
        sort.Items.Add(new Separator());
        var descending = Item("Al revés", () =>
        {
            box.SortDescending = !box.SortDescending;
            SaveView();
        });
        descending.IsChecked = box.SortDescending;
        sort.Items.Add(descending);
        menu.Items.Add(sort);
        var view = new MenuItem { Header = "Vista" };
        foreach (var (label, list) in new[] { ("Iconos", false), ("Lista", true) })
        {
            var choice = Item(label, () =>
            {
                box.ListView = list;
                SaveView();
            });
            choice.IsChecked = box.ListView == list;
            view.Items.Add(choice);
        }
        menu.Items.Add(view);
        var show = new MenuItem { Header = "Mostrar" };
        foreach (var (label, filter) in new[] { ("Todo", BoxFilter.All), ("Solo lo de hoy", BoxFilter.Today), ("Lo de los últimos 7 días", BoxFilter.Week) })
        {
            var choice = Item(label, () =>
            {
                box.Filter = filter;
                SaveView();
            });
            choice.IsChecked = box.Filter == filter;
            show.Items.Add(choice);
        }
        menu.Items.Add(show);
        menu.Items.Add(Item("Reglas…", () =>
        {
            _busy = true;
            RulesWindow.Edit(this, _host, box);
            _busy = false;
        }));
        var active = Active;
        menu.Items.Add(Item("Imagen de fondo…", () =>
        {
            if (PCustom.App.Shell.CardLook.ChoosePicture(null) is not { } picture) return;
            active.Image = picture;
            _host.Save();
            ApplyLook();
        }));
        if (active.Image is not null)
            menu.Items.Add(Item("Quitar la imagen de fondo", () =>
            {
                active.Image = null;
                _host.Save();
                ApplyLook();
            }));
        var others = BoxGroups.Leaders(boxes).Where(b => b.Id != _leader.Id).ToList();
        if (others.Count > 0)
        {
            var join = new MenuItem { Header = "Agrupar con" };
            foreach (var other in others)
                join.Items.Add(Item(string.Join(" · ", BoxGroups.Tabs(boxes, other).Select(b => b.Title)), () =>
                {
                    BoxGroups.Join(boxes, _leader, other);
                    _host.Changed();
                }));
            menu.Items.Add(join);
        }
        if (tabs.Count > 1)
        {
            menu.Items.Add(Item($"Sacar «{box.Title}» del grupo", () =>
            {
                BoxGroups.Leave(boxes, box);
                _host.Changed();
            }));
            menu.Items.Add(Item("Deshacer el grupo", () =>
            {
                BoxGroups.Dissolve(boxes, _leader);
                _host.Changed();
            }));
        }
        menu.Items.Add(Item("Cambiar la carpeta…", () => _host.ChooseFolder(box, this)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Nueva caja…", NewBox));
        var special = new MenuItem { Header = "Nueva caja especial" };
        foreach (var (title, folder, filter) in DeskHost.Specials())
        {
            var choice = Item(title, () =>
            {
                _host.SpecialBox(title, folder, filter);
                _host.Changed();
            });
            choice.IsEnabled = Directory.Exists(folder);
            special.Items.Add(choice);
        }
        menu.Items.Add(special);
        menu.Items.Add(Item("Nueva nota", () =>
        {
            Native.GetCursorPos(out var p);
            _host.NewNote(p.X, p.Y);
        }));
        menu.Items.Add(Item("Quitar la caja", () =>
        {
            var note = box.Managed ? $"Sus archivos no se borran: se quedan en\n{box.Folder}" : "La carpeta y sus archivos no se tocan.";
            _busy = true;
            var remove = DarkDialog.Confirm(this, $"¿Quitar la caja «{box.Title}»?", note, "Quitar", danger: true);
            _busy = false;
            if (remove) _host.Remove(box);
        }));
    }

    private void Present(ContextMenu menu, UIElement over)
    {
        _busy = true;
        _preview.Dismiss();
        Dress(menu);
        _lastMenu = menu;
        menu.PlacementTarget = over;
        menu.Placement = PlacementMode.MousePoint;
        menu.Closed += (_, _) => _busy = false;
        menu.IsOpen = true;
    }

    // The dark card style, all the way down the submenus.
    internal static void Dress(ItemsControl menu)
    {
        if (menu is ContextMenu context) context.Style = (Style)Application.Current.FindResource("CardMenu");
        foreach (var child in menu.Items)
        {
            if (child is Separator separator) separator.Style = (Style)Application.Current.FindResource("CardSeparator");
            else if (child is MenuItem item)
            {
                item.Style = (Style)Application.Current.FindResource("CardMenuItem");
                Dress(item);
            }
        }
    }

    private void SaveView()
    {
        _host.Save();
        RenderItems();
    }

    private void NewBox()
    {
        _busy = true;
        var title = TextPrompt.Ask(this, "Nueva caja", "Caja", 4);
        _busy = false;
        if (string.IsNullOrWhiteSpace(title)) return;
        try
        {
            _host.NewBox(title.Trim());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DarkDialog.Inform(this, "No se pudo crear la carpeta de la caja", ex.Message);
            return;
        }
        _host.Changed();
    }

    // Same area, new proportions (width / height).
    private void SetShape(double ratio)
    {
        var area = _leader.Width * _leader.Height;
        var w = Math.Clamp(Math.Sqrt(area * ratio), BoxSettings.MinWidth, BoxSettings.MaxSide);
        var h = Math.Clamp(w / ratio, BoxSettings.MinHeight, BoxSettings.MaxSide);
        _leader.Width = Math.Round(w);
        _leader.Height = Math.Round(h);
        _leader.Collapsed = false;
        _host.RememberLayout(_leader);
        _peek = false;
        ApplyFold();
    }

    private static MenuItem Item(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    // ---- Move, size, fold ----

    private bool _draggedTitle;

    private void OnTitleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Source == _fold) return;
        e.Handled = true;
        Focus();
        if (_host.Desk.CapsuleOpen == CapsuleOpen.Click && _leader.Collapsed && e.ClickCount == 1)
        {
            // Click mode: a click without moving opens or closes the capsule.
            Native.GetWindowRect(_hwnd, out var before);
            _draggedTitle = false;
            _busy = true;
            DragMove();
            _busy = false;
            Native.GetWindowRect(_hwnd, out var after);
            if (before.Left == after.Left && before.Top == after.Top)
            {
                _peek = !_peek;
                ApplyFold();
                return;
            }
            SaveSpot();
            return;
        }
        if (e.ClickCount == 2)
        {
            SetCollapsed(!_leader.Collapsed);
            return;
        }
        Native.GetWindowRect(_hwnd, out var start);
        _busy = true;
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
        }
        _busy = false;
        Native.GetWindowRect(_hwnd, out var end);
        _draggedTitle = start.Left != end.Left || start.Top != end.Top;
        if (_draggedTitle) SaveSpot();
        Dispatcher.InvokeAsync(() => _draggedTitle = false, DispatcherPriority.Background);
    }

    private void OnGripDrag(object sender, DragDeltaEventArgs e)
    {
        Width = Math.Clamp(Width + e.HorizontalChange, BoxSettings.MinWidth, BoxSettings.MaxSide);
        Height = Math.Clamp(Height + e.VerticalChange, BoxSettings.MinHeight, BoxSettings.MaxSide);
    }

    private void SaveSize()
    {
        _leader.Width = Math.Round(Width);
        _leader.Height = Math.Round(Height);
        _host.RememberLayout(_leader);
    }

    private void SetCollapsed(bool collapsed)
    {
        _leader.Collapsed = collapsed;
        _peek = false;
        _host.Save();
        ApplyFold();
    }

    private void ApplyFold()
    {
        var folded = IsFolded;
        _fold.Text = folded ? "" : "";
        var width = folded ? Math.Min(_leader.Width, Math.Max(150, _tabs.DesiredSize.Width + 70)) : _leader.Width;
        var height = folded ? TitleHeight + 2 : _leader.Height;
        if (folded) _preview.Dismiss();
        if (!folded) _body.Visibility = Visibility.Visible;
        if (!IsLoaded || !IsVisible)
        {
            _body.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
            Width = width;
            Height = height;
            return;
        }
        Animate(WidthProperty, width, null);
        Animate(HeightProperty, height, () =>
        {
            if (IsFolded) _body.Visibility = Visibility.Collapsed;
        });
    }

    // A short eased slide to the new size; the final value is then kept for real.
    private void Animate(DependencyProperty property, double to, Action? done)
    {
        var from = (double)GetValue(property);
        BeginAnimation(property, null);
        if (double.IsNaN(from) || Math.Abs(from - to) < 0.5)
        {
            SetValue(property, to);
            done?.Invoke();
            return;
        }
        var animation = new DoubleAnimation(from, to, FoldDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop,
        };
        // The window writes its live size back into Width and Height while the other one animates,
        // so the final value is set again once this one ends.
        animation.Completed += (_, _) =>
        {
            BeginAnimation(property, null);
            SetValue(property, to);
            done?.Invoke();
        };
        SetValue(property, to);
        BeginAnimation(property, animation);
    }

    private void ApplyLook()
    {
        if (_hwnd != IntPtr.Zero) DeskLook.Apply(_card, Active, _host.Cards, _hwnd);
    }

    private void Place()
    {
        var monitors = Monitors.Enumerate();
        if (monitors.Count == 0) return;
        var wa = EdgePlacement.ResolveMonitor(_leader.Monitor, monitors).WorkArea;
        var x = wa.Left + (int)Math.Round(_leader.X * (wa.Right - wa.Left));
        var y = wa.Top + (int)Math.Round(_leader.Y * (wa.Bottom - wa.Top));
        Native.SetWindowPos(_hwnd, HwndBottom, x, y, 0, 0, Native.SWP_NOACTIVATE | 0x0001);
    }

    private void SaveSpot()
    {
        Native.GetWindowRect(_hwnd, out var r);
        var monitors = Monitors.Enumerate();
        if (monitors.Count == 0) return;
        var cx = r.Left + 20;
        var cy = r.Top + 10;
        var m = monitors.FirstOrDefault(a => cx >= a.WorkArea.Left && cx < a.WorkArea.Right && cy >= a.WorkArea.Top && cy < a.WorkArea.Bottom)
                ?? EdgePlacement.ResolveMonitor(null, monitors);
        var wa = m.WorkArea;
        _leader.Monitor = m.DeviceName;
        _leader.X = Math.Clamp((r.Left - wa.Left) / (double)Math.Max(1, wa.Right - wa.Left), 0, 0.98);
        _leader.Y = Math.Clamp((r.Top - wa.Top) / (double)Math.Max(1, wa.Bottom - wa.Top), 0, 0.98);
        _host.RememberLayout(_leader);
    }

    // ---- Pointer: capsule opening on hover, preview with Ctrl ----

    private void OnPointer()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        Native.GetCursorPos(out var p);
        Native.GetWindowRect(_hwnd, out var r);
        var inside = p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
        if (_leader.Collapsed && _host.Desk.CapsuleOpen == CapsuleOpen.Hover)
        {
            if (inside && !_peek)
            {
                _peek = true;
                ApplyFold();
            }
            if (inside || _busy) _outsideSince = DateTime.MaxValue;
            else if (_peek && _outsideSince == DateTime.MaxValue) _outsideSince = DateTime.Now;
            else if (_peek && DateTime.Now - _outsideSince > CapsuleGrace)
            {
                _peek = false;
                _outsideSince = DateTime.MaxValue;
                ApplyFold();
            }
        }

        // Agent checks without the pointer: preview the Nth file of the first box.
        if (DebugFlags.Consume($"desk-preview-{_leader.Id}") && _items.Children.Count > 0)
        {
            var first = (FrameworkElement)_items.Children[Math.Min(DebugFlags.Consume($"desk-preview-next-{_leader.Id}") ? 2 : 1, _items.Children.Count - 1)];
            _preview.Body = FilePreview.For((ShellFile)first.Tag);
            _preview.Present(first);
            _debugPreview = true;
            return;
        }
        if (DebugFlags.Consume($"desk-snap-{_leader.Id}"))
        {
            DebugSnap.Save(_card, $"box-{_leader.Id}");
            Log.Info(FormattableString.Invariant($"desk debug: box {ActualWidth:0}x{ActualHeight:0}"));
        }
        if (DebugFlags.Consume($"desk-menu-{_leader.Id}")) ShowBoxMenu(_titleBar);
        if (DebugFlags.Consume($"desk-folder-menu-{_leader.Id}")) ShowFolderMenu();
        if (DebugFlags.Consume($"desk-menu-snap-{_leader.Id}") && _lastMenu is { IsOpen: true } open) DebugSnap.Save(open, $"menu-{_leader.Id}");
        if (DebugFlags.Consume($"desk-menu-close-{_leader.Id}") && _lastMenu is not null) _lastMenu.IsOpen = false;
        if (DebugFlags.Consume($"desk-fold-{_leader.Id}")) SetCollapsed(!_leader.Collapsed);
        if (DebugFlags.Consume($"desk-list-{_leader.Id}"))
        {
            Active.ListView = !Active.ListView;
            SaveView();
        }
        if (DebugFlags.Consume($"desk-rename-{_leader.Id}") && _items.Children.Count > 0)
            Rename(((ShellFile)((FrameworkElement)_items.Children[0]).Tag).Path);
        if (DebugFlags.Consume($"desk-rename-cancel-{_leader.Id}")) TakeKeyboard();
        if (DebugFlags.Consume($"desk-rules-{_leader.Id}")) RulesWindow.Edit(this, _host, Active);
        if (DebugFlags.Consume($"desk-preview-hide-{_leader.Id}"))
        {
            _debugPreview = false;
            _preview.Dismiss();
        }
        var ctrl = (TaskbarNative.GetAsyncKeyState(VkControl) & 0x8000) != 0;
        if (_debugPreview) return;
        if (!ctrl || _hoverItem is null || _busy || !inside)
        {
            if (_preview.Showing) _preview.Dismiss();
            if (!ctrl) _hoverSince = DateTime.Now;
            return;
        }
        if (_preview.Showing || DateTime.Now - _hoverSince < PreviewDelay) return;
        var file = (ShellFile)_hoverItem.Tag;
        _preview.Body = FilePreview.For(file);
        _preview.Present(_hoverItem);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
