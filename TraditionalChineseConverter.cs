using System.Collections.Generic;
using ToolGood.Words;

namespace MusicBeePlugin
{
    /// <summary>
    /// Simplified-to-Traditional conversion for lyric output, correcting ToolGood.Words 3.0.3.3
    /// dictionary defects observed in production lyrics (probed 2026-08-28):
    ///   一个 -> 一箇 (standard: 一個), 面条 -> 麪條 (standard: 麵條), 為 written as 爲,
    ///   子丑寅卯 -> 子醜寅卯 (semantic error: 醜 means "ugly", 丑 is the zodiac char).
    /// Corrections are applied as phrase-level remaps AFTER the dictionary conversion.
    /// </summary>
    public static class TraditionalChineseConverter
    {
        // Ordered phrase corrections applied after ToTraditionalChinese.
        // Longer phrases first so 子醜寅卯 is fixed before any bare-箇 rule fires.
        private static readonly KeyValuePair<string, string>[] PhraseCorrections =
        {
            // zodiac/earthly-branch restorations (丑 must NOT become 醜 in these)
            new KeyValuePair<string, string>("子醜寅卯", "子丑寅卯"),
            new KeyValuePair<string, string>("子醜", "子丑"),
            new KeyValuePair<string, string>("醜時", "丑時"),
            new KeyValuePair<string, string>("己醜", "己丑"),
            new KeyValuePair<string, string>("乙醜", "乙丑"),
            new KeyValuePair<string, string>("癸醜", "癸丑"),
            new KeyValuePair<string, string>("辛醜", "辛丑"),
            // archaic/variant char normalizations
            new KeyValuePair<string, string>("一箇", "一個"),
            new KeyValuePair<string, string>("箇", "個"),
            new KeyValuePair<string, string>("麪", "麵"),
            new KeyValuePair<string, string>("爲", "為"),
            // 湿 -> 溼 in the library (archaic variant); standard traditional form is 濕
            new KeyValuePair<string, string>("溼", "濕"),
        };

        public static string Convert(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var converted = WordsHelper.ToTraditionalChinese(text);
            foreach (var kv in PhraseCorrections)
                converted = converted.Replace(kv.Key, kv.Value);
            return converted;
        }
    }
}
