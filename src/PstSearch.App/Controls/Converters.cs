using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PstSearch.App.Controls;

public static class Converters
{
    public static IValueConverter Not { get; } = new Lambda(v => v is bool b ? !b : v);
    public static IValueConverter NotNullToVisible { get; } = new Lambda(v => v != null ? Visibility.Visible : Visibility.Collapsed);
    public static IValueConverter NotEmptyToVisible { get; } =
        new Lambda(v => string.IsNullOrWhiteSpace(v as string) ? Visibility.Collapsed : Visibility.Visible);

    private sealed class Lambda : IValueConverter
    {
        private readonly Func<object?, object?> _convert;
        public Lambda(Func<object?, object?> convert) => _convert = convert;
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => _convert(value);
        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => _convert(value);
    }
}
