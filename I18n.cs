using System.Globalization;

namespace AutoCamBrightness;

public static class I18n
{
    public static bool IsTr { get; private set; } = DetectSystemTurkish();

    public static bool DetectSystemTurkish()
    {
        string uiLang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return string.Equals(uiLang, "tr", StringComparison.OrdinalIgnoreCase);
    }

    public static void ApplyLanguageSetting(string? languageCode)
    {
        if (string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase))
        {
            IsTr = false;
        }
        else if (string.Equals(languageCode, "tr", StringComparison.OrdinalIgnoreCase))
        {
            IsTr = true;
        }
        else
        {
            IsTr = DetectSystemTurkish();
        }
    }

    public static string T(string en, string tr) => IsTr ? tr : en;
}
