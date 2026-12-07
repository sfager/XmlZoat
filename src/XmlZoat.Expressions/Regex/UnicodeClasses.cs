using System;
using System.Collections.Generic;
using System.Globalization;
using XmlZoat.Core.Names;

namespace XmlZoat.Expressions.Regex;

/// <summary>
/// The Unicode category and block sets behind <c>\p{..}</c> and the multi-character escapes of XSD regular
/// expressions (XSD 1.1 Part 2 Appendix G). Category data is the .NET runtime's, scanned once per process on first
/// use, so a supplementary-plane letter is matched by <c>\p{L}</c> exactly as a BMP letter is.
/// </summary>
internal static class UnicodeClasses
{
    private static readonly object Gate = new();
    private static Dictionary<string, CodePointSet>? _byCategory;

    private static readonly Dictionary<string, int[]> Blocks = BuildBlocks();

    /// <summary>The set for a category such as <c>L</c>, <c>Lu</c> or <c>Nd</c>, or null if the name is not a category.</summary>
    public static CodePointSet? Category(string name)
    {
        Dictionary<string, CodePointSet> table = Table();
        return table.TryGetValue(name, out CodePointSet? s) ? s : null;
    }

    /// <summary>The set for a block name such as <c>IsBasicLatin</c> (without the <c>Is</c> prefix), or null.</summary>
    public static CodePointSet? Block(string name)
    {
        if (!Blocks.TryGetValue(name, out int[]? ranges))
        {
            return null;
        }

        var s = new CodePointSet();
        for (int i = 0; i < ranges.Length; i += 2)
        {
            s.Add(ranges[i], ranges[i + 1]);
        }

        return s;
    }

    /// <summary><c>\d</c>: decimal digits, <c>\p{Nd}</c>.</summary>
    public static CodePointSet Digit() => Category("Nd")!;

    /// <summary><c>\w</c>: everything except punctuation, separators and other (XSD Appendix G: <c>[#x0000-#x10FFFF]-[\p{P}\p{Z}\p{C}]</c>).</summary>
    public static CodePointSet Word()
    {
        CodePointSet excluded = Category("P")!.Clone();
        excluded.AddSet(Category("Z")!);
        excluded.AddSet(Category("C")!);
        return CodePointSet.Universe().Subtract(excluded);
    }

    /// <summary><c>\s</c>: space, tab, newline and carriage return only.</summary>
    public static CodePointSet Space()
    {
        var s = new CodePointSet();
        s.Add(0x20, 0x20);
        s.Add(0x9, 0xA);
        s.Add(0xD, 0xD);
        return s;
    }

    /// <summary><c>\i</c>: XML name start characters, including the colon.</summary>
    public static CodePointSet NameStart() => Build(XmlChars.IsNameStartChar);

    /// <summary><c>\c</c>: XML name characters.</summary>
    public static CodePointSet NameChar() => Build(XmlChars.IsNameChar);

    private static CodePointSet Build(Func<int, bool> predicate)
    {
        var s = new CodePointSet();
        int start = -1;
        for (int cp = 0; cp <= 0x1FFFF; cp++)
        {
            bool inSet = predicate(cp);
            if (inSet && start < 0)
            {
                start = cp;
            }
            else if (!inSet && start >= 0)
            {
                s.Add(start, cp - 1);
                start = -1;
            }
        }

        if (start >= 0)
        {
            s.Add(start, 0x1FFFF);
        }

        // The predicate is a single range above plane 1 (up to U+EFFFF).
        if (predicate(0x20000))
        {
            s.Add(0x20000, 0xEFFFF);
        }

        return s;
    }

    private static CodePointSet Clone(this CodePointSet set)
    {
        var copy = new CodePointSet();
        copy.AddSet(set);
        return copy;
    }

    private static Dictionary<string, CodePointSet> Table()
    {
        lock (Gate)
        {
            return _byCategory ??= Scan();
        }
    }

    private static readonly string[] CategoryNames =
    {
        "Lu", "Ll", "Lt", "Lm", "Lo", "Mn", "Mc", "Me", "Nd", "Nl", "No", "Zs", "Zl", "Zp", "Cc", "Cf", "Cs", "Co", "Pc", "Pd", "Ps", "Pe", "Pi", "Pf", "Po", "Sm", "Sc", "Sk", "So", "Cn",
    };

    private static string TwoLetter(UnicodeCategory c) => c switch
    {
        UnicodeCategory.UppercaseLetter => "Lu",
        UnicodeCategory.LowercaseLetter => "Ll",
        UnicodeCategory.TitlecaseLetter => "Lt",
        UnicodeCategory.ModifierLetter => "Lm",
        UnicodeCategory.OtherLetter => "Lo",
        UnicodeCategory.NonSpacingMark => "Mn",
        UnicodeCategory.SpacingCombiningMark => "Mc",
        UnicodeCategory.EnclosingMark => "Me",
        UnicodeCategory.DecimalDigitNumber => "Nd",
        UnicodeCategory.LetterNumber => "Nl",
        UnicodeCategory.OtherNumber => "No",
        UnicodeCategory.SpaceSeparator => "Zs",
        UnicodeCategory.LineSeparator => "Zl",
        UnicodeCategory.ParagraphSeparator => "Zp",
        UnicodeCategory.Control => "Cc",
        UnicodeCategory.Format => "Cf",
        UnicodeCategory.Surrogate => "Cs",
        UnicodeCategory.PrivateUse => "Co",
        UnicodeCategory.ConnectorPunctuation => "Pc",
        UnicodeCategory.DashPunctuation => "Pd",
        UnicodeCategory.OpenPunctuation => "Ps",
        UnicodeCategory.ClosePunctuation => "Pe",
        UnicodeCategory.InitialQuotePunctuation => "Pi",
        UnicodeCategory.FinalQuotePunctuation => "Pf",
        UnicodeCategory.OtherPunctuation => "Po",
        UnicodeCategory.MathSymbol => "Sm",
        UnicodeCategory.CurrencySymbol => "Sc",
        UnicodeCategory.ModifierSymbol => "Sk",
        UnicodeCategory.OtherSymbol => "So",
        _ => "Cn",
    };

    private static Dictionary<string, CodePointSet> Scan()
    {
        var sets = new Dictionary<string, CodePointSet>(StringComparer.Ordinal);
        foreach (string name in CategoryNames)
        {
            sets[name] = new CodePointSet();
        }

        string? runName = null;
        int runStart = 0;

        void Close(int end)
        {
            if (runName is not null)
            {
                sets[runName].Add(runStart, end);
            }
        }

        void Visit(int cp, string name)
        {
            if (name != runName)
            {
                Close(cp - 1);
                runName = name;
                runStart = cp;
            }
        }

        // Planes 4-13 are unassigned, and planes 15-16 are private use, so only the planes with assignments are scanned.
        for (int cp = 0; cp <= 0x3FFFF; cp++)
        {
            if (cp >= 0xD800 && cp <= 0xDFFF)
            {
                Visit(cp, "Cs");
            }
            else if (cp <= 0xFFFF)
            {
                Visit(cp, TwoLetter(char.GetUnicodeCategory((char)cp)));
            }
            else
            {
                Visit(cp, TwoLetter(CharUnicodeInfo.GetUnicodeCategory(char.ConvertFromUtf32(cp), 0)));
            }
        }

        Visit(0x40000, "Cn");
        for (int cp = 0xE0000; cp <= 0xE0FFF; cp++)
        {
            Visit(cp, TwoLetter(CharUnicodeInfo.GetUnicodeCategory(char.ConvertFromUtf32(cp), 0)));
        }

        Visit(0xE1000, "Cn");
        Visit(0xF0000, "Co");
        Visit(0xFFFFE, "Cn");
        Visit(0x100000, "Co");
        Visit(0x10FFFE, "Cn");
        Close(0x10FFFF);

        // XSD regular expressions have no surrogate category: those code points cannot occur in a string.
        sets["Cs"] = new CodePointSet();

        foreach (string major in new[] { "L", "M", "N", "P", "S", "Z", "C" })
        {
            var union = new CodePointSet();
            foreach (string name in CategoryNames)
            {
                if (name[0] == major[0])
                {
                    union.AddSet(sets[name]);
                }
            }

            sets[major] = union;
        }

        return sets;
    }

    private static Dictionary<string, int[]> BuildBlocks()
    {
        // The block names and ranges of XSD 1.0 Part 2 Appendix F (Unicode 3.1 blocks), the set XSD 1.1 keeps.
        var d = new Dictionary<string, int[]>(StringComparer.Ordinal)
        {
            ["BasicLatin"] = new[] { 0x0000, 0x007F },
            ["Latin-1Supplement"] = new[] { 0x0080, 0x00FF },
            ["LatinExtended-A"] = new[] { 0x0100, 0x017F },
            ["LatinExtended-B"] = new[] { 0x0180, 0x024F },
            ["IPAExtensions"] = new[] { 0x0250, 0x02AF },
            ["SpacingModifierLetters"] = new[] { 0x02B0, 0x02FF },
            ["CombiningDiacriticalMarks"] = new[] { 0x0300, 0x036F },
            ["Greek"] = new[] { 0x0370, 0x03FF },
            ["Cyrillic"] = new[] { 0x0400, 0x04FF },
            ["Armenian"] = new[] { 0x0530, 0x058F },
            ["Hebrew"] = new[] { 0x0590, 0x05FF },
            ["Arabic"] = new[] { 0x0600, 0x06FF },
            ["Syriac"] = new[] { 0x0700, 0x074F },
            ["Thaana"] = new[] { 0x0780, 0x07BF },
            ["Devanagari"] = new[] { 0x0900, 0x097F },
            ["Bengali"] = new[] { 0x0980, 0x09FF },
            ["Gurmukhi"] = new[] { 0x0A00, 0x0A7F },
            ["Gujarati"] = new[] { 0x0A80, 0x0AFF },
            ["Oriya"] = new[] { 0x0B00, 0x0B7F },
            ["Tamil"] = new[] { 0x0B80, 0x0BFF },
            ["Telugu"] = new[] { 0x0C00, 0x0C7F },
            ["Kannada"] = new[] { 0x0C80, 0x0CFF },
            ["Malayalam"] = new[] { 0x0D00, 0x0D7F },
            ["Sinhala"] = new[] { 0x0D80, 0x0DFF },
            ["Thai"] = new[] { 0x0E00, 0x0E7F },
            ["Lao"] = new[] { 0x0E80, 0x0EFF },
            ["Tibetan"] = new[] { 0x0F00, 0x0FFF },
            ["Myanmar"] = new[] { 0x1000, 0x109F },
            ["Georgian"] = new[] { 0x10A0, 0x10FF },
            ["HangulJamo"] = new[] { 0x1100, 0x11FF },
            ["Ethiopic"] = new[] { 0x1200, 0x137F },
            ["Cherokee"] = new[] { 0x13A0, 0x13FF },
            ["UnifiedCanadianAboriginalSyllabics"] = new[] { 0x1400, 0x167F },
            ["Ogham"] = new[] { 0x1680, 0x169F },
            ["Runic"] = new[] { 0x16A0, 0x16FF },
            ["Khmer"] = new[] { 0x1780, 0x17FF },
            ["Mongolian"] = new[] { 0x1800, 0x18AF },
            ["LatinExtendedAdditional"] = new[] { 0x1E00, 0x1EFF },
            ["GreekExtended"] = new[] { 0x1F00, 0x1FFF },
            ["GeneralPunctuation"] = new[] { 0x2000, 0x206F },
            ["SuperscriptsandSubscripts"] = new[] { 0x2070, 0x209F },
            ["CurrencySymbols"] = new[] { 0x20A0, 0x20CF },
            ["CombiningMarksforSymbols"] = new[] { 0x20D0, 0x20FF },
            ["LetterlikeSymbols"] = new[] { 0x2100, 0x214F },
            ["NumberForms"] = new[] { 0x2150, 0x218F },
            ["Arrows"] = new[] { 0x2190, 0x21FF },
            ["MathematicalOperators"] = new[] { 0x2200, 0x22FF },
            ["MiscellaneousTechnical"] = new[] { 0x2300, 0x23FF },
            ["ControlPictures"] = new[] { 0x2400, 0x243F },
            ["OpticalCharacterRecognition"] = new[] { 0x2440, 0x245F },
            ["EnclosedAlphanumerics"] = new[] { 0x2460, 0x24FF },
            ["BoxDrawing"] = new[] { 0x2500, 0x257F },
            ["BlockElements"] = new[] { 0x2580, 0x259F },
            ["GeometricShapes"] = new[] { 0x25A0, 0x25FF },
            ["MiscellaneousSymbols"] = new[] { 0x2600, 0x26FF },
            ["Dingbats"] = new[] { 0x2700, 0x27BF },
            ["BraillePatterns"] = new[] { 0x2800, 0x28FF },
            ["CJKRadicalsSupplement"] = new[] { 0x2E80, 0x2EFF },
            ["KangxiRadicals"] = new[] { 0x2F00, 0x2FDF },
            ["IdeographicDescriptionCharacters"] = new[] { 0x2FF0, 0x2FFF },
            ["CJKSymbolsandPunctuation"] = new[] { 0x3000, 0x303F },
            ["Hiragana"] = new[] { 0x3040, 0x309F },
            ["Katakana"] = new[] { 0x30A0, 0x30FF },
            ["Bopomofo"] = new[] { 0x3100, 0x312F },
            ["HangulCompatibilityJamo"] = new[] { 0x3130, 0x318F },
            ["Kanbun"] = new[] { 0x3190, 0x319F },
            ["BopomofoExtended"] = new[] { 0x31A0, 0x31BF },
            ["EnclosedCJKLettersandMonths"] = new[] { 0x3200, 0x32FF },
            ["CJKCompatibility"] = new[] { 0x3300, 0x33FF },
            ["CJKUnifiedIdeographsExtensionA"] = new[] { 0x3400, 0x4DB5 },
            ["CJKUnifiedIdeographs"] = new[] { 0x4E00, 0x9FFF },
            ["YiSyllables"] = new[] { 0xA000, 0xA48F },
            ["YiRadicals"] = new[] { 0xA490, 0xA4CF },
            ["HangulSyllables"] = new[] { 0xAC00, 0xD7A3 },
            ["PrivateUse"] = new[] { 0xE000, 0xF8FF, 0xF0000, 0xFFFFD, 0x100000, 0x10FFFD },
            ["CJKCompatibilityIdeographs"] = new[] { 0xF900, 0xFAFF },
            ["AlphabeticPresentationForms"] = new[] { 0xFB00, 0xFB4F },
            ["ArabicPresentationForms-A"] = new[] { 0xFB50, 0xFDFF },
            ["CombiningHalfMarks"] = new[] { 0xFE20, 0xFE2F },
            ["CJKCompatibilityForms"] = new[] { 0xFE30, 0xFE4F },
            ["SmallFormVariants"] = new[] { 0xFE50, 0xFE6F },
            ["ArabicPresentationForms-B"] = new[] { 0xFE70, 0xFEFE },
            ["Specials"] = new[] { 0xFEFF, 0xFEFF, 0xFFF0, 0xFFFD },
            ["HalfwidthandFullwidthForms"] = new[] { 0xFF00, 0xFFEF },
            ["OldItalic"] = new[] { 0x10300, 0x1032F },
            ["Gothic"] = new[] { 0x10330, 0x1034F },
            ["Deseret"] = new[] { 0x10400, 0x1044F },
            ["ByzantineMusicalSymbols"] = new[] { 0x1D000, 0x1D0FF },
            ["MusicalSymbols"] = new[] { 0x1D100, 0x1D1FF },
            ["MathematicalAlphanumericSymbols"] = new[] { 0x1D400, 0x1D7FF },
            ["CJKUnifiedIdeographsExtensionB"] = new[] { 0x20000, 0x2A6D6 },
            ["CJKCompatibilityIdeographsSupplement"] = new[] { 0x2F800, 0x2FA1F },
            ["Tags"] = new[] { 0xE0000, 0xE007F },
        };

        // Surrogate blocks name code points that cannot occur in a string, so they are valid but match nothing.
        d["HighSurrogates"] = new[] { 1, 0 };
        d["HighPrivateUseSurrogates"] = new[] { 1, 0 };
        d["LowSurrogates"] = new[] { 1, 0 };
        return d;
    }
}
