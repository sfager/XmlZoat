using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

namespace XmlZoat.Conformance.Harness;

/// <summary>
/// Adapter for the W3C XInclude suite. A test processes the document named by <c>href</c> in the collection's
/// <c>basedir</c>. A success test passes if the result is the same infoset as the expected output file: the same elements,
/// attributes (in any order, ignoring namespace declarations), text, comments and processing instructions. An error test
/// passes if the processor raises any <see cref="XmlZoatException"/>.
/// </summary>
public sealed class XIncludeEngine : ITestEngine
{
    public EngineResult Execute(ConformanceTestCase testCase, RunProfile profile, CancellationToken cancellationToken)
    {
        string suiteRoot = ConformanceRun.SuiteDirectory("xinclude")!;
        string href = (string?)testCase.Element.Attribute("href") ?? string.Empty;
        string uri = new Uri(Path.GetFullPath(Path.Combine(testCase.BaseDirectory, href))).AbsoluteUri;
        var options = new XIncludeOptions { Resolver = new FileSystemResourceResolver(suiteRoot) };
        try
        {
            XdmNode result = XIncludeProcessor.Load(uri, options);
            return EngineResult.Success(XmlZoat.Serialization.Serializer.ToString(result.Node));
        }
        catch (XmlZoatException ex)
        {
            return EngineResult.Error(ex.ErrorCode.LocalName, ex.Message);
        }
    }

    public string? Check(Assertion assertion, EngineResult result, ConformanceTestCase testCase)
    {
        if (assertion is not XIncludeOutputAssertion output)
        {
            return "Unexpected assertion " + assertion;
        }

        if (output.ExpectedFile is null || !File.Exists(output.ExpectedFile))
        {
            return "The expected output file '" + output.ExpectedFile + "' does not exist.";
        }

        try
        {
            XDocument expected = Load(File.ReadAllBytes(output.ExpectedFile));
            XDocument actual = Load(Encoding.UTF8.GetBytes((string)result.Value!));
            return Compare(expected, actual);
        }
        catch (XmlException ex)
        {
            return "Cannot compare: " + ex.Message;
        }
    }

    private static XDocument Load(byte[] bytes)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var stream = new MemoryStream(bytes);
        using XmlReader reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static string? Compare(XDocument expected, XDocument actual) =>
        CompareLists(Normalize(expected.Nodes()), Normalize(actual.Nodes()), "/");

    private static List<XNode> Normalize(IEnumerable<XNode> nodes)
    {
        // Merge adjacent text; CDATA is text. Top-level whitespace is not content.
        var list = new List<XNode>();
        foreach (XNode node in nodes)
        {
            if (node is XText text)
            {
                if (list.Count > 0 && list[list.Count - 1] is XText previous)
                {
                    list[list.Count - 1] = new XText(previous.Value + text.Value);
                }
                else
                {
                    list.Add(new XText(text.Value));
                }
            }
            else if (node is not XDocumentType)
            {
                list.Add(node);
            }
        }

        return list;
    }

    private static string? CompareLists(List<XNode> expected, List<XNode> actual, string path)
    {
        if (path == "/")
        {
            expected = expected.Where(n => n is not XText t || t.Value.Trim().Length > 0).ToList();
            actual = actual.Where(n => n is not XText t || t.Value.Trim().Length > 0).ToList();
        }

        if (expected.Count != actual.Count)
        {
            return path + ": expected " + expected.Count + " child nodes but got " + actual.Count + ".";
        }

        for (int i = 0; i < expected.Count; i++)
        {
            string? difference = CompareNodes(expected[i], actual[i], path + "[" + (i + 1) + "]");
            if (difference is not null)
            {
                return difference;
            }
        }

        return null;
    }

    private static string? CompareNodes(XNode expected, XNode actual, string path)
    {
        if (expected.NodeType != actual.NodeType)
        {
            return path + ": expected a " + expected.NodeType + " but got a " + actual.NodeType + ".";
        }

        switch (expected)
        {
            case XElement e:
                var a = (XElement)actual;
                if (e.Name != a.Name)
                {
                    return path + ": expected <" + e.Name + "> but got <" + a.Name + ">.";
                }

                path += "/" + e.Name.LocalName;
                var expectedAttributes = e.Attributes().Where(x => !x.IsNamespaceDeclaration).OrderBy(x => x.Name.NamespaceName, StringComparer.Ordinal).ThenBy(x => x.Name.LocalName, StringComparer.Ordinal).ToList();
                var actualAttributes = a.Attributes().Where(x => !x.IsNamespaceDeclaration).OrderBy(x => x.Name.NamespaceName, StringComparer.Ordinal).ThenBy(x => x.Name.LocalName, StringComparer.Ordinal).ToList();
                if (!expectedAttributes.Select(x => x.Name + "=" + x.Value).SequenceEqual(actualAttributes.Select(x => x.Name + "=" + x.Value)))
                {
                    return path + ": expected attributes [" + string.Join(" ", expectedAttributes) + "] but got [" + string.Join(" ", actualAttributes) + "].";
                }

                return CompareLists(Normalize(e.Nodes()), Normalize(a.Nodes()), path);
            case XText t:
                return t.Value == ((XText)actual).Value ? null : path + ": expected text '" + t.Value + "' but got '" + ((XText)actual).Value + "'.";
            case XComment c:
                return c.Value == ((XComment)actual).Value ? null : path + ": comments differ.";
            case XProcessingInstruction p:
                var q = (XProcessingInstruction)actual;
                return p.Target == q.Target && p.Data == q.Data ? null : path + ": processing instructions differ.";
            default:
                return null;
        }
    }
}
