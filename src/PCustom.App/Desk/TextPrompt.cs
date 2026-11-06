using System.Windows;

namespace PCustom.App.Desk;

/// <summary>Asks for a name in the dark dialog.</summary>
internal static class TextPrompt
{
    /// <param name="select">How many leading characters to select (the name without its extension).</param>
    public static string? Ask(Window? owner, string title, string value, int select) => DarkDialog.Ask(owner, title, value, select);
}
