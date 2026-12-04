using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Workbench.App.Mvvm;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility.Visible;
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is not Visibility.Visible;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : false;
}

public sealed class NullOrEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object parameter, CultureInfo culture)
    {
        var hasContent = value switch
        {
            string s => !string.IsNullOrWhiteSpace(s),
            null => false,
            _ => true
        };
        return hasContent ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class StatusToBrushConverter : IValueConverter
{
    private static readonly Brush OkBrush = new SolidColorBrush(Color.FromRgb(46, 160, 67));
    private static readonly Brush WarnBrush = new SolidColorBrush(Color.FromRgb(210, 153, 34));
    private static readonly Brush FailBrush = new SolidColorBrush(Color.FromRgb(248, 81, 73));
    private static readonly Brush NeutralBrush = new SolidColorBrush(Color.FromRgb(139, 148, 158));

    static StatusToBrushConverter()
    {
        OkBrush.Freeze();
        WarnBrush.Freeze();
        FailBrush.Freeze();
        NeutralBrush.Freeze();
    }

    public object Convert(object? value, Type targetType, object parameter, CultureInfo culture)
    {
        var text = value?.ToString()?.ToUpperInvariant() ?? string.Empty;
        return text switch
        {
            "OK" or "READY" or "CREATED" or "COMPLETED" or "DISABLED" or "VALID" => OkBrush,
            "WARN" or "WARNING" or "EXISTSWARNING" or "SAMCOLLISIONINCREMENTED" or "PURGED" => WarnBrush,
            "FAIL" or "FAILED" or "ERROR" or "VALIDATIONFAILED" or "BLOCKED" => FailBrush,
            _ => NeutralBrush
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
