using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Bd2Vacuum.Gui;

public sealed partial class RoutineEditor : Window
{
    public RoutineEditorModel Model => (RoutineEditorModel)DataContext!;
    public RoutineEditor() => InitializeComponent();
    public RoutineEditor(MainViewModel owner) : this()
    {
        DataContext = new RoutineEditorModel(owner, () => Close(true));
        this.FindControl<TextBox>("YamlEditor")!.AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.Tab && args.KeyModifiers == KeyModifiers.None)
            { this.FindControl<TextBox>("YamlEditor")!.SelectedText = "  "; args.Handled = true; }
        }, RoutingStrategies.Tunnel);
    }
    private void Cancel(object? sender, RoutedEventArgs args) => Close(false);
}

public sealed class RoutineEditorModel : ObservableObject
{
    private string text, feedback = "";
    public string Name { get; }
    public string Text { get => text; set => Set(ref text, value); }
    public string Feedback { get => feedback; private set => Set(ref feedback, value); }
    public UiCommand ValidateCommand { get; }
    public UiCommand SaveCommand { get; }
    public RoutineEditorModel(MainViewModel owner, Action saved)
    {
        Name = owner.SelectedRoutine?.Name ?? "任务";
        text = owner.RawYaml;
        ValidateCommand = new(() =>
        {
            RoutineYaml.Parse(Text); Feedback = "校验通过"; return Task.CompletedTask;
        }, error => Feedback = error.Message);
        SaveCommand = new(async () => { await owner.SaveYamlAsync(Text); saved(); }, error => Feedback = error.Message);
    }
}
