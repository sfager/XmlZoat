using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Xml.Parsing;
using XmlZoat.Xslt;

namespace XmlZoat.Conformance.Harness;

/// <summary>
/// Runs XSLT suite test cases against the XSLT 2.0 processor (design.md Section 14). A test case names a stylesheet,
/// optionally a source document, an initial mode or an initial template, and its result is checked by assertions over
/// the principal result document (<c>$result</c>).
/// </summary>
public sealed class XsltEngine : ITestEngine
{
    private const string ResultVariable = "result";

    /// <inheritdoc />
    public EngineResult Execute(ConformanceTestCase testCase, RunProfile profile, CancellationToken cancellationToken)
    {
        XElement? test = testCase.Element.Elements().FirstOrDefault(e => e.Name.LocalName == "test");
        XElement? stylesheet = test?.Elements().FirstOrDefault(e => e.Name.LocalName == "stylesheet");
        string stylesheetDirectory = testCase.BaseDirectory;
        if (stylesheet is null && testCase.Environment?.Element.Elements().FirstOrDefault(e => e.Name.LocalName == "stylesheet") is { } shared)
        {
            // An environment can supply the stylesheet, relative to the environment (the test cases of a set share one).
            stylesheet = shared;
            stylesheetDirectory = testCase.Environment.BaseDirectory;
        }

        if (test is null || stylesheet is null || (string?)stylesheet.Attribute("file") is not { } file)
        {
            return EngineResult.NotImplemented("The test case has no stylesheet file (packages and other forms are not supported yet).");
        }

        string stylesheetPath = Path.GetFullPath(Path.Combine(stylesheetDirectory, file));
        try
        {
            var options = new XsltOptions
            {
                Resolver = new FileSystemResourceResolver(AllowedRoot(testCase.BaseDirectory)),
                VersionMode = profile.Run == "xslt10" ? XsltVersionMode.Auto : XsltVersionMode.Force20,
            };
            var sourceSchemas = new List<SchemaSet>();
            foreach (XElement schema in testCase.Environment?.Element.Elements().Where(e => e.Name.LocalName == "schema") ?? Enumerable.Empty<XElement>())
            {
                // A schema of the environment is one the stylesheet imports or one that assesses the source; one that does not compile is left out.
                string schemaPath = Path.GetFullPath(Path.Combine(testCase.Environment!.BaseDirectory, (string?)schema.Attribute("file") ?? string.Empty));
                try
                {
                    SchemaSet set = SchemaSet.Compile(new[] { schemaPath }, new FileSystemResourceResolver(Path.GetDirectoryName(schemaPath)!), SchemaVersion.Xsd11);
                    // Every schema is also one the stylesheet can import, so the types of a validated source are those the stylesheet sees.
                    options.Schemas.Add(set);
                    if (((string?)schema.Attribute("role")) != "stylesheet-import")
                    {
                        sourceSchemas.Add(set);
                    }
                }
                catch (XmlZoatException)
                {
                }
            }

            XsltExecutable executable = XsltExecutable.Load(new Uri(stylesheetPath).AbsoluteUri, options);
            XsltTransformer transformer = executable.CreateTransformer();
            if (test.Elements().FirstOrDefault(e => e.Name.LocalName == "initial-template") is { } template && QName(template, "name") is { } templateName)
            {
                transformer.WithInitialTemplate(templateName);
            }

            if (test.Elements().FirstOrDefault(e => e.Name.LocalName == "initial-mode") is { } mode && QName(mode, "name") is { } modeName)
            {
                transformer.WithInitialMode(modeName);
            }

            foreach (XElement parameter in (testCase.Environment?.Element.Elements().Where(e => e.Name.LocalName == "param") ?? Enumerable.Empty<XElement>()).Concat(test.Elements().Where(e => e.Name.LocalName == "param")))
            {
                if (((string?)parameter.Attribute("static"))?.Trim() is "yes" or "true")
                {
                    return EngineResult.NotImplemented("Static parameters are XSLT 3.0.");
                }

                if (QName(parameter, "name") is { } parameterName && (string?)parameter.Attribute("select") is { } select)
                {
                    var parameterContext = new StaticContext();
                    CompiledExpression compiled = XPathCompiler.Compile(select, parameterContext);
                    transformer.WithParameter(parameterName, XdmValue.From(compiled.Evaluate(compiled.CreateDynamicContext())));
                }
            }

            var messages = new List<Item[]>();
            transformer.WithMessageHandler(m => messages.Add(m.ToItems()));
            // A source with a uri and a validation is one doc() returns, validated.
            foreach (XElement document in testCase.Environment?.Element.Elements().Where(e => e.Name.LocalName == "source" && e.Attribute("uri") is not null && (string?)e.Attribute("validation") is "strict" or "lax") ?? Enumerable.Empty<XElement>())
            {
                string path = Path.GetFullPath(Path.Combine(testCase.Environment!.BaseDirectory, (string)document.Attribute("file")!));
                using FileStream documentStream = File.OpenRead(path);
                XdmNode loaded = XdmDocument.Load(documentStream, new Uri(path).AbsoluteUri);
                foreach (SchemaSet set in sourceSchemas.Concat(options.Schemas))
                {
                    if (new ImportedSchema(set).Validate((NodeItem)loaded.Item) is { } validated)
                    {
                        transformer.PreloadedDocuments[new Uri(path).AbsoluteUri] = validated;
                        break;
                    }
                }
            }

            XdmNode? source = null;
            XElement? sourceElement = testCase.Environment?.Element.Elements().FirstOrDefault(e => e.Name.LocalName == "source" && ((string?)e.Attribute("role") is "." or null));
            if (sourceElement?.Elements().FirstOrDefault(e => e.Name.LocalName == "content") is { } content)
            {
                source = XdmDocument.Parse(content.Value.TrimStart(), new Uri(InlineSourcePath(testCase)).AbsoluteUri);
            }
            else if (sourceElement is not null && (string?)sourceElement.Attribute("file") is { } sourceFile)
            {
                string sourcePath = Path.GetFullPath(Path.Combine(testCase.Environment!.BaseDirectory, sourceFile));
                using FileStream stream = File.OpenRead(sourcePath);
                source = XdmDocument.Load(stream, new Uri(sourcePath).AbsoluteUri);
            }

            // A source that refers to its schema (role "source-reference") is one the processor validates with that schema, as a schema-aware processor does with xsi:schemaLocation.
            bool refersToSchema = testCase.Environment?.Element.Elements().Any(e => e.Name.LocalName == "schema" && (string?)e.Attribute("role") == "source-reference") == true;
            if (source is not null && ((string?)sourceElement?.Attribute("validation") is "strict" or "lax" || refersToSchema))
            {
                // A source the environment asks to have validated is replaced by the validated document, by the first schema that can assess it.
                foreach (SchemaSet set in sourceSchemas.Concat(options.Schemas))
                {
                    if (new ImportedSchema(set).Validate((NodeItem)source.Item) is { } validated)
                    {
                        source = new XdmNode(validated);
                        break;
                    }
                }
            }

            if (source is not null && (string?)sourceElement?.Attribute("select") is { } sourceSelect)
            {
                // The initial context item is what the select expression picks from the source document.
                var selectContext = new StaticContext();
                CompiledExpression selectCompiled = XPathCompiler.Compile(sourceSelect, selectContext);
                DynamicContext selectDynamic = selectCompiled.CreateDynamicContext();
                selectDynamic.SetFocus(source.Item, 1, 1);
                Item[] selected = selectCompiled.Evaluate(selectDynamic);
                source = selected.Length == 1 && selected[0] is NodeItem selectedNode ? new XdmNode(selectedNode) : source;
            }

            XdmNode result = transformer.Transform(source, cancellationToken);
            string? serialized = null;
            if (NeedsSerialization(testCase.Expected))
            {
                XmlZoat.Xslt.XsltResultDocument? principal = transformer.ResultDocuments.FirstOrDefault(d => d.Uri.Length == 0);
                if (principal is not null)
                {
                    return EngineResult.Success(new Outcome(new Item[] { result.Item }) { Serialized = principal.Serialize(), Messages = messages, ResultDocuments = ResultDocuments(transformer), Schemas = options.Schemas.ToArray() });
                }

                XmlZoat.Serialization.SerializationOptions serializationOptions = executable.Program.Outputs.Options(string.Empty, null, null, result.Item as NodeItem);
                using var bytes = new MemoryStream();
                XmlZoat.Serialization.Serializer.Write(new Item[] { result.Item }, bytes, serializationOptions);

                // The bytes are read back in the output encoding, so a byte order mark shows as U+FEFF.
                serialized = System.Text.Encoding.GetEncoding(serializationOptions.EncodingName).GetString(bytes.ToArray());
            }

            List<KeyValuePair<string, Outcome>> secondary = ResultDocuments(transformer);
            return EngineResult.Success(new Outcome(new Item[] { result.Item }) { Serialized = serialized, Messages = messages, ResultDocuments = secondary, Schemas = options.Schemas.ToArray() });
        }
        catch (XsltNotImplementedException ex)
        {
            return EngineResult.NotImplemented(ex.Message);
        }
        catch (XmlZoatException ex)
        {
            return EngineResult.Error(ex.ErrorCode.LocalName, ex.Message);
        }
    }

    /// <inheritdoc />
    public string? Check(Assertion assertion, EngineResult result, ConformanceTestCase testCase)
    {
        var outcome = (Outcome)result.Value!;
        try
        {
            switch (assertion)
            {
                case ValueAssertion value:
                    return CheckValue(value, outcome);
                case OtherAssertion { Kind: "assert-message" }:
                    return CheckMessages(assertion, outcome, testCase);
                case OtherAssertion { Kind: "assert-result-document" }:
                    return CheckResultDocument(assertion, outcome, testCase);
                case XmlAssertion xml when xml.Element.Name.LocalName == "assert-xml":
                    return CheckXml(xml, outcome);
                case XmlAssertion serialization when serialization.Element.Name.LocalName == "assert-serialization":
                    return string.Equals(Lf(outcome.Serialized)?.Trim(), Lf(serialization.ExpectedXml)!.Trim(), StringComparison.Ordinal)
                        ? null
                        : "Expected the serialization '" + serialization.ExpectedXml.Trim() + "' but got '" + outcome.Serialized + "'.";
                default:
                    return "Assertion " + assertion.Element.Name.LocalName + " is not supported by the XSLT adapter yet.";
            }
        }
        catch (XmlZoatException ex)
        {
            return "Evaluating the assertion raised " + ex.ErrorCode.LocalName + ": " + ex.Message;
        }
    }

    private static List<KeyValuePair<string, Outcome>> ResultDocuments(XmlZoat.Xslt.XsltTransformer transformer)
    {
        var secondary = new List<KeyValuePair<string, Outcome>>();
        foreach (XmlZoat.Xslt.XsltResultDocument document in transformer.ResultDocuments)
        {
            secondary.Add(new KeyValuePair<string, Outcome>(document.Uri, new Outcome(new Item[] { document.Document.Item }) { Serialized = document.Serialize() }));
        }

        return secondary;
    }

    /// <summary>An <c>assert-result-document</c> holds if the result document of that URI satisfies the assertions inside it.</summary>
    private string? CheckResultDocument(Assertion assertion, Outcome outcome, ConformanceTestCase testCase)
    {
        string uri = (string?)assertion.Element.Attribute("uri") ?? string.Empty;
        foreach (KeyValuePair<string, Outcome> document in outcome.ResultDocuments)
        {
            if (document.Key == uri || document.Key.EndsWith("/" + uri, StringComparison.Ordinal))
            {
                foreach (XElement child in assertion.Element.Elements())
                {
                    if (AssertionEvaluator.Evaluate(Assertion.Parse(child, testCase.BaseDirectory), EngineResult.Success(document.Value), this, testCase) is { } failure)
                    {
                        return "Result document " + uri + ": " + failure;
                    }
                }

                return null;
            }
        }

        return "No result document was written to " + uri + " (" + outcome.ResultDocuments.Count + " result documents).";
    }

    /// <summary>An <c>assert-message</c> holds if some message satisfies every assertion inside it.</summary>
    private string? CheckMessages(Assertion assertion, Outcome outcome, ConformanceTestCase testCase)
    {
        var inner = assertion.Element.Elements().Select(e => Assertion.Parse(e, testCase.BaseDirectory)).ToList();
        string lastReason = string.Empty;
        foreach (Item[] message in outcome.Messages)
        {
            var asResult = new Outcome(message) { Serialized = string.Join(" ", message.Select(i => i.GetStringValue())) };
            bool all = true;
            foreach (Assertion a in inner)
            {
                if (AssertionEvaluator.Evaluate(a, EngineResult.Success(asResult), this, testCase) is { } reason)
                {
                    lastReason = reason;
                    all = false;
                    break;
                }
            }

            if (all)
            {
                return null;
            }
        }

        return "No message satisfied the assert-message assertions (" + outcome.Messages.Count + " messages: "
            + string.Join(" | ", outcome.Messages.Select(m => XmlZoat.Serialization.Serializer.ToString(m).Replace("\n", " "))) + "; last failure: " + lastReason + ").";
    }

    /// <summary>The directory the stylesheet modules and source documents of a test may be read from: the root of the suite.</summary>
    private static string AllowedRoot(string testSetDirectory)
    {
        for (string? directory = testSetDirectory; directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (File.Exists(Path.Combine(directory, "catalog.xml")))
            {
                return directory;
            }
        }

        return testSetDirectory;
    }

    /// <summary>A QName attribute of a catalog element: <c>local</c>, <c>prefix:local</c> or <c>Q{uri}local</c>.</summary>
    private static XdmQName? QName(XElement element, string attribute)
    {
        string? text = ((string?)element.Attribute(attribute))?.Trim();
        if (text is null || text.Length == 0)
        {
            return null;
        }

        if (text.StartsWith("Q{", StringComparison.Ordinal) || text.StartsWith("{", StringComparison.Ordinal))
        {
            int open = text.IndexOf('{');
            int close = text.IndexOf('}');
            return new XdmQName(string.Empty, text.Substring(open + 1, close - open - 1), text.Substring(close + 1));
        }

        int colon = text.IndexOf(':');
        if (colon < 0)
        {
            return new XdmQName(string.Empty, text);
        }

        string prefix = text.Substring(0, colon);
        XNamespace ns = element.GetNamespaceOfPrefix(prefix) ?? XNamespace.None;
        return new XdmQName(prefix, ns.NamespaceName, text.Substring(colon + 1));
    }

    private static string? Lf(string? text) => text?.Replace("\r\n", "\n");

    /// <summary>The base URI of an inline source: the test-set file that holds its content, which is what the suite's expected base URIs name.</summary>
    private static string InlineSourcePath(ConformanceTestCase testCase)
    {
        string directory = testCase.Environment!.BaseDirectory;
        string testSetFile = Path.Combine(directory, "_" + testCase.TestSet + "-test-set.xml");
        return File.Exists(testSetFile) ? testSetFile : Path.Combine(directory, "inline.xml");
    }

    private static bool NeedsSerialization(Assertion? assertion) =>
        assertion switch
        {
            null => false,
            CompositeAssertion composite => composite.Children.Any(NeedsSerialization),
            _ => assertion.Element.Name.LocalName is "serialization-matches" or "assert-serialization" or "assert-serialization-error",
        };

    /// <summary>The assertion being checked: the prefixes in scope on it are the prefixes its XPath expression may use.</summary>
    [ThreadStatic]
    private static XElement? _assertionElement;

    private static string? CheckValue(ValueAssertion a, Outcome o)
    {
        _assertionElement = a.Element;
        switch (a.Kind)
        {
            case ValueAssertionKind.Empty:
                return o.Items.Length == 0 ? null : "Expected the empty sequence.";
            case ValueAssertionKind.True:
                return Holds(o, "$result") ? null : "Expected true().";
            case ValueAssertionKind.False:
                return Holds(o, "not($result)") ? null : "Expected false().";
            case ValueAssertionKind.XPath:
                return Holds(o, "boolean(" + a.Text + ")") ? null : "The assertion '" + a.Text.Trim() + "' did not hold for " + Describe(o.Items);
            case ValueAssertionKind.Eq:
                return Holds(o, "$result eq (" + a.Text + ")") ? null : "Expected " + a.Text + " but got " + Describe(o.Items);
            case ValueAssertionKind.StringValue:
                string actual = string.Join(" ", o.Items.Select(i => i.GetStringValue()));
                string expected = a.Text;
                if (a.NormalizeSpace)
                {
                    actual = NormalizeSpace(actual);
                    expected = NormalizeSpace(expected);
                }

                return string.Equals(actual, expected, StringComparison.Ordinal) ? null : "Expected string value '" + expected + "' but got '" + actual + "'.";
            case ValueAssertionKind.SerializationMatches:
                string flags = (string?)a.Element.Attribute("flags") ?? string.Empty;
                return Holds(o, "matches($s, $p, $f)", Variable("s", o.Serialized ?? string.Empty), Variable("p", a.Text), Variable("f", flags))
                    ? null
                    : "The serialization '" + o.Serialized + "' does not match '" + a.Text + "'.";
            default:
                return "Assertion " + a.Kind + " is not supported by the XSLT adapter yet.";
        }
    }

    private static KeyValuePair<string, Item[]> Variable(string name, string value) =>
        new(name, new Item[] { new StringValue(value, XmlZoat.Core.Types.BuiltInTypes.String) });

    private static string? CheckXml(XmlAssertion a, Outcome o)
    {
        Item[] expected = Evaluate(o, "$w/w/node()[not(self::text()[normalize-space(.) = ''] and ../*)]", new KeyValuePair<string, Item[]>("w", new Item[] { NodeItem.Root(XmlReaderParser.Load("<w>" + System.Text.RegularExpressions.Regex.Replace(a.ExpectedXml, @"^[﻿\s]*<\?xml[^>]*\?>", string.Empty) + "</w>")) }));
        Item[] actual = Evaluate(o, "for $i in $result return if ($i instance of document-node()) then $i/node()[not(self::text()[normalize-space(.) = ''] and ../*)] else $i");
        bool equal = Holds(o, "deep-equal($a, $b)", new KeyValuePair<string, Item[]>("a", UntypedCopy.Of(actual)), new KeyValuePair<string, Item[]>("b", expected));
        return equal ? null : "The result is not equal to the expected XML " + a.ExpectedXml + " (got " + XmlZoat.Serialization.Serializer.ToString(actual).Replace("\n", " ") + ")";
    }

    private static bool Holds(Outcome o, string expression, params KeyValuePair<string, Item[]>[] extra)
    {
        Item[] r = Evaluate(o, expression, extra);
        return r.Length == 1 && r[0].GetStringValue() == "true";
    }

    private static Item[] Evaluate(Outcome o, string expression, params KeyValuePair<string, Item[]>[] extra)
    {
        var context = new StaticContext();
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (XElement scope in _assertionElement?.AncestorsAndSelf() ?? Enumerable.Empty<XElement>())
        {
            foreach (XAttribute attribute in scope.Attributes())
            {
                if (attribute.IsNamespaceDeclaration && attribute.Name.LocalName != "xmlns" && declared.Add(attribute.Name.LocalName))
                {
                    context.DeclareNamespace(attribute.Name.LocalName, attribute.Value);
                }
            }
        }

        // The assertions of the suite write names as Q{uri}local, which XPath 2.0 does not have: each uri gets a prefix of its own.
        var generated = new Dictionary<string, string>(StringComparer.Ordinal);
        expression = System.Text.RegularExpressions.Regex.Replace(expression, @"Q\{([^}]*)\}", m =>
        {
            if (!generated.TryGetValue(m.Groups[1].Value, out string? prefix))
            {
                prefix = "zq" + generated.Count;
                generated[m.Groups[1].Value] = prefix;
                context.DeclareNamespace(prefix, m.Groups[1].Value);
            }

            return prefix + ":";
        });

        if (o.Schemas.Length > 0)
        {
            context.SchemaProvider = new SchemaSetProvider(o.Schemas);
            foreach (SchemaSet set in o.Schemas)
            {
                context.ImportedSchemas.Add(new ImportedSchema(set));
            }
        }

        var bindings = new List<KeyValuePair<int, Item[]>>
        {
            new(context.DeclareVariable(new XdmQName(string.Empty, ResultVariable)), o.Items),
        };
        foreach (KeyValuePair<string, Item[]> variable in extra)
        {
            bindings.Add(new KeyValuePair<int, Item[]>(context.DeclareVariable(new XdmQName(string.Empty, variable.Key)), variable.Value));
        }

        CompiledExpression compiled = XPathCompiler.Compile(expression, context);
        DynamicContext dynamic = compiled.CreateDynamicContext();
        foreach (KeyValuePair<int, Item[]> binding in bindings)
        {
            dynamic.Variables[binding.Key] = new SequenceValue(binding.Value);
        }

        // The principal result is also the context item of an assertion.
        if (o.Items.Length == 1)
        {
            dynamic.SetFocus(o.Items[0], 1, 1);
        }

        return compiled.Evaluate(dynamic);
    }

    private static string Describe(Item[] items) =>
        items.Length == 0 ? "()" : "(" + string.Join(", ", items.Take(5).Select(i => i.GetStringValue())) + (items.Length > 5 ? ", ..." : string.Empty) + ")";

    private static string NormalizeSpace(string s) => string.Join(" ", s.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));

    private sealed class Outcome
    {
        public Outcome(Item[] items) => Items = items;

        public Item[] Items { get; }

        public string? Serialized { get; init; }

        public List<Item[]> Messages { get; init; } = new();

        public List<KeyValuePair<string, Outcome>> ResultDocuments { get; init; } = new();

        /// <summary>The schemas of the environment, which are in scope for the XPath of an assertion.</summary>
        public SchemaSet[] Schemas { get; init; } = Array.Empty<SchemaSet>();
    }
}
