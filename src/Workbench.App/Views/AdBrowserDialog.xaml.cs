using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Workbench.App.Services;

namespace Workbench.App.Views;

public partial class AdBrowserDialog : Window
{
    private readonly IReadOnlyList<AdBrowseItem> _allItems;

    public AdBrowserDialog(AdObjectBrowseKind kind, IReadOnlyList<AdBrowseItem> items)
    {
        InitializeComponent();
        _allItems = items;
        HeaderText.Text = kind == AdObjectBrowseKind.OrganizationalUnit
            ? "Select Active Directory Organizational Unit (OU)"
            : "Select Active Directory Security Group";
        ItemsGrid.ItemsSource = _allItems;
    }

    public string? SelectedDistinguishedName { get; private set; }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        var query = FilterBox.Text.Trim();
        if (string.IsNullOrEmpty(query))
        {
            ItemsGrid.ItemsSource = _allItems;
            return;
        }

        ItemsGrid.ItemsSource = _allItems
            .Where(i => i.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || i.DistinguishedName.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e) => ConfirmSelection();

    private void OnSelectClick(object sender, RoutedEventArgs e) => ConfirmSelection();

    private void ConfirmSelection()
    {
        if (ItemsGrid.SelectedItem is AdBrowseItem selected)
        {
            SelectedDistinguishedName = selected.DistinguishedName;
            DialogResult = true;
            Close();
        }
    }
}
