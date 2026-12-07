using System;
using System.Linq;
using System.Text.RegularExpressions;
using XmlZoat.Expressions.Regex;

namespace XmlZoat.UnitTests.RegexTranslation;

[TestFixture]
public class CodePointSetTests
{
    private static CodePointSet Set(params int[] bounds)
    {
        var s = new CodePointSet();
        for (int i = 0; i < bounds.Length; i += 2)
        {
            s.Add(bounds[i], bounds[i + 1]);
        }

        return s;
    }

    private static string Ranges(CodePointSet s) =>
        string.Join(",", Enumerable.Range(0, s.RangeCount).Select(i => s.Low(i) + "-" + s.High(i)));

    [Test]
    public void Add_MergesOverlappingAndAdjacentRanges()
    {
        CodePointSet s = Set(10, 20, 30, 40, 21, 29, 50, 50, 5, 9);

        Assert.That(Ranges(s), Is.EqualTo("5-40,50-50"));
    }

    [Test]
    public void Complement_ExcludesSurrogates()
    {
        CodePointSet s = Set(0x41, 0x5A).Complement();

        Assert.Multiple(() =>
        {
            Assert.That(s.Contains('A'), Is.False);
            Assert.That(s.Contains('a'), Is.True);
            Assert.That(s.Contains(0xD800), Is.False);
            Assert.That(s.Contains(0xE000), Is.True);
            Assert.That(s.Contains(0x10FFFF), Is.True);
        });
    }

    [Test]
    public void Subtract_RemovesTheOverlap()
    {
        CodePointSet s = Set(0, 100).Subtract(Set(10, 20, 50, 60, 99, 200));

        Assert.That(Ranges(s), Is.EqualTo("0-9,21-49,61-98"));
    }

    [Test]
    public void Subtract_OfDisjointRangesChangesNothing()
    {
        Assert.That(Ranges(Set(0, 5, 10, 15).Subtract(Set(6, 9))), Is.EqualTo("0-5,10-15"));
    }

    [Test]
    public void CaseClosure_AddsTheOtherCase()
    {
        CodePointSet s = Set('a', 'c').CaseClosure();

        Assert.That(Ranges(s), Is.EqualTo("65-67,97-99"));
    }

    [Test]
    public void ToPattern_OfAnEmptySet_MatchesNothing()
    {
        Assert.That(Regex.IsMatch("a", "^" + new CodePointSet().ToPattern() + "$"), Is.False);
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public void ToPattern_MatchesExactlyTheMembers_IncludingSupplementaryCharacters(int seed)
    {
        var rnd = new Random(seed);
        var set = new CodePointSet();
        for (int i = 0; i < 12; i++)
        {
            int lo = rnd.Next(2) == 0 ? rnd.Next(0, 0xFFFF) : rnd.Next(0x10000, 0x10FFFF);
            int hi = Math.Min(lo + rnd.Next(0, rnd.Next(2) == 0 ? 50 : 70000), 0x10FFFF);
            set.Add(lo, hi);
        }

        set = set.Subtract(Set(0xD800, 0xDFFF));
        var regex = new Regex("^" + set.ToPattern() + "$", RegexOptions.CultureInvariant);

        for (int i = 0; i < 4000; i++)
        {
            int cp = rnd.Next(3) == 0 && set.RangeCount > 0 ? set.Low(rnd.Next(set.RangeCount)) + rnd.Next(0, 2) : rnd.Next(0, 0x110000);
            if (cp > 0x10FFFF || (cp >= 0xD800 && cp <= 0xDFFF))
            {
                continue;
            }

            Assert.That(regex.IsMatch(char.ConvertFromUtf32(cp)), Is.EqualTo(set.Contains(cp)), "U+" + cp.ToString("X"));
        }
    }

    [Test]
    public void ToPattern_RangesSpanningSeveralHighSurrogates_AreExact()
    {
        CodePointSet set = Set(0x1F000, 0x20FFF);
        var regex = new Regex("^" + set.ToPattern() + "$", RegexOptions.CultureInvariant);

        Assert.Multiple(() =>
        {
            Assert.That(regex.IsMatch(char.ConvertFromUtf32(0x1EFFF)), Is.False);
            Assert.That(regex.IsMatch(char.ConvertFromUtf32(0x1F000)), Is.True);
            Assert.That(regex.IsMatch(char.ConvertFromUtf32(0x1FFFF)), Is.True);
            Assert.That(regex.IsMatch(char.ConvertFromUtf32(0x20000)), Is.True);
            Assert.That(regex.IsMatch(char.ConvertFromUtf32(0x20FFF)), Is.True);
            Assert.That(regex.IsMatch(char.ConvertFromUtf32(0x21000)), Is.False);
        });
    }
}
