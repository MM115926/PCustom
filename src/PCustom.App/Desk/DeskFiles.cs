using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using ManagedShell.ShellFolders;
using ManagedShell.ShellFolders.Enums;
using PCustom.App.Diagnostics;

namespace PCustom.App.Desk;

/// <summary>File work for the boxes, done the way Explorer does it (its progress and conflict dialogs).</summary>
internal static class DeskFiles
{
    private const string PreferredDropEffect = "Preferred DropEffect";

    /// <summary>Explorer's rule: Ctrl copies, Shift moves, otherwise move on the same drive and copy across drives.</summary>
    public static DragDropEffects DropEffect(DragEventArgs e, string? folder)
    {
        if (folder is null || !Directory.Exists(folder) || e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths)
            return DragDropEffects.None;
        if (paths.All(p => SamePath(Path.GetDirectoryName(p), folder) || SamePath(p, folder))) return DragDropEffects.None;
        if ((e.KeyStates & DragDropKeyStates.ControlKey) != 0) return e.AllowedEffects & DragDropEffects.Copy;
        if ((e.KeyStates & DragDropKeyStates.ShiftKey) != 0) return e.AllowedEffects & DragDropEffects.Move;
        var sameDrive = string.Equals(Path.GetPathRoot(paths[0]), Path.GetPathRoot(folder), StringComparison.OrdinalIgnoreCase);
        var wanted = sameDrive ? DragDropEffects.Move : DragDropEffects.Copy;
        return (e.AllowedEffects & wanted) != 0 ? wanted : e.AllowedEffects & (DragDropEffects.Copy | DragDropEffects.Move);
    }

    public static void Transfer(string[] paths, string folder, bool move)
    {
        try
        {
            new FileOperationWorker().PerformOperation(move ? FileOperation.Move : FileOperation.Copy, paths, folder);
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
        {
            Log.Error("desk: transfer", ex);
        }
    }

    public static void Recycle(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            try
            {
                if (Directory.Exists(path))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
                else
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.DoNothing);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                Log.Error("desk: recycle", ex);
            }
        }
    }

    public static void ToClipboard(IEnumerable<string> paths, bool cut)
    {
        var list = new StringCollection();
        list.AddRange(paths.ToArray());
        var data = new DataObject();
        data.SetFileDropList(list);
        data.SetData(PreferredDropEffect, new MemoryStream(BitConverter.GetBytes((int)(cut ? DragDropEffects.Move : DragDropEffects.Copy))));
        try
        {
            Clipboard.SetDataObject(data, true);
        }
        catch (COMException ex)
        {
            Log.Error("desk: clipboard", ex);
        }
    }

    public static bool CanPaste()
    {
        try
        {
            return Clipboard.ContainsFileDropList();
        }
        catch (COMException)
        {
            return false;
        }
    }

    public static void Paste(string folder)
    {
        try
        {
            new FileOperationWorker().PasteFromClipboard(folder);
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException)
        {
            Log.Error("desk: paste", ex);
        }
    }

    public static void NewFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(PCustom.Core.Desk.DesktopOrganizer.FreeName(folder, "Nueva carpeta", true, p => Directory.Exists(p) || File.Exists(p)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("desk: new folder", ex);
        }
    }

    private static bool SamePath(string? a, string? b) =>
        a is not null && b is not null &&
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
}
