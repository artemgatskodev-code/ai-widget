using System.Globalization;
using Avalonia.Data.Converters;

namespace AiWidget.Views;

/// <summary>
/// True when the bound value's name equals the parameter: Classes.working="{Binding Indicator, Converter={x:Static local:Is.Equal}, ConverterParameter=Working}".
/// Stands in for WPF's DataTrigger on enum values.
/// </summary>
public sealed class Is : IValueConverter
{
    public static readonly Is Equal = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && string.Equals(value.ToString(), parameter as string, StringComparison.Ordinal);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
