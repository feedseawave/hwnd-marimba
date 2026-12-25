using System.Globalization;

namespace HwndMarimba;

public enum AppLanguage
{
    Auto = 0,
    ZhCn = 1,
    EnUs = 2
}

/// <summary>
/// Lightweight zero-dependency Chinese / English runtime localization.
/// Defaults to Windows system UI language (Auto) and supports instant manual switching.
/// </summary>
public static class Loc
{
    private static AppLanguage _setting = AppLanguage.Auto;
    private static bool _isEnglish = DetectSystemEnglish();

    public static AppLanguage Setting => _setting;
    public static bool IsEnglish => _isEnglish;
    public static int Version { get; private set; } = 1;

    private static bool DetectSystemEnglish()
    {
        try
        {
            string iso = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return !string.Equals(iso, "zh", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static void SetLanguage(AppLanguage lang)
    {
        bool nextEn = lang switch
        {
            AppLanguage.ZhCn => false,
            AppLanguage.EnUs => true,
            _ => DetectSystemEnglish()
        };

        if (_setting == lang && _isEnglish == nextEn)
            return;

        _setting = lang;
        _isEnglish = nextEn;
        Version++;
    }

    public static string T(string zh, string en) => _isEnglish ? en : zh;

    public static string TileTitle(int number) => _isEnglish ? $"Tile {number}" : $"音砖 {number}";
    public static string TileShort(int number) => _isEnglish ? $"Tile #{number}" : $"音砖#{number}";
}
