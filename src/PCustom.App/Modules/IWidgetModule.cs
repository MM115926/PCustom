using System.Windows;
using PCustom.Core.Modules;

namespace PCustom.App.Modules;

public interface IWidgetModule : IModuleSignals
{
    string DisplayName { get; }
    FrameworkElement View { get; }
    void Start();
    void Stop();
}
