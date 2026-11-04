namespace PCustom.App;

/// <summary>
/// Which build this is. The Lite edition (built with -p:Edition=Lite) leaves out everything about
/// Claude Code (sessions, projects, usage, the widget card and its notices) and the crypto prices.
/// </summary>
internal static class Edition
{
#if PCUSTOM_LITE
    public const bool Lite = true;
#else
    public const bool Lite = false;
#endif
}
