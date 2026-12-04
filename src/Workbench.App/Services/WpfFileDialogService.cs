using Microsoft.Win32;

namespace Workbench.App.Services;

public interface IFileDialogService
{
    string? OpenRosterFile();
}

public sealed class WpfFileDialogService : IFileDialogService
{
    public string? OpenRosterFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Roster (.xlsx or .csv)",
            Filter = "Roster Files (*.xlsx;*.csv)|*.xlsx;*.csv|Excel Workbooks (*.xlsx)|*.xlsx|CSV Files (*.csv)|*.csv",
            CheckFileExists = true,
            Multiselect = false
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
