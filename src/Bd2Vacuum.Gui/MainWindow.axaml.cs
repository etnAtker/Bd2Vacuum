using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Bd2Vacuum.Gui;

public sealed partial class MainWindow : Window
{
    public MainViewModel Model { get; }
    private bool closing, allowClose;
    public MainWindow() : this(new MainViewModel()) { }
    internal MainWindow(MainViewModel model)
    {
        Model = model;
        InitializeComponent(); DataContext = Model;
        Opened += (_, _) => { try { Model.Initialize(); } catch (Exception error) { Model.Report(error); } };
        Closing += async (_, args) =>
        {
            if (allowClose) return;
            args.Cancel = true;
            if (closing) return;
            closing = true;
            try { await Model.ShutdownAsync(); }
            finally { allowClose = true; Close(); }
        };
    }
    private async void EditRoutine(object? sender, RoutedEventArgs args)
    {
        try { await new RoutineEditor(Model).ShowDialog<bool>(this); }
        catch (Exception error) { Model.Report(error); }
    }
    private async void PickGameDirectory(object? sender, RoutedEventArgs args)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "选择棕色尘埃2安装目录", AllowMultiple = false });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path) Model.GameDirectory = path;
        }
        catch (Exception error) { Model.Report(error); }
    }
}
