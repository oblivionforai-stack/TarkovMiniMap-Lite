using System;
using System.Globalization;
using System.Resources;

namespace TarkovMiniMap
{
    internal static class UiText
    {
        public const string SystemDefault = "system";
        public const string Chinese = "zh-CN";
        public const string English = "en";

        static readonly ResourceManager Strings = new ResourceManager("TarkovMiniMap.Strings", typeof(UiText).Assembly);
        static readonly CultureInfo ChineseCulture = CultureInfo.GetCultureInfo("zh-Hans");
        static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en");
        static CultureInfo _culture = Resolve(SystemDefault);

        public static bool CanSwitchLanguage
        {
            get
            {
#if CHINESE_ONLY
                return false;
#else
                return true;
#endif
            }
        }

        public static bool IsEnglish => _culture.Equals(EnglishCulture);

        public static string Normalize(string preference)
        {
            if (string.Equals(preference, Chinese, StringComparison.OrdinalIgnoreCase)) return Chinese;
            if (string.Equals(preference, English, StringComparison.OrdinalIgnoreCase)) return English;
            return SystemDefault;
        }

        static CultureInfo Resolve(string preference)
        {
            if (!CanSwitchLanguage || preference == Chinese) return ChineseCulture;
            if (preference == English) return EnglishCulture;
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? ChineseCulture : EnglishCulture;
        }

        public static bool Apply(string preference)
        {
            CultureInfo nextCulture = Resolve(Normalize(preference));
            if (_culture.Equals(nextCulture)) return false;
            _culture = nextCulture;
            return true;
        }

        public static string Get(string key) => Strings.GetString(key, _culture) ?? key;
    }
}
