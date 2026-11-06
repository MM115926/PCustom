using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.App.Dock;
using PCustom.App.Interop;
using PCustom.App.Shell;
using PCustom.Core.Desk;
using PCustom.Core.Shell;

namespace PCustom.App.Desk;

/// <summary>
/// A sticky note on the desktop, in the cards' style: it stays under every window like the boxes,
/// its top strip drags it, the corner resizes it, and what you type is kept as you go.
/// </summary>
internal sealed class NoteWindow : Window
{
    private const int WmWindowPosChanging = 0x0046;
    private const uint SwpNoZOrder = 0x0004;
    private const int GwlpHwndParent = -8;
    private static readonly IntPtr HwndBottom = new(1);
    private const double StripHeight = 22;

    private readonly DeskHost _host;
    private readonly NoteSettings _note;
    private readonly Border _card;
    private readonly Ellipse _dot = new() { Width = 10, Height = 10, Margin = new Thickness(10, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = "Cambiar el color" };
    private readonly TextBlock _more = new()
    {
        Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11,
        Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "Opciones",
    };
    private readonly DockPanel _strip = new() { Height = StripHeight, Background = Brushes.Transparent, LastChildFill = false };
    private readonly TextBox _text = new()
    {
        AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0),
        Background = Brushes.Transparent, Padding = new Thickness(10, 0, 10, 10), CaretBrush = Brushes.White,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
    private readonly Thumb _grip = new() { Width = 16, Height = 16, Cursor = Cursors.SizeNWSE, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly DispatcherTimer _debug = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private IntPtr _hwnd;
    private ContextMenu? _lastMenu;

    public NoteWindow(DeskHost host, NoteSettings note)
    {
        _host = host;
        _note = note;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Title = "PCustom Nota";
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        var primary = (Brush)Application.Current.FindResource("TextPrimary");
        Foreground = _text.Foreground = primary;
        _more.Foreground = (Brush)Application.Current.FindResource("TextSubtle");
        _text.SelectionBrush = new SolidColorBrush(Color.FromRgb(0x3D, 0x7E, 0xF0));
        _text.Text = note.Text;

        DockPanel.SetDock(_dot, System.Windows.Controls.Dock.Left);
        DockPanel.SetDock(_more, System.Windows.Controls.Dock.Right);
        _strip.Children.Add(_dot);
        _strip.Children.Add(_more);
        var body = new Grid();
        body.Children.Add(_text);
        _grip.Style = (Style)Application.Current.FindResource("BoxGrip");
        body.Children.Add(_grip);
        var layout = new DockPanel();
        DockPanel.SetDock(_strip, System.Windows.Controls.Dock.Top);
        layout.Children.Add(_strip);
        layout.Children.Add(body);
        _card = new Border { BorderThickness = new Thickness(1), Child = layout, ClipToBounds = true };
        Content = _card;
        _card.SizeChanged += (_, _) => ApplyLook();

        _strip.MouseLeftButtonDown += OnStripDown;
        _strip.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowMenu(_strip);
        };
        _more.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowMenu(_more);
        };
        _dot.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            SetColor((_note.Color + 1) % NoteSettings.Colors.Length);
        };
        _text.PreviewMouseLeftButtonDown += (_, _) => TakeKeyboard();
        _text.TextChanged += (_, _) =>
        {
            _save.Stop();
            _save.Start();
        };
        _text.ContextMenu = TextMenu();
        _save.Tick += (_, _) => SaveText();
        _grip.DragDelta += (_, e) =>
        {
            Width = Math.Clamp(Width + e.HorizontalChange, NoteSettings.MinSide, NoteSettings.MaxSide);
            Height = Math.Clamp(Height + e.VerticalChange, NoteSettings.MinSide, NoteSettings.MaxSide);
        };
        _grip.DragCompleted += (_, _) =>
        {
            _note.Width = Math.Round(Width);
            _note.Height = Math.Round(Height);
            _host.Save();
        };
        _debug.Tick += (_, _) => OnDebug();
        Opacity = 0;
        Loaded += (_, _) => BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
    }

    public string Id => _note.Id;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_TOOLWINDOW));
        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero) Native.SetWindowLongPtr(_hwnd, GwlpHwndParent, progman);
        HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
        Refresh();
        _debug.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _debug.Stop();
        if (_save.IsEnabled) SaveText();
        base.OnClosed(e);
    }

    public void Refresh()
    {
        if (_hwnd == IntPtr.Zero) return;
        if (_text.Text != _note.Text && !_text.IsKeyboardFocusWithin) _text.Text = _note.Text;
        _text.FontSize = _note.FontSize;
        Width = _note.Width;
        Height = _note.Height;
        ApplyLook();
        Place();
    }

    public void SetShown(bool shown) => Visibility = shown ? Visibility.Visible : Visibility.Hidden;

    /// <summary>Takes the keyboard with the caret at the end of the text.</summary>
    public void StartTyping() => Dispatcher.InvokeAsync(() =>
    {
        TakeKeyboard();
        _text.Focus();
        _text.CaretIndex = _text.Text.Length;
        Keyboard.Focus(_text);
    }, DispatcherPriority.Input);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmWindowPosChanging)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & SwpNoZOrder) == 0)
            {
                pos.hwndInsertAfter = HwndBottom;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }
        else if (msg == Native.WM_DISPLAYCHANGE || (msg == Native.WM_SETTINGCHANGE && wParam == Native.SPI_SETWORKAREA))
        {
            Dispatcher.InvokeAsync(Place);
        }
        return IntPtr.Zero;
    }

    private void TakeKeyboard()
    {
        if (!IsActive) Activate();
    }

    private void SaveText()
    {
        _save.Stop();
        if (_note.Text == _text.Text) return;
        _note.Text = _text.Text;
        _host.Save();
    }

    private void ApplyLook()
    {
        var cards = _host.Cards;
        var color = (Color)ColorConverter.ConvertFromString(NoteSettings.Colors[_note.Color]);
        var alpha = (byte)Math.Round(Math.Clamp(cards.Opacity, 0.35, 1) * 255);
        _card.Background = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
        _card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        _card.CornerRadius = new CornerRadius(cards.Corner);
        _dot.Fill = new SolidColorBrush(Color.FromRgb((byte)Math.Min(255, color.R * 2.2), (byte)Math.Min(255, color.G * 2.2), (byte)Math.Min(255, color.B * 2.2)));
        if (_hwnd != IntPtr.Zero) CardLook.Glass(_hwnd, cards.Glass, CardLook.PixelBounds(_card), cards.Corner * CardLook.Scale(_card));
    }

    private void SetColor(int color)
    {
        _note.Color = color;
        _host.Save();
        ApplyLook();
    }

    // ---- Move ----

    private void OnStripDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Source == _dot || e.Source == _more) return;
        e.Handled = true;
        TakeKeyboard();
        Native.GetWindowRect(_hwnd, out var start);
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
        }
        Native.GetWindowRect(_hwnd, out var end);
        if (start.Left != end.Left || start.Top != end.Top) SaveSpot();
    }

    private void Place()
    {
        var monitors = Monitors.Enumerate();
        if (monitors.Count == 0) return;
        var wa = EdgePlacement.ResolveMonitor(_note.Monitor, monitors).WorkArea;
        var x = wa.Left + (int)Math.Round(_note.X * (wa.Right - wa.Left));
        var y = wa.Top + (int)Math.Round(_note.Y * (wa.Bottom - wa.Top));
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
        _note.Monitor = m.DeviceName;
        _note.X = Math.Clamp((r.Left - wa.Left) / (double)Math.Max(1, wa.Right - wa.Left), 0, 0.98);
        _note.Y = Math.Clamp((r.Top - wa.Top) / (double)Math.Max(1, wa.Bottom - wa.Top), 0, 0.98);
        _host.Save();
    }

    // ---- Menus ----

    private void ShowMenu(UIElement over)
    {
        var menu = new ContextMenu();
        var colors = new MenuItem { Header = "Color" };
        string[] names = { "Ámbar", "Verde", "Azul", "Rosa", "Violeta", "Gris" };
        for (var i = 0; i < NoteSettings.Colors.Length; i++)
        {
            var index = i;
            var choice = Item(names[i], () => SetColor(index));
            choice.IsChecked = _note.Color == i;
            colors.Items.Add(choice);
        }
        menu.Items.Add(colors);
        var size = new MenuItem { Header = "Tamaño de la letra" };
        foreach (var (label, points) in new[] { ("Pequeña", 11.0), ("Normal", 13.0), ("Grande", 16.0), ("Muy grande", 20.0) })
        {
            var choice = Item(label, () =>
            {
                _note.FontSize = points;
                _text.FontSize = points;
                _host.Save();
            });
            choice.IsChecked = Math.Abs(_note.FontSize - points) < 0.5;
            size.Items.Add(choice);
        }
        menu.Items.Add(size);
        menu.Items.Add(Item("Copiar todo el texto", () =>
        {
            try
            {
                Clipboard.SetText(_text.Text);
            }
            catch (COMException ex)
            {
                Log.Error("note: copy", ex);
            }
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Nueva nota", () => _host.NewNote()));
        menu.Items.Add(Item("Borrar la nota", Delete));
        Present(menu, over);
    }

    private void Delete()
    {
        if (_text.Text.Trim().Length > 0
            && !DarkDialog.Confirm(this, "¿Borrar la nota?", "Su texto se pierde.", "Borrar", danger: true)) return;
        _save.Stop();
        _host.RemoveNote(_note);
    }

    private ContextMenu TextMenu()
    {
        var menu = new ContextMenu();
        foreach (var (label, command) in new[]
                 {
                     ("Cortar", ApplicationCommands.Cut), ("Copiar", ApplicationCommands.Copy), ("Pegar", ApplicationCommands.Paste),
                     ("Seleccionar todo", ApplicationCommands.SelectAll),
                 })
            menu.Items.Add(new MenuItem { Header = label, Command = command, CommandTarget = _text });
        BoxWindow.Dress(menu);
        return menu;
    }

    private void Present(ContextMenu menu, UIElement over)
    {
        BoxWindow.Dress(menu);
        _lastMenu = menu;
        menu.PlacementTarget = over;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    private static MenuItem Item(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private void OnDebug()
    {
        if (DebugFlags.Consume($"note-snap-{_note.Id}")) DebugSnap.Save(_card, $"note-{_note.Id}");
        if (DebugFlags.Consume($"note-menu-{_note.Id}")) ShowMenu(_strip);
        if (DebugFlags.Consume($"note-menu-snap-{_note.Id}") && _lastMenu is { IsOpen: true } open) DebugSnap.Save(open, $"note-menu-{_note.Id}");
        if (DebugFlags.Consume($"note-menu-close-{_note.Id}") && _lastMenu is not null) _lastMenu.IsOpen = false;
        if (DebugFlags.Consume($"note-delete-{_note.Id}") && _text.Text.Trim().Length == 0) _host.RemoveNote(_note);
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
}
