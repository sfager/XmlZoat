using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using XmlZoat.Core.Items;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Comparison;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Parsing;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Xml.Parsing;

namespace XmlZoat.Conformance.Harness;

/// <summary>
/// Runs QT3 test cases against the XPath 2.0 engine (design.md Section 14). A test case's environment
/// supplies the context item, variables, namespaces, collations and the documents <c>fn:doc</c> and
/// <c>fn:collection</c> can reach; assertions are checked by evaluating XPath over the result.
/// </summary>
public sealed class Qt3XPathEngine : ITestEngine
{
    private const string ResultVariable = "result";

    private readonly bool _xquery;

    /// <summary>Creates the adapter; <paramref name="xquery"/> compiles each test as XQuery 1.0 instead of XPath 2.0.</summary>
    public Qt3XPathEngine(bool xquery = false) => _xquery = xquery;

    /// <inheritdoc />
    public EngineResult Execute(ConformanceTestCase testCase, RunProfile profile, CancellationToken cancellationToken)
    {
        var setup = new Setup(testCase);
        string query = QueryText(testCase);
        try
        {
            StaticContext context = setup.CreateStaticContext();
            context.Level = _xquery ? LanguageLevel.XQuery10 : LanguageLevel.XPath20;
            var slots = new List<KeyValuePair<int, Item[]>>();
            foreach (KeyValuePair<string, Item[]> variable in setup.Variables(_xquery))
            {
                slots.Add(new KeyValuePair<int, Item[]>(context.DeclareVariable(new XdmQName(string.Empty, variable.Key)), variable.Value));
            }

            CompiledExpression compiled = _xquery ? XPathCompiler.CompileModule(query, context) : XPathCompiler.Compile(query, context);
            DynamicContext dynamic = compiled.CreateDynamicContext();
            dynamic.CancellationToken = cancellationToken;
            foreach (KeyValuePair<int, Item[]> slot in slots)
            {
                dynamic.Variables[slot.Key] = new SequenceValue(slot.Value);
            }

            if (setup.ContextItem is not null)
            {
                dynamic.SetFocus(setup.ContextItem, 1, 1);
            }

            Item[] items = compiled.Evaluate(dynamic);
            string? serialized = null;
            if (NeedsSerialization(testCase.Expected))
            {
                var parameters = new List<KeyValuePair<string, string>>();
                foreach (KeyValuePair<XdmQName, string> option in compiled.Options)
                {
                    if (option.Key.NamespaceUri == XmlZoat.Serialization.SerializationOptions.ParameterNamespace)
                    {
                        parameters.Add(new KeyValuePair<string, string>(option.Key.LocalName, option.Value));
                    }
                }

                serialized = XmlZoat.Serialization.Serializer.ToString(items, XmlZoat.Serialization.SerializationOptions.FromParameters(parameters));
            }

            return EngineResult.Success(new Outcome(items, setup) { Serialized = serialized });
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
                case XmlAssertion xml when xml.Element.Name.LocalName == "assert-xml":
                    return CheckXml(xml, outcome);
                case XmlAssertion serialization when serialization.Element.Name.LocalName == "assert-serialization":
                    return string.Equals(outcome.Serialized?.Trim(), serialization.ExpectedXml.Trim(), StringComparison.Ordinal)
                        ? null
                        : "Expected the serialization '" + serialization.ExpectedXml.Trim() + "' but got '" + outcome.Serialized + "'.";
                default:
                    return "Assertion " + assertion.Element.Name.LocalName + " is not supported by the XPath 2.0 adapter.";
            }
        }
        catch (XmlZoatException ex)
        {
            return "Evaluating the assertion raised " + ex.ErrorCode.LocalName + ": " + ex.Message;
        }
    }

    /// <summary>Whether an assertion looks at the serialized result, so the result must be serialized (and a serialization error is the outcome).</summary>
    private static bool NeedsSerialization(Assertion? assertion) =>
        assertion switch
        {
            null => false,
            CompositeAssertion composite => composite.Children.Any(NeedsSerialization),
            ErrorAssertion error => error.Serialization,
            _ => assertion.Element.Name.LocalName is "serialization-matches" or "assert-serialization",
        };

    private static string? CheckValue(ValueAssertion a, Outcome o)
    {
        Item[] items = o.Items;
        switch (a.Kind)
        {
            case ValueAssertionKind.Empty:
                return items.Length == 0 ? null : "Expected the empty sequence but got " + Describe(items);

            case ValueAssertionKind.True:
                return IsBoolean(o, true) ? null : "Expected true() but got " + Describe(items);

            case ValueAssertionKind.False:
                return IsBoolean(o, false) ? null : "Expected false() but got " + Describe(items);

            case ValueAssertionKind.Count:
                return items.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) == a.Text.Trim()
                    ? null
                    : "Expected " + a.Text.Trim() + " items but got " + items.Length + ".";

            case ValueAssertionKind.Eq:
                return Holds(o, "count($result) = 1 and $result eq (" + a.Text + ")") ? null : "Expected " + a.Text + " but got " + Describe(items);

            case ValueAssertionKind.DeepEq:
                return Holds(o, "deep-equal($result, (" + a.Text + "))") ? null : "Expected (deep-equal) " + a.Text + " but got " + Describe(items);

            case ValueAssertionKind.Permutation:
                return IsPermutation(o, a.Text) ? null : "Expected a permutation of " + a.Text + " but got " + Describe(items);

            case ValueAssertionKind.Type:
                return Holds(o, "$result instance of " + a.Text) ? null : "Expected type " + a.Text + " but got " + Describe(items);

            case ValueAssertionKind.XPath:
                return Holds(o, "boolean(" + a.Text + ")") ? null : "The assertion '" + a.Text.Trim() + "' did not hold for " + Describe(items);

            case ValueAssertionKind.StringValue:
                string actual = string.Join(" ", items.Select(i => i.GetStringValue()));
                string expected = a.Text;
                if (a.NormalizeSpace)
                {
                    actual = NormalizeSpace(actual);
                    expected = NormalizeSpace(expected);
                }

                return string.Equals(actual, expected, StringComparison.Ordinal) ? null : "Expected string value '" + expected + "' but got '" + actual + "'.";

            case ValueAssertionKind.SerializationMatches:
                string flags = (string?)a.Element.Attribute("flags") ?? string.Empty;
                return Holds(
                    o,
                    "matches($s, $p, $f)",
                    new KeyValuePair<string, Item[]>("s", new Item[] { new StringValue(o.Serialized ?? string.Empty, BuiltInTypes.String) }),
                    new KeyValuePair<string, Item[]>("p", new Item[] { new StringValue(a.Text, BuiltInTypes.String) }),
                    new KeyValuePair<string, Item[]>("f", new Item[] { new StringValue(flags, BuiltInTypes.String) }))
                    ? null
                    : "The serialization '" + o.Serialized + "' does not match '" + a.Text + "'.";

            default:
                return "Assertion " + a.Kind + " is not supported by the XPath 2.0 adapter.";
        }
    }

    private static string? CheckXml(XmlAssertion a, Outcome o)
    {
        Item[] expectedNodes = Evaluate(o, "$w/w/node()", new KeyValuePair<string, Item[]>("w", new Item[] { NodeItem.Root(XmlReaderParser.Load("<w>" + a.ExpectedXml + "</w>")) }));
        if (o.Items.Any(i => i is not NodeItem))
        {
            string actual = string.Join(" ", o.Items.Select(i => i.GetStringValue()));
            string expected = string.Concat(expectedNodes.Select(n => n.GetStringValue()));
            return actual == expected ? null : "Expected '" + expected + "' but got '" + actual + "'.";
        }

        Item[] flat = UntypedCopy.Of(Evaluate(o, "for $i in $result return if ($i instance of document-node()) then $i/node() else $i"));
        bool equal = Holds(o, "deep-equal($a, $b)", new KeyValuePair<string, Item[]>("a", flat), new KeyValuePair<string, Item[]>("b", expectedNodes));
        return equal ? null : "The result is not equal to the expected XML " + a.ExpectedXml;
    }

    private static bool IsBoolean(Outcome o, bool value) =>
        Holds(o, "count($result) = 1 and $result instance of xs:boolean and " + (value ? "$result" : "not($result)"));

    private static bool IsPermutation(Outcome o, string expectedExpression)
    {
        Item[] expected = Evaluate(o, "(" + expectedExpression + ")");
        if (expected.Length != o.Items.Length)
        {
            return false;
        }

        var used = new bool[expected.Length];
        foreach (Item actual in o.Items)
        {
            bool found = false;
            for (int i = 0; i < expected.Length && !found; i++)
            {
                if (!used[i] && Holds(o, "deep-equal($a, $b)", new KeyValuePair<string, Item[]>("a", new[] { actual }), new KeyValuePair<string, Item[]>("b", new[] { expected[i] })))
                {
                    used[i] = true;
                    found = true;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool Holds(Outcome o, string expression, params KeyValuePair<string, Item[]>[] extra)
    {
        Item[] r = Evaluate(o, expression, extra);
        return r.Length == 1 && r[0].GetStringValue() == "true";
    }

    /// <summary>Evaluates an assertion expression with <c>$result</c> bound to the test's result and any extra variables.</summary>
    private static Item[] Evaluate(Outcome o, string expression, params KeyValuePair<string, Item[]>[] extra)
    {
        StaticContext context = o.Setup.CreateStaticContext();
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

        return compiled.Evaluate(dynamic);
    }

    private static string Describe(Item[] items) =>
        items.Length == 0 ? "()" : "(" + string.Join(", ", items.Take(5).Select(i => i.GetStringValue())) + (items.Length > 5 ? ", ..." : string.Empty) + ")";

    private static string NormalizeSpace(string s) =>
        string.Join(" ", s.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));

    private static string QueryText(ConformanceTestCase testCase)
    {
        XElement test = testCase.Element.ElementNamed("test")
            ?? throw new InvalidOperationException("The test case " + testCase.Name + " has no <test>.");
        string? file = (string?)test.Attribute("file");
        return file is null ? test.Value : File.ReadAllText(Path.Combine(testCase.BaseDirectory, file));
    }

    /// <summary>A successful result: the items, and the environment the assertions evaluate in.</summary>
    private sealed class Outcome
    {
        public Outcome(Item[] items, Setup setup)
        {
            Items = items;
            Setup = setup;
        }

        public Item[] Items { get; }

        public Setup Setup { get; }

        /// <summary>The serialization of the result, when an assertion needs it.</summary>
        public string? Serialized { get; init; }
    }

    /// <summary>The environment of one test case (QT3 catalog <c>&lt;environment&gt;</c>).</summary>
    private sealed class Setup
    {
        private readonly ConformanceTestCase _testCase;
        private readonly List<KeyValuePair<string, string>> _namespaces = new();
        private readonly Dictionary<string, string> _documents = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string[]> _collections = new(StringComparer.Ordinal);
        private readonly List<KeyValuePair<string, string>> _sourceVariables = new();
        private readonly List<XElement> _params = new();
        private string? _baseUri;
        private string? _defaultCollation;
        private NodeItem? _contextItem;
        private string? _contextUri;
        private bool _contextValidated;
        private readonly Dictionary<string, List<string>> _modules = new(StringComparer.Ordinal);
        private readonly List<SchemaSet> _schemas = new();
        private readonly Dictionary<string, string> _validation = new(StringComparer.Ordinal);

        public Setup(ConformanceTestCase testCase)
        {
            _testCase = testCase;
            _baseUri = new Uri(Path.Combine(testCase.BaseDirectory, testCase.TestSet + ".xml")).AbsoluteUri;
            foreach (XElement m in testCase.Element.Elements().Where(x => x.Name.LocalName == "module"))
            {
                if ((string?)m.Attribute("uri") is { } moduleUri && (string?)m.Attribute("file") is { } moduleFile)
                {
                    if (!_modules.TryGetValue(moduleUri, out List<string>? files))
                    {
                        _modules[moduleUri] = files = new List<string>();
                    }

                    files.Add(Path.GetFullPath(Path.Combine(testCase.BaseDirectory, moduleFile)));
                }
            }

            if (testCase.Environment is null)
            {
                return;
            }

            string directory = testCase.Environment.BaseDirectory;
            foreach (XElement e in testCase.Environment.Element.Elements())
            {
                switch (e.Name.LocalName)
                {
                    case "namespace":
                        _namespaces.Add(new KeyValuePair<string, string>((string?)e.Attribute("prefix") ?? string.Empty, (string?)e.Attribute("uri") ?? string.Empty));
                        break;

                    case "static-base-uri":
                        string? uri = (string?)e.Attribute("uri");
                        _baseUri = uri == "#UNDEFINED" ? null : uri;
                        break;

                    case "collation":
                        if ((string?)e.Attribute("default") == "true")
                        {
                            _defaultCollation = (string?)e.Attribute("uri");
                        }

                        break;

                    case "param":
                        _params.Add(e);

                        break;

                    case "schema":
                        // A schema of the environment is one the query can import; one that does not compile is left out, so the import fails.
                        string schemaPath = Path.GetFullPath(Path.Combine(directory, (string?)e.Attribute("file") ?? string.Empty));
                        try
                        {
                            _schemas.Add(SchemaSet.Compile(new[] { schemaPath }, new FileSystemResourceResolver(Path.GetDirectoryName(schemaPath)!), SchemaVersion.Xsd11));
                        }
                        catch (XmlZoatException)
                        {
                        }

                        break;

                    case "source":
                        string path = Path.GetFullPath(Path.Combine(directory, (string?)e.Attribute("file") ?? string.Empty));
                        string documentUri = AbsoluteUri((string?)e.Attribute("uri"), path);
                        _documents[documentUri] = path;
                        string? validation = (string?)e.Attribute("validation");
                        if (validation is "strict" or "lax")
                        {
                            _validation[documentUri] = validation;
                        }

                        string role = (string?)e.Attribute("role") ?? string.Empty;
                        if (role == ".")
                        {
                            // Validated once the whole environment is read: its schema can follow the source.
                            _contextItem = NodeItem.Root(Load(path, documentUri));
                            _contextUri = documentUri;
                        }
                        else if (role.StartsWith("$", StringComparison.Ordinal))
                        {
                            _sourceVariables.Add(new KeyValuePair<string, string>(role.Substring(1), documentUri));
                        }

                        break;

                    case "resource":
                        string resourceFile = Path.GetFullPath(Path.Combine(directory, (string?)e.Attribute("file") ?? string.Empty));
                        _documents[AbsoluteUri((string?)e.Attribute("uri"), resourceFile)] = resourceFile;
                        break;

                    case "collection":
                        var members = new List<string>();
                        foreach (XElement s in e.ElementsNamed("source"))
                        {
                            string memberPath = Path.GetFullPath(Path.Combine(directory, (string?)s.Attribute("file") ?? string.Empty));
                            string memberUri = AbsoluteUri((string?)s.Attribute("uri"), memberPath);
                            _documents[memberUri] = memberPath;
                            members.Add(memberUri);
                        }

                        _collections[(string?)e.Attribute("uri") ?? string.Empty] = members.ToArray();
                        break;
                }
            }
        }

        private string AbsoluteUri(string? uri, string path)
        {
            if (uri is null)
            {
                return new Uri(path).AbsoluteUri;
            }

            return Uri.TryCreate(uri, UriKind.Absolute, out Uri? absolute) ? absolute.OriginalString : new Uri(new Uri(_baseUri ?? new Uri(path).AbsoluteUri), uri).AbsoluteUri;
        }

        public NodeItem? ContextItem
        {
            get
            {
                if (_contextItem is not null && !_contextValidated)
                {
                    _contextItem = Validated(_contextItem, _contextUri!);
                    _contextValidated = true;
                }

                return _contextItem;
            }
        }

        public StaticContext CreateStaticContext()
        {
            var context = new StaticContext { BaseUri = _baseUri };
            context.ModuleResolver = new CatalogModules(_modules);
            foreach (KeyValuePair<string, string> ns in _namespaces)
            {
                if (ns.Key.Length == 0)
                {
                    context.DefaultElementNamespace = ns.Value;
                }
                else
                {
                    context.DeclareNamespace(ns.Key, ns.Value);
                }
            }

            if (_defaultCollation is not null && context.Collations.Find(_defaultCollation) is ICollation collation)
            {
                context.DefaultCollation = collation;
            }

            // The processor is schema-aware: with no schema in the environment an import fails with XQST0059, not XQST0009.
            context.BuiltInSchema = ImportedSchema.WithBuiltInTypesOnly;

            var resolver = new CatalogResolver(_documents, _collections, ConformanceRun.SuiteDirectory("qt3"));
            // The run claims schema-location-hint, so hints are read, through the same resolver as documents.
            context.SchemaProvider = new SchemaSetProvider(_schemas, resolver);
            context.ResourceResolver = resolver;
            context.CollectionResolver = resolver;
            return context;
        }

        /// <summary>The variables the environment defines: documents bound by <c>source role="$x"</c>, and params.</summary>
        public IEnumerable<KeyValuePair<string, Item[]>> Variables(bool xquery)
        {
            foreach (KeyValuePair<string, string> v in _sourceVariables)
            {
                yield return new KeyValuePair<string, Item[]>(v.Key, new Item[] { Validated(NodeItem.Root(Load(_documents[v.Value], v.Value)), v.Value) });
            }

            foreach (XElement p in _params)
            {
                string name = (string?)p.Attribute("name") ?? string.Empty;
                string select = (string?)p.Attribute("select") ?? "()";
                StaticContext context = CreateStaticContext();
                context.Level = xquery ? LanguageLevel.XQuery10 : LanguageLevel.XPath20;
                CompiledExpression compiled = xquery ? XPathCompiler.CompileModule(select, context) : XPathCompiler.Compile(select, context);
                yield return new KeyValuePair<string, Item[]>(name, compiled.Evaluate(compiled.CreateDynamicContext()));
            }

        }

        /// <summary>A source the environment asks to have validated is replaced by the validated document; if no schema of the environment can assess it, it is kept as read.</summary>
        private NodeItem Validated(NodeItem document, string documentUri)
        {
            if (!_validation.ContainsKey(documentUri))
            {
                return document;
            }

            foreach (SchemaSet set in _schemas)
            {
                if (new ImportedSchema(set).Validate(document) is { } validated)
                {
                    return validated;
                }
            }

            return document;
        }

        private static XmlZoat.Core.Trees.TinyTree Load(string path, string baseUri)
        {
            using FileStream stream = File.OpenRead(path);
            return XmlReaderParser.Load(stream, baseUri);
        }
    }

    /// <summary>Serves the library modules a test case declares with <c>module uri file</c>, whatever location hints the import gives.</summary>
    private sealed class CatalogModules : IModuleResolver
    {
        private readonly Dictionary<string, List<string>> _modules;

        public CatalogModules(Dictionary<string, List<string>> modules) => _modules = modules;

        public IReadOnlyList<ModuleSource> Resolve(string namespaceUri, IReadOnlyList<string> locationHints, string? baseUri)
        {
            var found = new List<ModuleSource>();
            if (_modules.TryGetValue(namespaceUri, out List<string>? files))
            {
                foreach (string file in files)
                {
                    found.Add(new ModuleSource(File.ReadAllText(file), new Uri(file).AbsoluteUri));
                }
            }

            return found;
        }
    }

    /// <summary>
    /// Serves the documents and collections a test case's environment declares, and the files of the fetched suite, which the tests over the suite's own
    /// catalog (app-CatalogCheck) read; nothing else.
    /// </summary>
    private sealed class CatalogResolver : IResourceResolver, ICollectionResolver
    {
        private readonly Dictionary<string, string> _documents;
        private readonly Dictionary<string, string[]> _collections;

        private readonly string? _suiteDirectory;

        public CatalogResolver(Dictionary<string, string> documents, Dictionary<string, string[]> collections, string? suiteDirectory)
        {
            _suiteDirectory = suiteDirectory is null ? null : Path.GetFullPath(suiteDirectory) + Path.DirectorySeparatorChar;
            _documents = documents;
            _collections = collections;
        }

        public Stream? Open(ResourceRequest request)
        {
            string? path = _documents.TryGetValue(request.AbsoluteUri, out string? declared) ? declared : SuiteFile(request.AbsoluteUri);
            return path is not null && File.Exists(path) ? File.OpenRead(path) : null;
        }

        private string? SuiteFile(string uri)
        {
            if (_suiteDirectory is null || !Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) || !parsed.IsFile)
            {
                return null;
            }

            string path = Path.GetFullPath(parsed.LocalPath);
            return path.StartsWith(_suiteDirectory, StringComparison.OrdinalIgnoreCase) ? path : null;
        }

        public IReadOnlyList<string>? ResolveCollection(string? collectionUri) =>
            _collections.TryGetValue(collectionUri ?? string.Empty, out string[]? members) ? members : null;
    }
}
