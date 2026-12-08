using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using SysDiagnostics.Models;

namespace SysDiagnostics.Converters;

public sealed class StatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is HealthStatus status)
        {
            return status switch
            {
                HealthStatus.Healthy => new SolidColorBrush(Color.FromRgb(34, 197, 94)),   // Vivid Green
                HealthStatus.Warning => new SolidColorBrush(Color.FromRgb(234, 179, 8)),   // Vivid Yellow
                HealthStatus.Critical => new SolidColorBrush(Color.FromRgb(239, 68, 68)),  // Vivid Red
                _ => new SolidColorBrush(Color.FromRgb(139, 148, 158))
            };
        }

        if (value is bool trusted)
        {
            return trusted
                ? new SolidColorBrush(Color.FromRgb(34, 197, 94))
                : new SolidColorBrush(Color.FromRgb(234, 179, 8));
        }

        return new SolidColorBrush(Color.FromRgb(139, 148, 158));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ImportanceToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is AppImportance importance)
        {
            return importance switch
            {
                AppImportance.Essential => new SolidColorBrush(Color.FromRgb(56, 189, 248)),  // Sky Blue (Essential)
                AppImportance.SafeToStop => new SolidColorBrush(Color.FromRgb(234, 179, 8)),  // Yellow (Safe to Stop)
                _ => new SolidColorBrush(Color.FromRgb(161, 161, 170))                        // Neutral Gray
            };
        }

        return new SolidColorBrush(Color.FromRgb(161, 161, 170));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StatusToBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is HealthStatus status)
        {
            return status switch
            {
                HealthStatus.Healthy => new SolidColorBrush(Color.FromArgb(30, 34, 197, 94)),
                HealthStatus.Warning => new SolidColorBrush(Color.FromArgb(32, 234, 179, 8)),
                HealthStatus.Critical => new SolidColorBrush(Color.FromArgb(36, 239, 68, 68)),
                _ => new SolidColorBrush(Color.FromArgb(24, 255, 255, 255))
            };
        }

        return new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        if (Invert) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
