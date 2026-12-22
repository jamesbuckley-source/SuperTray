using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using SuperTray.Core.Models;
using Windows.UI;

namespace SuperTray.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool flag = value is bool b && b;
        if (parameter is string param && string.Equals(param, "Invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        bool visible = value is Visibility v && v == Visibility.Visible;
        if (parameter is string param && string.Equals(param, "Invert", StringComparison.OrdinalIgnoreCase))
        {
            visible = !visible;
        }

        return visible;
    }
}

public sealed class InvertedBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        bool flag = value is bool b && b;
        return flag ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        return value is Visibility v && v != Visibility.Visible;
    }
}

public sealed class StringNotEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is string text && !string.IsNullOrWhiteSpace(text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotSupportedException();
    }
}

public sealed class InfoBarSeverityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is bool isError && isError
            ? InfoBarSeverity.Error
            : InfoBarSeverity.Informational;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        return value is InfoBarSeverity severity && severity == InfoBarSeverity.Error;
    }
}

public sealed class StatusToBrushConverter : IValueConverter
{
    private SolidColorBrush? _runningBrush;
    private SolidColorBrush? _installedBrush;
    private SolidColorBrush? _systemBrush;
    private SolidColorBrush? _staleBrush;

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not TrayIconStatus status)
        {
            return _installedBrush ??= new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));
        }

        return status switch
        {
            TrayIconStatus.Running => _runningBrush ??= new SolidColorBrush(Color.FromArgb(255, 34, 197, 94)),
            TrayIconStatus.SystemOrPackaged => _systemBrush ??= new SolidColorBrush(Color.FromArgb(255, 59, 130, 246)),
            TrayIconStatus.Stale => _staleBrush ??= new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)),
            _ => _installedBrush ??= new SolidColorBrush(Color.FromArgb(255, 148, 163, 184))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotSupportedException();
    }
}

public sealed class StatusToBadgeVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is TrayIconStatus status &&
               (status == TrayIconStatus.Stale || status == TrayIconStatus.SystemOrPackaged)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotSupportedException();
    }
}

public sealed class StatusToBadgeBackgroundConverter : IValueConverter
{
    private SolidColorBrush? _staleBackground;
    private SolidColorBrush? _systemBackground;
    private SolidColorBrush? _transparentBrush;

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not TrayIconStatus status)
        {
            return _transparentBrush ??= new SolidColorBrush(Colors.Transparent);
        }

        return status switch
        {
            TrayIconStatus.Stale => _staleBackground ??= new SolidColorBrush(Color.FromArgb(30, 245, 158, 11)),
            TrayIconStatus.SystemOrPackaged => _systemBackground ??= new SolidColorBrush(Color.FromArgb(30, 59, 130, 246)),
            _ => _transparentBrush ??= new SolidColorBrush(Colors.Transparent)
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotSupportedException();
    }
}

public sealed class StatusToBadgeForegroundConverter : IValueConverter
{
    private SolidColorBrush? _staleForeground;
    private SolidColorBrush? _systemForeground;
    private SolidColorBrush? _defaultForeground;

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not TrayIconStatus status)
        {
            return _defaultForeground ??= new SolidColorBrush(Color.FromArgb(255, 148, 163, 184));
        }

        return status switch
        {
            TrayIconStatus.Stale => _staleForeground ??= new SolidColorBrush(Color.FromArgb(255, 217, 119, 6)),
            TrayIconStatus.SystemOrPackaged => _systemForeground ??= new SolidColorBrush(Color.FromArgb(255, 59, 130, 246)),
            _ => _defaultForeground ??= new SolidColorBrush(Color.FromArgb(255, 148, 163, 184))
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotSupportedException();
    }
}

public sealed class ChevronGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is bool isExpanded && isExpanded ? "\uE70E" : "\uE70D";
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotSupportedException();
    }
}

public sealed class FilterEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is TrayFilterMode current &&
            parameter is string targetName &&
            Enum.TryParse(targetName, ignoreCase: true, out TrayFilterMode target))
        {
            return current == target;
        }

        return false;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        if (value is bool isChecked &&
            isChecked &&
            parameter is string targetName &&
            Enum.TryParse(targetName, ignoreCase: true, out TrayFilterMode target))
        {
            return target;
        }

        return DependencyProperty.UnsetValue;
    }
}
