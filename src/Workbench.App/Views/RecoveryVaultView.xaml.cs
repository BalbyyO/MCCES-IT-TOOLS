using System.Windows;
using System.Windows.Controls;
using Workbench.App.ViewModels;

namespace Workbench.App.Views;

public partial class RecoveryVaultView : UserControl
{
    public RecoveryVaultView()
    {
        InitializeComponent();
    }

    private void OnTemporaryPinChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is RecoveryVaultViewModel vm && sender is PasswordBox pb)
        {
            vm.PinResetTemporaryPin = pb.Password;
        }
    }
}
