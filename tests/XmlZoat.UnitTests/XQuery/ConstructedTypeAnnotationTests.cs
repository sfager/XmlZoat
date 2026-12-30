using System.Collections.Generic;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary>The type annotation of a constructed element follows the construction mode (XQuery 1.0 §3.7.1.3, §3.7.3.1).</summary>
[TestFixture]
public class ConstructedTypeAnnotationTests
{
    private static string Run(string query) =>
        XQueryExecutable.Compile(query).CreateEvaluator().SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });

    [TestCase("", "<e/>", "true")]
    [TestCase("declare construction strip; ", "<e/>", "true")]
    [TestCase("declare construction preserve; ", "<e/>", "false")]
    [TestCase("declare construction preserve; ", "element e {}", "false")]
    [TestCase("declare construction preserve; ", "<d><e/></d>/e", "false")]
    [TestCase("", "element e {}", "true")]
    public void AConstructedElement_IsUntypedOnlyUnderStrip(string prolog, string constructor, string untyped)
    {
        // Act
        string result = Run(prolog + "(" + constructor + " instance of element(*, xs:untyped), " + constructor + " instance of element(*, xs:anyType))");

        // Assert
        Assert.That(result, Is.EqualTo(untyped + " true"));
    }

    [Test]
    public void AConstructedElementUnderPreserve_StillAtomizesToAnUntypedAtomicValue()
    {
        // Act
        string result = Run("declare construction preserve; data(<e>5</e>) instance of xs:untypedAtomic");

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }
}
