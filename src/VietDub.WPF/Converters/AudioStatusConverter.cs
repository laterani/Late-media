using System;
using System.Globalization;
using System.Windows.Data;
using VietDub.Core.Models;

namespace VietDub.WPF.Converters
{
    public class AudioStatusConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is AudioSynthesisStatus status)
            {
                return SubtitleItem.GetStatusDisplayName(status);
            }
            return string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
