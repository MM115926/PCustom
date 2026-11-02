namespace PCustom.Core.Settings;

/// <summary>Where a free-floating window sits: its center as fractions (0..1) of a monitor's work area.</summary>
public interface IFloatingSpot
{
    /// <summary>Windows device name of the monitor; null means the primary.</summary>
    string? Monitor { get; set; }

    double X { get; set; }

    double Y { get; set; }
}
