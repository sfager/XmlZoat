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

    internal XsltTransformer(XsltExecutable executable) => _executable = executable;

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

    /// <summary>Transforms <paramref name="source"/> and returns the principal result as a document node.</summary>
    /// <param name="source">The source document, or null when the stylesheet starts at a named template.</param>
    /// <param name="cancellationToken">Cancels the transformation.</param>
    /// <exception cref="XmlZoatDynamicException">A dynamic error was raised.</exception>
    public XdmNode Transform(XdmNode? source, CancellationToken cancellationToken = default) =>
        new(Run(source, cancellationToken));

    /// <summary>Transforms <paramref name="source"/> and serializes the principal result with the default XML output parameters.</summary>
    public string TransformToString(XdmNode? source, IReadOnlyDictionary<string, string>? parameters = null, CancellationToken cancellationToken = default)
    {
        NodeItem result = Run(source, cancellationToken);
        var list = new List<KeyValuePair<string, string>>();
        if (parameters is not null)
        {
            list.AddRange(parameters);
        }

        return Serializer.ToString(new Item[] { result }, SerializationOptions.FromParameters(list));
    }

    private NodeItem Run(XdmNode? source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        XsltProgram program = _executable.Program;
        var root = new DynamicContext(0)
        {
            CancellationToken = cancellationToken,
            StaticBaseUri = program.BaseUri,
            ResourceResolver = _executable.Options.Resolver ?? DenyAllResourceResolver.Instance,
            CollectionResolver = _executable.Options.CollectionResolver,
        };

        Expression start;
        DynamicContext context = root;
        if (_initialTemplate is { } name)
        {
            string key = name.NamespaceUri.Length == 0 ? name.LocalName : "{" + name.NamespaceUri + "}" + name.LocalName;
            if (!program.NamedTemplates.TryGetValue(key, out NamedTemplate? template))
            {
                throw XsltErrors.Error("XTDE0040", "The stylesheet has no named template " + name.ClarkName + ".");
            }

            context = root.CreateFrame(template.Body.SlotCount);
            start = template.Body.Expression;
        }
        else
        {
            if (source is null)
            {
                throw XsltErrors.Error("XTDE0040", "There is no source document and no initial template to start with.");
            }

            string mode = _initialMode is { } m ? (m.NamespaceUri.Length == 0 ? m.LocalName : "{" + m.NamespaceUri + "}" + m.LocalName) : string.Empty;
            start = new ApplyTemplatesExpression(new ContextItemExpression(), mode, program.Modes);
        }

        if (source is not null)
        {
            context.SetFocus(source.Item, 1, 1);
        }

        var settings = new ConstructionSettings { Strip = true, PreserveNamespaces = true, InheritNamespaces = true, BaseUri = program.BaseUri };
        var document = new DocumentConstructorExpression(start, settings);
        return (NodeItem)document.EvaluateItem(context)!;
    }
}
