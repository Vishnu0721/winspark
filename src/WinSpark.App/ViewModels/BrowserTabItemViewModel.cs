namespace WinSpark.App.ViewModels;

public sealed class BrowserTabItemViewModel
{
    public BrowserTabItemViewModel(string title, bool isSelected)
    {
        Title = title;
        IsSelected = isSelected;
    }

    public string Title { get; }
    public bool IsSelected { get; }
    public string Display => IsSelected ? $"{Title} (active)" : Title;
}
