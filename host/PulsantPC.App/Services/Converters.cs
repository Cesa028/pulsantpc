using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PulsantPC.App.Services;

/// <summary>Nasconde l'elemento quando il valore è vero.</summary>
public sealed class HideConverter : IValueConverter
{
    public object Convert(object value, Type target, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type target, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Mostra l'elemento solo se c'è un testo.</summary>
public sealed class ShowTextConverter : IValueConverter
{
    public object Convert(object? value, Type target, object parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type target, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
