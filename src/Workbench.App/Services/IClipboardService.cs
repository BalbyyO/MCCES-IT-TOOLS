namespace Workbench.App.Services;

/// <summary>
/// Clipboard abstraction supporting Windows clipboard-history exclusion for sensitive credentials.
/// </summary>
public interface IClipboardService
{
    void SetSecretText(string secretText, bool excludeFromHistory = true);
    void SetPlainText(string text);
    void Clear();
}
