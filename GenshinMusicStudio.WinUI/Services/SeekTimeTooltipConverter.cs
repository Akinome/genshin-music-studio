using Microsoft.UI.Xaml.Data;

namespace GenshinMusicStudio_WinUI.Services;

/// <summary>Formats a seek-slider percentage as mm:ss for the thumb tooltip.</summary>
public sealed class SeekTimeTooltipConverter : IValueConverter
{
    public double Duration { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var percent = value is double number ? number : 0;
        var seconds = Math.Max(0, Duration * Math.Clamp(percent, 0, 100) / 100.0);
        return string.Format("{0:0}:{1:00}", (int)(seconds / 60), (int)seconds % 60);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => throw new NotSupportedException();
}
