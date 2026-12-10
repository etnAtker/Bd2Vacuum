using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Bd2Vacuum.Gui;

public sealed partial class EquipmentCollectionPanel : UserControl
{
    public EquipmentCollectionPanel() => InitializeComponent();
    private void ToggleMaterials(object? sender, RoutedEventArgs args)
    {
        if (DataContext is EquipmentCollectionPanelModel model) model.MaterialsExpanded = !model.MaterialsExpanded;
    }
}
