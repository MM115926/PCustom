using System.Windows;
using System.Windows.Media;
using PCustom.Core.Modules;

namespace PCustom.App.Modules;

public interface IWidgetModule : IModuleSignals
{
    string DisplayName { get; }

    /// <summary>Color of the edge strip's lit segment while this module has pending items.</summary>
    Color Accent { get; }
    FrameworkElement View { get; }
    void Start();
    void Stop();
}
