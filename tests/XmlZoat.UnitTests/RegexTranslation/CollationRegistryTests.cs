using System;
using System.Globalization;
using System.Linq;
using XmlZoat.Expressions.Compilation;

namespace XmlZoat.UnitTests.RegexTranslation;

[TestFixture]
public class CollationRegistryTests
{
    private const string Reverse = "urn:test:reverse";
    private const string Folded = "urn:test:ignore-case";

    /// <summary>A user-written collation that sorts in reverse code point order and matches substrings exactly.</summary>
    private sealed class ReverseCollation : ICollation
    {
        public string Uri => Reverse;

        public int Compare(string x, string y) => string.CompareOrdinal(y, x);

        public bool AreEqual(string x, string y) => x == y;

        public int IndexOf(string source, string value, int startIndex, out int matchLength)
        {
            matchLength = value.Length;
            return source.IndexOf(value, startIndex, StringComparison.Ordinal);
        }
    }

    private static string Run(string expression, ICollationRegistry? registry = null, ICollation? defaultCollation = null)
    {
        var context = new StaticContext();
        if (registry is not null)
        {
            context.Collations = registry;
        }

        if (defaultCollation is not null)
        {
            context.DefaultCollation = defaultCollation;
        }

        CompiledExpression compiled = XPathCompiler.Compile(expression, context);
        return string.Join("|", compiled.Evaluate(compiled.CreateDynamicContext()).Select(i => i.GetStringValue()));
    }

    private static CollationRegistry RegistryWithCustomCollations()
    {
        CollationRegistry registry = CollationRegistry.Create();
        registry.Register(new ReverseCollation());
        registry.Register(StandardCollations.ForCulture(Folded, CultureInfo.InvariantCulture, CompareOptions.IgnoreCase));
        return registry;
    }

    [Test]
    public void Default_HoldsTheTwoStandardCollations()
    {
        Assert.That(CollationRegistry.Default.Uris, Is.EquivalentTo(new[] { StandardCollations.Codepoint.Uri, StandardCollations.HtmlAsciiCaseInsensitive.Uri }));
    }

    [Test]
    public void Default_IsReadOnly()
    {
        Assert.Throws<InvalidOperationException>(() => CollationRegistry.Default.Register(new ReverseCollation()));
    }

    [Test]
    public void Create_ReturnsAnIndependentWritableRegistry()
    {
        CollationRegistry registry = RegistryWithCustomCollations();

        Assert.Multiple(() =>
        {
            Assert.That(registry.Find(Reverse), Is.Not.Null);
            Assert.That(CollationRegistry.Default.Find(Reverse), Is.Null);
            Assert.That(CollationRegistry.Create().Find(Reverse), Is.Null);
        });
    }

    [Test]
    public void Register_ReplacesACollationWithTheSameUri()
    {
        CollationRegistry registry = CollationRegistry.Create();
        var replacement = new ReverseCollation();

        registry.Register(StandardCollations.ForCulture(Reverse, CultureInfo.InvariantCulture));
        registry.Register(replacement);

        Assert.That(registry.Find(Reverse), Is.SameAs(replacement));
    }

    [Test]
    public void Register_WithNull_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => CollationRegistry.Create().Register(null!));
    }

    [Test]
    public void Find_WithAnUnknownUri_ReturnsNull()
    {
        Assert.That(CollationRegistry.Default.Find("urn:nope"), Is.Null);
    }

    [TestCase("compare('a', 'b', '" + Reverse + "')", "1")]
    [TestCase("compare('a', 'b')", "-1")]
    [TestCase("min(('a', 'c', 'b'), '" + Reverse + "')", "c")]
    [TestCase("max(('a', 'c', 'b'), '" + Reverse + "')", "a")]
    [TestCase("contains('Hello', 'ELL', '" + Folded + "')", "true")]
    [TestCase("compare('a', 'A', '" + Folded + "')", "0")]
    [TestCase("count(distinct-values(('a', 'A'), '" + Folded + "'))", "1")]
    public void CustomCollationsAreUsableByUri(string expression, string expected) =>
        Assert.That(Run(expression, RegistryWithCustomCollations()), Is.EqualTo(expected));

    [Test]
    public void ACollationThatIsNotRegistered_RaisesFOCH0002()
    {
        var ex = Assert.Catch<XmlZoatException>(() => Run("compare('a', 'b', '" + Reverse + "')"));

        Assert.That(ex!.ErrorCode.LocalName, Is.EqualTo("FOCH0002"));
    }

    [Test]
    public void TheDefaultCollation_DrivesComparisonsAndDefaultCollationFunction()
    {
        ICollation folded = StandardCollations.ForCulture(Folded, CultureInfo.InvariantCulture, CompareOptions.IgnoreCase);

        Assert.Multiple(() =>
        {
            Assert.That(Run("'a' = 'A'", defaultCollation: folded), Is.EqualTo("true"));
            Assert.That(Run("'a' eq 'A'", defaultCollation: folded), Is.EqualTo("true"));
            Assert.That(Run("compare('a', 'A')", defaultCollation: folded), Is.EqualTo("0"));
            Assert.That(Run("default-collation()", defaultCollation: folded), Is.EqualTo(Folded));
            Assert.That(Run("'a' = 'A'"), Is.EqualTo("false"));
        });
    }

    [Test]
    public void ForCulture_WithNullArguments_Throws()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentNullException>(() => StandardCollations.ForCulture(null!, CultureInfo.InvariantCulture));
            Assert.Throws<ArgumentNullException>(() => StandardCollations.ForCulture(Folded, null!));
        });
    }
}
