using Avalonia.Data.Converters;
using StalkerGamma.Gui.Services.Desktop;

namespace StalkerGamma.Gui.Views.Settings;

public static class SettingsConverters
{
    /// <summary>A path with the home folder shown as ~.</summary>
    public static readonly IValueConverter TildePath = new FuncValueConverter<string?, string>(
        path => string.IsNullOrEmpty(path) ? "" : DisplayPath.Tilde(path)
    );
}
