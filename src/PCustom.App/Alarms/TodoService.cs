using System.IO;
using System.Windows.Threading;
using PCustom.App.Diagnostics;
using PCustom.Core.Settings;
using PCustom.Core.Tasks;

namespace PCustom.App.Alarms;

/// <summary>Keeps the task list, saves it, and shows a task's reminder (the alarms' notice) when it is due.</summary>
internal sealed class TodoService
{
    private static readonly TimeSpan SnoozeTime = TimeSpan.FromMinutes(10);
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(15) };

    public TodoService(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
        Current = this;
        _timer.Tick += (_, _) => Check();
    }

    public static TodoService? Current { get; private set; }

    public event Action? Changed;

    public List<TodoItem> Items => _settings.Todos;

    public void Start()
    {
        Check();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    public TodoItem? Add(string title)
    {
        title = title.Trim();
        if (title.Length == 0 || Items.Count >= TodoSchedule.MaxItems) return null;
        var item = new TodoItem { Title = title.Length > TodoSchedule.MaxTitle ? title[..TodoSchedule.MaxTitle] : title };
        Items.Add(item);
        Commit();
        return item;
    }

    public void Toggle(TodoItem item)
    {
        if (item.Done) TodoSchedule.Reopen(item);
        else TodoSchedule.Complete(item, DateTimeOffset.Now);
        Commit();
    }

    public void Remove(TodoItem item)
    {
        Items.Remove(item);
        Commit();
    }

    public void ClearDone()
    {
        Items.RemoveAll(i => i.Done);
        Commit();
    }

    /// <summary>After editing an item in place: re-arms its reminder and saves.</summary>
    public void Update(TodoItem item)
    {
        if (item.Due is not { } d || d > DateTimeOffset.Now) item.Reminded = false;
        if (item.Due is null) item.HasTime = item.Remind = false;
        Commit();
    }

    public void Commit()
    {
        Save();
        Changed?.Invoke();
    }

    private void Check()
    {
        var due = TodoSchedule.DueReminders(Items, DateTimeOffset.Now);
        if (due.Count == 0) return;
        foreach (var item in due)
        {
            item.Reminded = true;
            var text = item.Notes.Length > 0 ? item.Notes : "Tarea pendiente.";
            AlarmNotice.ShowToast(item.Title, text.Length > 160 ? text[..160] + "…" : text, () =>
            {
                item.Due = DateTimeOffset.Now + SnoozeTime;
                item.Reminded = false;
                Commit();
            });
            Log.Info("tasks: reminder shown");
        }
        Commit();
    }

    private void Save()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("tasks: settings save", ex);
        }
    }
}
