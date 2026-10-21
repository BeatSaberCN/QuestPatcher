using System;
using System.Globalization;
using QuestPatcher.Core.Models;

namespace QuestPatcher
{
    public static class LanguageEnumExtensions
    {
        public static CultureInfo ToCultureInfo(this Language language)
        {
            return language switch
            {
                Language.English => new CultureInfo("en-US"),
                Language.ChineseSimplified => new CultureInfo("zh-hans"),
                _ => CultureInfo.InstalledUICulture,
            };
        }

        /// <summary>
        /// Whether the culture resolves to Simplified Chinese.
        /// </summary>
        public static bool IsSimplifiedChinese(this CultureInfo cultureInfo)
        {
            for (var culture = cultureInfo; !Equals(culture, CultureInfo.InvariantCulture); culture = culture.Parent)
            {
                if (culture.Name.Equals("zh-Hans", StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        /// <inheritdoc cref="IsSimplifiedChinese(CultureInfo)"/>
        public static bool IsSimplifiedChinese(this Language language)
        {
            return language.ToCultureInfo().IsSimplifiedChinese();
        }
    }
}
