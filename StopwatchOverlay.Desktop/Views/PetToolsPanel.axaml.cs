using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using StopwatchOverlay.Desktop.Controls;

namespace StopwatchOverlay.Desktop.Views;

internal partial class PetToolsPanel : UserControl
{
    private IReadOnlyList<NoteEntry>? _entries;
    private string? _emptyMessage;
    internal event Action<NoteEntry>? CompleteRequested;

    public PetToolsPanel()
    {
        InitializeComponent();
        Time.Click += (_, _) => { TimerPane.IsVisible = !TimerPane.IsVisible; TodoPane.IsVisible = false; };
        Todos.Click += (_, _) =>
        {
            TodoPane.IsVisible = !TodoPane.IsVisible;
            TimerPane.IsVisible = false;
            if (TodoPane.IsVisible) ShowTaskRows();
        };
    }

    internal void Collapse()
    {
        TimerPane.IsVisible = TodoPane.IsVisible = false;
        TodoNotice.IsVisible = false;
    }

    internal void SetTodos(IReadOnlyList<NoteEntry> entries, string emptyMessage)
    {
        if (ReferenceEquals(entries, _entries) && _emptyMessage == emptyMessage) return;
        _entries = entries;
        _emptyMessage = emptyMessage;
        Badge.IsVisible = entries.Count > 0;
        Count.Text = entries.Count > 99 ? "99+" : entries.Count.ToString();
        AutomationProperties.SetName(Todos, $"Todos, {entries.Count} open");
        if (TodoPane.IsVisible) ShowTaskRows();
    }

    private void ShowTaskRows()
    {
        TaskList.Children.Clear();
        if (_entries == null || _entries.Count == 0)
        {
            TaskList.Children.Add(new TextBlock { Text = _emptyMessage, TextWrapping = TextWrapping.Wrap });
            return;
        }
        foreach (var entry in _entries)
        {
            string title = TodoDetails.Parse(entry.Text).Body;
            var row = new HoldToCompleteCheckBox
            {
                Content = new TextBlock { Text = title, FontSize = 13, TextWrapping = TextWrapping.Wrap }
            };
            AutomationProperties.SetName(row, title);
            AutomationProperties.SetHelpText(row, "Hold for 1 second to complete.");
            ToolTip.SetTip(row, "Hold for 1 second to complete");
            row.IsCheckedChanged += (_, _) => { if (row.IsChecked == true) CompleteRequested?.Invoke(entry); };
            TaskList.Children.Add(row);
        }
    }
}
