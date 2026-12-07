using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Microsoft.Win32;

namespace LabelBootstrap.Views;

public partial class MainWindow
{
    private void ConfigureBackdrop()
    {
        PropertyChanged += (_, change) =>
        {
            if (change.Property == ActualTransparencyLevelProperty)
                UpdateBackdropSurface();
        };
        UpdateBackdropSurface();

        if (OperatingSystem.IsWindows())
        {
            var nativeLevels = TransparencyLevelHint;
            UpdateWindowsBackdrop(nativeLevels);
            Activated += (_, _) => UpdateWindowsBackdrop(nativeLevels);
        }
    }

    private void UpdateBackdropSurface()
    {
        var level = ActualTransparencyLevel;
        BackdropSurface.Classes.Set("blurred", level == WindowTransparencyLevel.Blur
            || level == WindowTransparencyLevel.AcrylicBlur);
    }

    private void UpdateWindowsBackdrop(IReadOnlyList<WindowTransparencyLevel> nativeLevels)
    {
        if (!OperatingSystem.IsWindows())
            return;

        const string appearanceKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        var suppressTransparency = this.GetPlatformSettings()?.GetColorValues().ContrastPreference == ColorContrastPreference.High
            || Registry.GetValue(appearanceKey, "EnableTransparency", 1) is 0;
        SetCurrentValue(TransparencyLevelHintProperty,
            suppressTransparency ? [WindowTransparencyLevel.None] : nativeLevels);
    }
}
