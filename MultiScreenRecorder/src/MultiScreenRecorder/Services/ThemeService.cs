using Microsoft.Win32;
using System.Windows;
using System.Windows.Media;
using MultiScreenRecorder.Models;
using MediaColor = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace MultiScreenRecorder.Services;

public static class ThemeService
{
    public static void Apply(AppTheme theme)
    {
        var useLight = theme switch
        {
            AppTheme.Light => true,
            AppTheme.System => IsSystemLightTheme(),
            _ => false
        };

        var res = System.Windows.Application.Current?.Resources;
        if (res == null) return;

        if (useLight)
        {
            SetBrush(res, "Bg", "#F3F5F9");
            SetBrush(res, "Panel", "#FFFFFF");
            SetBrush(res, "Panel2", "#E9EEF6");
            SetBrush(res, "Panel3", "#F1F5FA");
            SetBrush(res, "BorderBrushTheme", "#D4DCE8");
            SetBrush(res, "BorderStrong", "#C3CDDD");
            SetBrush(res, "PreviewBadgeBg", "#FFFFFF");
            SetBrush(res, "TextMain", "#000000");
            SetBrush(res, "TextSecondary", "#000000");
            SetBrush(res, "TextMuted", "#000000");
            SetBrush(res, "Accent", "#4A6CF7");
            SetBrush(res, "BtnSecondaryBg", "#DCE4F2");
            SetBrush(res, "BtnSecondaryFg", "#000000");
            SetBrush(res, "BtnSubtleBg", "#E5EBF5");
            SetBrush(res, "HoverTabBg", "#DCE4F2");
            SetBrush(res, "IconColor", "#647AA3");
            SetBrush(res, "StartBg", "#1F7A56");
            SetBrush(res, "StopBg", "#C93B49");
        }
        else
        {
            SetBrush(res, "Bg", "#10131A");
            SetBrush(res, "Panel", "#191E29");
            SetBrush(res, "Panel2", "#222938");
            SetBrush(res, "Panel3", "#232B3A");
            SetBrush(res, "BorderBrushTheme", "#262F40");
            SetBrush(res, "BorderStrong", "#2E3749");
            SetBrush(res, "PreviewBadgeBg", "#181E2A");
            SetBrush(res, "TextMain", "#FFFFFF");
            SetBrush(res, "TextSecondary", "#FFFFFF");
            SetBrush(res, "TextMuted", "#FFFFFF");
            SetBrush(res, "Accent", "#7C9CFF");
            SetBrush(res, "BtnSecondaryBg", "#34415A");
            SetBrush(res, "BtnSecondaryFg", "#FFFFFF");
            SetBrush(res, "BtnSubtleBg", "#222938");
            SetBrush(res, "HoverTabBg", "#1E2533");
            SetBrush(res, "IconColor", "#6F82A8");
            SetBrush(res, "StartBg", "#287A5A");
            SetBrush(res, "StopBg", "#A43F4A");
        }
    }

    public static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int intVal && intVal == 1;
        }
        catch
        {
            return false;
        }
    }

    private static void SetBrush(ResourceDictionary resources, string key, string hex)
    {
        var color = (MediaColor)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        resources[key] = brush;
    }
}
