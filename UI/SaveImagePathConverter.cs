using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace Yoshino_USC
{
    /// <summary>
    /// Loads save-slot screenshots lazily for the save list on the right.
    /// </summary>
    public sealed class SaveImagePathConverter : IValueConverter
    {
        private static readonly Dictionary<string, BitmapSource?> Cache =
            new(StringComparer.OrdinalIgnoreCase);

        public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not string path || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return null;

            if (Cache.TryGetValue(path, out BitmapSource? cached))
                return cached;

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.DecodePixelWidth = 180;
                bitmap.EndInit();
                bitmap.Freeze();
                Cache[path] = bitmap;
                return bitmap;
            }
            catch
            {
                Cache[path] = null;
                return null;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}
