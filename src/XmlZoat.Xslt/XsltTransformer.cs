using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using XmlZoat.Core.Items;
using XmlZoat.Expressions.Compilation;
using XmlZoat.Expressions.Runtime;
using XmlZoat.Expressions.Runtime.Nodes;
using XmlZoat.Serialization;
using XmlZoat.Xslt.Compilation;
using XmlZoat.Xslt.Runtime;

namespace XmlZoat.Xslt;

/// <summary>Runs a compiled stylesheet once (XSLT 2.0 §2.3). It is single-threaded and cheap to create.</summary>
public sealed class XsltTransformer
{
    private readonly XsltExecutable _executable;
    private XdmQName? _initialMode;
    private XdmQName? _initialTemplate;
    private readonly Dictionary<string, XdmValue> _parameters = new(StringComparer.Ordinal);

    /// <summary>Documents <c>fn:doc</c> and <c>document()</c> return for their absolute URI without loading them, such as ones a host has validated. Used by the conformance harness.</summary>
    internal Dictionary<string, NodeItem> PreloadedDocuments { get; } = new(StringComparer.Ordinal);
    private Action<XdmValue>? _messageHandler;
    private readonly List<XsltResultDocument> _resultDocuments = new();
    private SerializationOptions? _principalOptions;
    private readonly Dictionary<string, object> _extensionObjects = new(StringComparer.Ordinal);

    internal XsltTransformer(XsltExecutable executable) => _executable = executable;

    /// <summary>The secondary result trees of the last transformation, made by <c>xsl:result-document</c> (XSLT 2.0 §19).</summary>
    public IReadOnlyList<XsltResultDocument> ResultDocuments => _resultDocuments;

    /// <summary>Starts with the template rules of this mode instead of the default mode.</summary>
    public XsltTransformer WithInitialMode(XdmQName? mode)
    {
        _initialMode = mode;
        return this;
    }

    /// <summary>Starts by calling the named template instead of applying template rules to the source document.</summary>
    public XsltTransformer WithInitialTemplate(XdmQName? name)
    {
        _initialTemplate = name;
        return this;
    }

    /// <summary>Receives the content of each <c>xsl:message</c> (XSLT 2.0 §17); without a handler messages are discarded.</summary>
    /// <returns>This transformer.</returns>
    public XsltTransformer WithMessageHandler(Action<XdmValue>? handler)
    {
        _messageHandler = handler;
        return this;
    }

    /// <summary>Adds an extension object for this run, serving the functions of <paramref name="namespaceUri"/> (see <see cref="XsltOptions.ExtensionObjects"/>); it replaces one of the options for that namespace.</summary>
    /// <returns>This transformer.</returns>
    public XsltTransformer WithExtensionObject(string namespaceUri, object instance)
    {
        _extensionObjects[namespaceUri ?? throw new ArgumentNullException(nameof(namespaceUri))] = instance ?? throw new ArgumentNullException(nameof(instance));
        return this;
    }

    /// <summary>Supplies the value of a global stylesheet parameter (XSLT 2.0 §9.5). A name the stylesheet does not declare is ignored.</summary>
    /// <returns>This transformer.</returns>
    public XsltTransformer WithParameter(XdmQName name, XdmValue value)
    {
        if (name is null)
        {
            throw new ArgumentNullException(nameof(name));
        }

        _parameters[name.NamespaceUri.Length == 0 ? name.LocalName : "{" + name.NamespaceUri + "}" + name.LocalName] = value ?? throw new ArgumentNullException(nameof(value));
        return this;
    }

    /// <summary>Transforms <paramref name="source"/> and returns the principal result as a document node.</summary>
    /// <param name="source">The source document, or null when the stylesheet starts at a named template.</param>
    /// <param name="cancellationToken">Cancels the transformation.</param>
    /// <exception cref="XmlZoatDynamicException">A dynamic error was raised.</exception>
    public XdmNode Transform(XdmNode? source, CancellationToken cancellationToken = default) =>
        new(Run(source, cancellationToken));

    /// <summary>Transforms <paramref name="source"/> and serializes the principal result by the unnamed <c>xsl:output</c> definition, with <paramref name="parameters"/> overriding its serialization parameters.</summary>
    public string TransformToString(XdmNode? source, IReadOnlyDictionary<string, string>? parameters = null, CancellationToken cancellationToken = default)
    {
        NodeItem result = Run(source, cancellationToken);
        return Serializer.ToString(new Item[] { result }, _principalOptions ?? _executable.Program.Outputs.Options(string.Empty, parameters, null, result));
    }

    /// <summary>Transforms <paramref name="source"/> and serializes the principal result to <paramref name="output"/> by the unnamed <c>xsl:output</c> definition.</summary>
    public void TransformToWriter(XdmNode? source, TextWriter output)
    {
        if (output is null)
        {
            throw new ArgumentNullException(nameof(output));
        }

        NodeItem result = Run(source, default);
        Serializer.Write(result, output, _principalOptions ?? _executable.Program.Outputs.Options(string.Empty, null, null, result));
    }

    /// <summary>Transforms <paramref name="source"/> and serializes the principal result to <paramref name="output"/> in the encoding of the unnamed <c>xsl:output</c> definition.</summary>
    public void TransformToStream(XdmNode? source, Stream output)
    {
        if (output is null)
        {
            throw new ArgumentNullException(nameof(output));
        }

        NodeItem result = Run(source, default);
        Serializer.Write(new Item[] { result }, output, _principalOptions ?? _executable.Program.Outputs.Options(string.Empty, null, null, result));
    }

    private NodeItem Run(XdmNode? source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        XsltProgram program = _executable.Program;
        var state = new RunState();
        if (_executable.Options.ExtensionObjects is { Count: > 0 } || _extensionObjects.Count > 0)
        {
            var objects = new Dictionary<string, object>(StringComparer.Ordinal);
            if (_executable.Options.ExtensionObjects is { } fromOptions)
            {
                foreach (KeyValuePair<string, object> pair in fromOptions)
                {
                    objects[pair.Key] = pair.Value;
                }
            }

            foreach (KeyValuePair<string, object> pair in _extensionObjects)
            {
                objects[pair.Key] = pair.Value;
            }

            state.ExtensionObjects = objects;
        }

        var root = new DynamicContext(0)
        {
            CancellationToken = cancellationToken,
            StaticBaseUri = program.BaseUri,
            ResourceResolver = _executable.Options.Resolver ?? DenyAllResourceResolver.Instance,
            CollectionResolver = _executable.Options.CollectionResolver,
            XInclude = _executable.Options.XInclude,
            Shared = state,
        };

        if (_messageHandler is { } handler)
        {
            root.TraceHandler = (label, items) =>
            {
                if (label == "xsl:message")
                {
                    handler(XdmValue.From(items));
                }
            };
        }

        foreach (KeyValuePair<string, NodeItem> preloaded in PreloadedDocuments)
        {
            root.DocumentPool[preloaded.Key] = preloaded.Value;
        }

        root.SetGlobals(program.Globals);
        if (source is not null)
        {
            Item? sourceItem = source.Item;
            if (sourceItem is NodeItem sourceNode)
            {
                if (program.StripInputAnnotations && sourceNode.Tree.HasTypeInformation)
                {
                    sourceNode = CopyOfExpression.Copy(sourceNode, new ConstructionSettings { Strip = true, BaseUri = sourceNode.Tree.DocumentUri });
                }

                sourceItem = program.Whitespace.Apply(sourceNode);
            }

            if (sourceItem is not null)
            {
                root.SetFocus(sourceItem, 1, 1);
            }
        }

        foreach (KeyValuePair<string, XdmValue> parameter in _parameters)
        {
            if (program.Parameters.TryGetValue(parameter.Key, out GlobalParameter? declared))
            {
                Item[] value = parameter.Value.ToItems();
                if (declared.Type is not null)
                {
                    value = TypedExpression.Convert(value, declared.Type, "XTTE0590", "the parameter " + parameter.Key, root);
                }

                root.PresetGlobal(declared.Index, value);
            }
        }

        foreach (KeyValuePair<string, GlobalParameter> declared in program.Parameters)
        {
            if (declared.Value.Required && !_parameters.ContainsKey(declared.Key))
            {
                throw XsltErrors.Error("XTDE0050", "No value was supplied for the required stylesheet parameter $" + declared.Key + ".");
            }
        }

        if (_initialTemplate is not null && _initialMode is not null)
        {
            throw XsltErrors.Error("XTDE0047", "The invocation specifies both an initial mode and an initial template.");
        }

        Expression start;
        if (_initialTemplate is { } name)
        {
            string key = name.NamespaceUri.Length == 0 ? name.LocalName : "{" + name.NamespaceUri + "}" + name.LocalName;
            if (!program.NamedTemplates.TryGetValue(key, out NamedTemplate? initial))
            {
                throw XsltErrors.Error("XTDE0040", "The stylesheet has no named template " + name.ClarkName + ".");
            }

            if (Array.Exists(initial.Body.Params, p => p.Required))
            {
                throw XsltErrors.Error("XTDE0060", "The initial template " + name.ClarkName + " has a required parameter.");
            }

            start = new CallTemplateExpression(key, program.NamedTemplates, Array.Empty<WithParam>());
        }
        else if (source is null && _initialMode is null && program.NamedTemplates.TryGetValue("{" + XslNamespaces.Xsl + "}initial-template", out NamedTemplate? defaultInitial)
            && !Array.Exists(defaultInitial.Body.Params, p => p.Required))
        {
            // With no source and no named start, a template called xsl:initial-template is the entry point. XSLT 3.0 names it; the XSLT 2.0 test suite relies on it (inferred from the suite, see docs/conformance.md).
            start = new CallTemplateExpression("{" + XslNamespaces.Xsl + "}initial-template", program.NamedTemplates, Array.Empty<WithParam>());
        }
        else
        {
            if (source is null)
            {
                throw XsltErrors.Error("XTDE0040", "There is no source document and no initial template to start with.");
            }

            string mode = _initialMode is { } m ? (m.NamespaceUri.Length == 0 ? m.LocalName : "{" + m.NamespaceUri + "}" + m.LocalName) : string.Empty;
            if (mode.Length > 0 && !program.Modes.Contains(mode))
            {
                throw XsltErrors.Error("XTDE0045", "The initial mode " + mode + " is not a mode of the stylesheet.");
            }

            start = new ApplyTemplatesExpression(new ContextItemExpression(), mode, program.Modes);
        }

        // The implicit result document keeps the annotations of the nodes its instructions validated; an instruction that does not validate has stripped them already.
        var settings = new ConstructionSettings { Strip = false, PreserveNamespaces = true, InheritNamespaces = true, BaseUri = program.BaseUri, XsltAttributes = true, RecoverMisplacedAttributes = program.RecoverMisplacedAttributes };
        var document = new DocumentConstructorExpression(start, settings);
        _resultDocuments.Clear();
        NodeItem principal = (NodeItem)document.EvaluateItem(root)!;
        _principalOptions = null;
        foreach (ResultTree tree in state.Results)
        {
            _resultDocuments.Add(new XsltResultDocument(tree));
            if (tree.Uri.Length == 0)
            {
                // A result-document with no href writes the principal result, which the stylesheet must not also produce implicitly (XTDE1490).
                if (principal.Tree.FirstChild(0) >= 0)
                {
                    throw XsltErrors.Error("XTDE1490", "The principal result tree is written both implicitly and by xsl:result-document.");
                }

                principal = tree.Root;
                _principalOptions = tree.Options;
            }
        }

        return principal;
    }
}
