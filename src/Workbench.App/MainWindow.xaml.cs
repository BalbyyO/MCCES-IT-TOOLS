using System.ComponentModel;
using System.Windows;
using Workbench.App.ViewModels;

namespace Workbench.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.OnWindowClosing();
        }
    }
}
