using System.IO;
using System.Windows;

namespace Workbench.App.Services;

/// <summary>
/// WPF clipboard implementation setting <c>ExcludeClipboardContentFromMonitorProcessing</c>
/// and <c>CanIncludeInClipboardHistory = 0</c> when copying Recovery Vault secrets.
/// </summary>
public sealed class WpfClipboardService : IClipboardService
{
    private const string ExcludeMonitorFormat = "ExcludeClipboardContentFromMonitorProcessing";
    private const string CanIncludeHistoryFormat = "CanIncludeInClipboardHistory";

    public void SetSecretText(string secretText, bool excludeFromHistory = true)
    {
        ArgumentNullException.ThrowIfNull(secretText);

        var dataObject = new DataObject();
        dataObject.SetData(DataFormats.UnicodeText, secretText);

        if (excludeFromHistory)
        {
            dataObject.SetData(ExcludeMonitorFormat, new MemoryStream(BitConverter.GetBytes(0)));
            dataObject.SetData(CanIncludeHistoryFormat, new MemoryStream(BitConverter.GetBytes(0)));
        }

        Clipboard.SetDataObject(dataObject, copy: true);
    }

    public void SetPlainText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Clipboard.SetText(text);
    }

    public void Clear()
    {
        try
        {
            Clipboard.Clear();
        }
        catch
        {
            // Ignore transient clipboard lock from external Windows RDP clipboard chain
        }
    }
}
