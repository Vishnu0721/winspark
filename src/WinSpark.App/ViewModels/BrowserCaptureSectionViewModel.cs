using System.Collections.ObjectModel;

namespace WinSpark.App.ViewModels;

public sealed class BrowserCaptureSectionViewModel
{
    public BrowserCaptureSectionViewModel(string title, IEnumerable<string> items)
    {
        Title = title;
        foreach (var item in items)
            Items.Add(item);
    }

    public string Title { get; }
    public ObservableCollection<string> Items { get; } = [];
}
