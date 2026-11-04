using System.Windows.Controls;
using PCustom.App.Shell;

namespace PCustom.App.Modules.PcStats;

public partial class PcStatsView : UserControl
{
    public PcStatsView()
    {
        InitializeComponent();
        Section = new Collapsible("pcstats", HeaderBar, Body, Chevron);
    }

    public Collapsible Section { get; }
}
