using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace VidDown
{
    /// <summary>The colours of the design, dark or light as Windows is set. Everything in the window follows at once.</summary>
    public static class Theme
    {
        /// <summary>Dark or light whatever Windows says, for the tests.</summary>
        public static bool? Force;
        public static bool Dark { get; private set; }
        static readonly Dictionary<string, string[]> Colors = new Dictionary<string, string[]> // dark, light
        {
            { "Bg", new[] { "#1A1A1A", "#F2F2F2" } }, { "Card", new[] { "#262626", "#FBFBFB" } }, { "Field", new[] { "#272727", "#FFFFFF" } }, { "Bd", new[] { "#303030", "#E2E2E2" } },
            { "Fg", new[] { "#FFFFFF", "#1B1B1B" } }, { "F2", new[] { "#CFCFCF", "#474747" } }, { "F3", new[] { "#A6A6A6", "#626262" } }, { "Line", new[] { "#363636", "#E2E2E2" } },
            { "Ac", new[] { "#7E6C94", "#7E6C94" } }, { "On", new[] { "#FFFFFF", "#FFFFFF" } }, { "Act", new[] { "#C3B3DB", "#66527F" } }, { "Soft", new[] { "#3A3344", "#E6DFEE" } },
            { "Bad", new[] { "#FF9C94", "#B3261E" } }, { "Edge", new[] { "#3A3A3A", "#CFCFCF" } }, { "Hover", new[] { "#14FFFFFF", "#0D000000" } }, { "Thumb", new[] { "#99A6A6A6", "#99626262" } }
        };

        public static void Apply(ResourceDictionary to)
        {
            Dark = Force ?? 0.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1));
            foreach (var c in Colors) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c.Value[Dark ? 0 : 1])); b.Freeze(); to[c.Key] = b; }
        }
    }
}
