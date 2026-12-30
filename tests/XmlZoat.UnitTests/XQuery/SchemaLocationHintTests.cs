using System.Collections.Generic;
using System.IO;
using System.Text;
using XmlZoat.XQuery;

namespace XmlZoat.UnitTests.XQuery;

/// <summary><c>import schema</c> reads its location hints when the host asks for it, and only through the host's resolver (XQuery 1.0 §4.10).</summary>
[TestFixture]
public class SchemaLocationHintTests
{
    private const string Xs = "xmlns:xs='http://www.w3.org/2001/XMLSchema'";

    private static readonly Dictionary<string, string> Documents = new()
    {
        ["http://example.org/s/main.xsd"] = "<xs:schema " + Xs + " targetNamespace='urn:a' xmlns:b='urn:b'><xs:import namespace='urn:b' schemaLocation='other.xsd'/>"
            + "<xs:element name='n' type='b:small'/></xs:schema>",
        ["http://example.org/s/other.xsd"] = "<xs:schema " + Xs + " targetNamespace='urn:b'><xs:simpleType name='small'><xs:restriction base='xs:integer'/></xs:simpleType></xs:schema>",
        ["http://example.org/s/more.xsd"] = "<xs:schema " + Xs + " targetNamespace='urn:a'><xs:element name='m' type='xs:boolean'/></xs:schema>",
        ["http://example.org/s/broken.xsd"] = "<xs:schema " + Xs,
    };

    private const string Import = "import schema namespace a = 'urn:a' at ";

    private static string Run(string query, bool read = true, MapResolver? resolver = null, bool withResolver = true)
    {
        var options = new XQueryOptions
        {
            BaseUri = "http://example.org/q/query.xq",
            ReadSchemaLocationHints = read,
            Resolver = withResolver ? resolver ?? new MapResolver() : null,
        };
        return XQueryExecutable.Compile(query, options).CreateEvaluator()
            .SerializeToString(new Dictionary<string, string> { ["omit-xml-declaration"] = "yes" });
    }

    [TestCase(Import + "'http://example.org/s/main.xsd'; data(validate { <a:n>7</a:n> }) instance of xs:integer")]
    [TestCase(Import + "'../s/main.xsd'; data(validate { <a:n>7</a:n> }) instance of xs:integer")]
    [TestCase(Import + "'../s/main.xsd', '../s/more.xsd'; (data(validate { <a:n>7</a:n> }) instance of xs:integer) and data(validate { <a:m>true</a:m> })")]
    public void TheHintedDocuments_AreTheSchema(string query)
    {
        // Act
        string result = Run(query);

        // Assert
        Assert.That(result, Is.EqualTo("true"));
    }

    [TestCase(Import + "'../s/main.xsd'; 1", false, true, "XQST0009")]
    [TestCase(Import + "'../s/main.xsd'; 1", true, false, "XQST0059")]
    [TestCase(Import + "'../s/absent.xsd'; 1", true, true, "XQST0059")]
    [TestCase(Import + "'../s/broken.xsd'; 1", true, true, "XQST0059")]
    [TestCase(Import + "'../s/other.xsd'; 1", true, true, "XQST0059")]
    [TestCase("import schema namespace a = 'urn:a'; 1", true, true, "XQST0059")]
    public void ASchemaThatCannotBeHad_IsAnError(string query, bool read, bool withResolver, string code)
    {
        // Act
        XmlZoatException error = Assert.Catch<XmlZoatException>(() => Run(query, read, withResolver: withResolver))!;

        // Assert
        Assert.That(error.ErrorCode.LocalName, Is.EqualTo(code));
    }

    [Test]
    public void ASuppliedSchema_IsTakenAndNothingIsRead()
    {
        // Arrange
        var resolver = new MapResolver();
        var options = new XQueryOptions { ReadSchemaLocationHints = true, Resolver = resolver };
        options.Schemas.Add(SchemaSet.Parse(Documents["http://example.org/s/more.xsd"]));

        // Act
        XQueryExecutable.Compile(Import + "'http://example.org/s/main.xsd'; 1", options);

        // Assert
        Assert.That(resolver.Requests, Is.Empty);
    }

    [Test]
    public void HintsNotAskedFor_AreNotRead()
    {
        // Arrange
        var resolver = new MapResolver();

        // Act
        Assert.Catch<XmlZoatException>(() => Run(Import + "'http://example.org/s/main.xsd'; 1", read: false, resolver));

        // Assert
        Assert.That(resolver.Requests, Is.Empty);
    }

    private sealed class MapResolver : IResourceResolver
    {
        public List<string> Requests { get; } = new();

        public Stream? Open(ResourceRequest request)
        {
            Requests.Add(request.AbsoluteUri);
            return Documents.TryGetValue(request.AbsoluteUri, out string? text) ? new MemoryStream(Encoding.UTF8.GetBytes(text)) : null;
        }
    }
}
