using System.Windows;
using System.Windows.Controls;
using Workbench.App.ViewModels;

namespace Workbench.App.Views;

public partial class BulkUsersView : UserControl
{
    public BulkUsersView()
    {
        InitializeComponent();
    }

    private void OnRosterDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnRosterDrop(object sender, DragEventArgs e)
    {
        if (DataContext is BulkUsersViewModel vm &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            vm.ImportFile(files[0]);
        }
    }
}
