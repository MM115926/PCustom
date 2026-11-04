using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PCustom.App.Diagnostics;
using PCustom.Core.Settings;

namespace PCustom.App.Shell;

/// <summary>
/// A panel module that folds to its header: clicking the header slides the body closed or open
/// (height and opacity) and turns the chevron. The folded state is kept in the settings.
/// </summary>
public sealed class Collapsible
{
    private static readonly Duration Speed = TimeSpan.FromMilliseconds(220);
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

    private static AppSettings? _settings;
    private static SettingsStore? _store;

    private readonly string _id;
    private readonly bool _startsFolded;
    private readonly FrameworkElement _body;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly RotateTransform _turn = new(0);

    /// <summary>Called once at startup, before any module view is shown.</summary>
    internal static void Init(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
    }

    /// <param name="startsFolded">Folded until first opened (the settings' blocks); the opened ones are kept instead.</param>
    public Collapsible(string id, UIElement header, FrameworkElement body, UIElement chevron, bool startsFolded = false)
    {
        _id = id;
        _startsFolded = startsFolded;
        _body = body;
        body.LayoutTransform = _scale;
        chevron.RenderTransformOrigin = new Point(0.5, 0.5);
        chevron.RenderTransform = _turn;
        if (header is FrameworkElement fe) fe.Cursor = Cursors.Hand;
        header.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Toggle();
        };

        IsExpanded = startsFolded
            ? _settings?.CollapsedSections.Contains(OpenKey) == true
            : _settings?.CollapsedSections.Contains(id) != true;
        if (!IsExpanded)
        {
            _scale.ScaleY = 0;
            body.Opacity = 0;
            body.Visibility = Visibility.Collapsed;
            _turn.Angle = -90;
        }
    }

    public bool IsExpanded { get; private set; }

    private string OpenKey => "open:" + _id;

    public event EventHandler? ExpandedChanged;

    private void Toggle()
    {
        IsExpanded = !IsExpanded;
        Animate(IsExpanded);
        Save();
        ExpandedChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Animate(bool open)
    {
        if (open) _body.Visibility = Visibility.Visible;
        var to = open ? 1.0 : 0.0;
        var grow = new DoubleAnimation(to, Speed) { EasingFunction = Ease };
        if (!open)
            grow.Completed += (_, _) =>
            {
                if (!IsExpanded) _body.Visibility = Visibility.Collapsed;
            };
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        _body.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, Speed) { EasingFunction = Ease });
        _turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(open ? 0 : -90, Speed) { EasingFunction = Ease });
    }

    private void Save()
    {
        if (_settings is null || _store is null) return;
        if (_startsFolded)
        {
            _settings.CollapsedSections.Remove(OpenKey);
            if (IsExpanded) _settings.CollapsedSections.Add(OpenKey);
        }
        else
        {
            _settings.CollapsedSections.Remove(_id);
            if (!IsExpanded) _settings.CollapsedSections.Add(_id);
        }
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("collapsible: save", ex);
        }
    }
}
