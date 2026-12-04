using System.Windows;
using System.Windows.Controls;
using Workbench.App.ViewModels;

namespace Workbench.App.Views;

public partial class ComputerLifecycleView : UserControl
{
    public ComputerLifecycleView()
    {
        InitializeComponent();
    }

    private void OnSheetDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnSheetDrop(object sender, DragEventArgs e)
    {
        if (DataContext is ComputerLifecycleViewModel vm &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            vm.ImportFile(files[0]);
        }
    }
}
