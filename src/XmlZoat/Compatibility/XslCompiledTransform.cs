using System;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.XPath;
using System.Xml.Xsl;
using XmlZoat.Xslt;

namespace XmlZoat.Compatibility;

/// <summary>
/// Compiles and runs an XSLT stylesheet through the API of <c>System.Xml.Xsl.XslCompiledTransform</c>, so that moving to XmlZoat is a change of namespace
/// (design.md Section 10). A stylesheet of version 1.0 runs in XSLT 1.0 mode and one of version 2.0 runs as XSLT 2.0. After <c>Load</c> the
/// <c>Transform</c> methods may be called from several threads at once. Errors are the <see cref="XsltException"/> and <see cref="XsltCompileException"/>
/// of System.Xml.
/// </summary>
public sealed class XslCompiledTransform
{
    private readonly CompatibilityProfile _profile;
    private XsltExecutable? _executable;
    private XmlWriterSettings _outputSettings = new();
    private System.Collections.Generic.IReadOnlyDictionary<string, string> _outputProperties = new System.Collections.Generic.Dictionary<string, string>();

    /// <summary>Creates a transform that follows the specification.</summary>
    public XslCompiledTransform()
        : this(CompatibilityProfile.Spec)
    {
    }

    /// <summary>Creates a transform. Debug information is not produced, so <paramref name="enableDebug"/> has no effect.</summary>
    public XslCompiledTransform(bool enableDebug)
        : this(CompatibilityProfile.Spec)
    {
        GC.KeepAlive(enableDebug);
    }

    /// <summary>Creates a transform with a compatibility profile.</summary>
    public XslCompiledTransform(CompatibilityProfile profile) => _profile = profile;

    /// <summary>The <see cref="XmlWriterSettings"/> that follow the <c>xsl:output</c> of the loaded stylesheet.</summary>
    public XmlWriterSettings? OutputSettings => _executable is null ? null : _outputSettings;

    // ---- Load ----

    /// <summary>Compiles the stylesheet at <paramref name="stylesheetUri"/>.</summary>
    public void Load(string stylesheetUri) => Load(stylesheetUri, XsltSettings.Default, new XmlUrlResolver());

    /// <summary>Compiles the stylesheet at <paramref name="stylesheetUri"/>.</summary>
    public void Load(string stylesheetUri, XsltSettings? settings, XmlResolver? stylesheetResolver)
    {
        if (stylesheetUri is null)
        {
            throw new ArgumentNullException(nameof(stylesheetUri));
        }

        XmlResolver resolver = stylesheetResolver ?? new XmlUrlResolver();
        var readerSettings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = resolver };
        using XmlReader reader = XmlReader.Create(stylesheetUri, readerSettings);
        Load(reader, settings, stylesheetResolver);
    }

    /// <summary>Compiles the stylesheet in <paramref name="stylesheet"/>.</summary>
    public void Load(XmlReader stylesheet) => Load(stylesheet, XsltSettings.Default, new XmlUrlResolver());

    /// <summary>Compiles the stylesheet in <paramref name="stylesheet"/>.</summary>
    public void Load(XmlReader stylesheet, XsltSettings? settings, XmlResolver? stylesheetResolver)
    {
        if (stylesheet is null)
        {
            throw new ArgumentNullException(nameof(stylesheet));
        }

        settings ??= XsltSettings.Default;
        var document = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
        document.Load(stylesheet);
        string baseUri = document.BaseURI;
        if (HasScript(document))
        {
            throw settings.EnableScript
                ? new NotSupportedException("The stylesheet has an msxsl:script element. XmlZoat does not run scripts; move the code into an extension object that you pass to XsltArgumentList.AddExtensionObject.")
                : new XsltException("Execution of scripts was prohibited. Use XsltSettings.EnableScript to enable it.", null!);
        }

        var adapter = new XmlResolverAdapter(stylesheetResolver ?? new XmlUrlResolver());
        var options = new XsltOptions
        {
            BaseUri = baseUri.Length == 0 ? null : baseUri,
            Resolver = adapter,
            RaiseRecoverableErrors = _profile == CompatibilityProfile.MatchBcl,
        };
        XsltExecutable executable;
        try
        {
            executable = XsltExecutable.Compile(document.OuterXml, options);
        }
        catch (XmlZoatException ex)
        {
            throw Interop.ToCompile(ex, options.BaseUri);
        }

        adapter.Loading = false;
        adapter.AllowRuntimeReads = settings.EnableDocumentFunction;
        _outputSettings = BclOutputSettings(document) ?? OutputSettingsOf(executable);
        _outputProperties = executable.OutputProperties;
        _executable = executable;
    }

    /// <summary>Compiles the stylesheet in <paramref name="stylesheet"/>.</summary>
    public void Load(IXPathNavigable stylesheet) => Load(stylesheet, XsltSettings.Default, new XmlUrlResolver());

    /// <summary>Compiles the stylesheet in <paramref name="stylesheet"/>.</summary>
    public void Load(IXPathNavigable stylesheet, XsltSettings? settings, XmlResolver? stylesheetResolver)
    {
        using XmlReader reader = Interop.ReaderOf(stylesheet);
        Load(reader, settings, stylesheetResolver);
    }

    /// <summary>Not supported: XmlZoat does not load stylesheets precompiled to a type by <c>xsltc.exe</c>.</summary>
    /// <exception cref="NotSupportedException">Always.</exception>
    public void Load(Type compiledStylesheet) =>
        throw new NotSupportedException("A stylesheet precompiled with xsltc.exe cannot be loaded; load the stylesheet source instead.");

    /// <summary>
    /// The <see cref="XmlWriterSettings"/> the BCL class itself derives from the <c>xsl:output</c> declarations: they are loaded into a stylesheet with no templates,
    /// so that the settings carry what <c>System.Xml.Xsl.XslCompiledTransform</c> would (output method, indentation, encoding, character maps of CDATA elements).
    /// </summary>
    private static XmlWriterSettings? BclOutputSettings(XmlDocument stylesheet)
    {
        XmlElement? root = stylesheet.DocumentElement;
        if (root is null)
        {
            return null;
        }

        var synthetic = new XmlDocument { XmlResolver = null };
        XmlElement copy = (XmlElement)synthetic.ImportNode(root, false);
        synthetic.AppendChild(copy);
        foreach (XmlNode child in root.ChildNodes)
        {
            if (child is XmlElement { LocalName: "output", NamespaceURI: "http://www.w3.org/1999/XSL/Transform" } output)
            {
                copy.AppendChild(synthetic.ImportNode(output, true));
            }
        }

        XmlElement template = synthetic.CreateElement("xsl", "template", "http://www.w3.org/1999/XSL/Transform");
        template.SetAttribute("match", "/");
        copy.AppendChild(template);
        try
        {
            var bcl = new System.Xml.Xsl.XslCompiledTransform();
            using var reader = new XmlNodeReader(synthetic);
            bcl.Load(reader);
            return bcl.OutputSettings?.Clone();
        }
        catch (System.Xml.Xsl.XsltException)
        {
            return null;
        }
    }

    private static bool HasScript(XmlDocument document) => document.GetElementsByTagName("script", "urn:schemas-microsoft-com:xslt").Count > 0;

    private static XmlWriterSettings OutputSettingsOf(XsltExecutable executable)
    {
        System.Collections.Generic.IReadOnlyDictionary<string, string> properties = executable.OutputProperties;
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false) };
        if (properties.TryGetValue("indent", out string? indent))
        {
            settings.Indent = IsYes(indent);
        }

        if (properties.TryGetValue("omit-xml-declaration", out string? omit))
        {
            settings.OmitXmlDeclaration = IsYes(omit);
        }

        if (properties.TryGetValue("encoding", out string? encoding))
        {
            try
            {
                settings.Encoding = Encoding.GetEncoding(encoding);
            }
            catch (ArgumentException)
            {
                // An encoding .NET does not know keeps UTF-8.
            }
        }

        if (properties.TryGetValue("standalone", out string? standalone) && IsYes(standalone))
        {
            settings.Encoding = settings.Encoding;
        }

        return settings;
    }

    private static bool IsYes(string value) => value.Trim() is "yes" or "true" or "1";

    // ---- Transform ----

    /// <summary>Transforms the document at <paramref name="inputUri"/> into the file <paramref name="resultsFile"/>.</summary>
    public void Transform(string inputUri, string resultsFile)
    {
        if (resultsFile is null)
        {
            throw new ArgumentNullException(nameof(resultsFile));
        }

        XdmNode source = Interop.LoadUri(inputUri ?? throw new ArgumentNullException(nameof(inputUri)), null);
        using var stream = new FileStream(resultsFile, FileMode.Create, FileAccess.Write);
        Run(source, null).TransformToStream(source, stream);
    }

    /// <summary>Transforms the document at <paramref name="inputUri"/> into <paramref name="results"/>.</summary>
    public void Transform(string inputUri, XmlWriter results) => Transform(inputUri, null, results);

    /// <summary>Transforms the document at <paramref name="inputUri"/> into <paramref name="results"/>.</summary>
    public void Transform(string inputUri, XsltArgumentList? arguments, XmlWriter results) =>
        ToXmlWriter(Interop.LoadUri(inputUri ?? throw new ArgumentNullException(nameof(inputUri)), null), arguments, results);

    /// <summary>Transforms the document at <paramref name="inputUri"/> into <paramref name="results"/>.</summary>
    public void Transform(string inputUri, XsltArgumentList? arguments, TextWriter results) =>
        ToTextWriter(Interop.LoadUri(inputUri ?? throw new ArgumentNullException(nameof(inputUri)), null), arguments, results);

    /// <summary>Transforms the document at <paramref name="inputUri"/> into <paramref name="results"/>.</summary>
    public void Transform(string inputUri, XsltArgumentList? arguments, Stream results) =>
        ToStream(Interop.LoadUri(inputUri ?? throw new ArgumentNullException(nameof(inputUri)), null), arguments, results);

    /// <summary>Transforms <paramref name="input"/> into <paramref name="results"/>.</summary>
    public void Transform(XmlReader input, XmlWriter results) => Transform(input, null, results);

    /// <summary>Transforms <paramref name="input"/> into <paramref name="results"/>.</summary>
    public void Transform(XmlReader input, XsltArgumentList? arguments, XmlWriter results) =>
        ToXmlWriter(Interop.Load(input ?? throw new ArgumentNullException(nameof(input)), null), arguments, results);

    /// <summary>Transforms <paramref name="input"/> into <paramref name="results"/>.</summary>
    public void Transform(XmlReader input, XsltArgumentList? arguments, TextWriter results) =>
        ToTextWriter(Interop.Load(input ?? throw new ArgumentNullException(nameof(input)), null), arguments, results);

    /// <summary>Transforms <paramref name="input"/> into <paramref name="results"/>.</summary>
    public void Transform(XmlReader input, XsltArgumentList? arguments, Stream results) =>
        ToStream(Interop.Load(input ?? throw new ArgumentNullException(nameof(input)), null), arguments, results);

    /// <summary>Transforms <paramref name="input"/> into <paramref name="results"/>. The resolver is not used: the document function reads through the resolver given to <c>Load</c>.</summary>
    public void Transform(XmlReader input, XsltArgumentList? arguments, XmlWriter results, XmlResolver? documentResolver)
    {
        GC.KeepAlive(documentResolver);
        Transform(input, arguments, results);
    }

    /// <summary>Transforms <paramref name="input"/> into <paramref name="results"/>.</summary>
    public void Transform(IXPathNavigable input, XmlWriter results) => Transform(input, null, results);

    /// <summary>Transforms <paramref name="input"/> into <paramref name="results"/>.</summary>
    public void Transform(IXPathNavigable input, XsltArgumentList? arguments, XmlWriter results)
    {
        using XmlReader reader = Interop.ReaderOf(input);
        ToXmlWriter(Interop.Load(reader, null), arguments, results);
    }

    /// <summary>Transforms <paramref name="input"/> into <paramref name="results"/>.</summary>
    public void Transform(IXPathNavigable input, XsltArgumentList? arguments, TextWriter results)
    {
        using XmlReader reader = Interop.ReaderOf(input);
        ToTextWriter(Interop.Load(reader, null), arguments, results);
    }

    /// <summary>Transforms <paramref name="input"/> into <paramref name="results"/>.</summary>
    public void Transform(IXPathNavigable input, XsltArgumentList? arguments, Stream results)
    {
        using XmlReader reader = Interop.ReaderOf(input);
        ToStream(Interop.Load(reader, null), arguments, results);
    }

    /// <summary>Transforms <paramref name="input"/> into <paramref name="results"/>. The resolver is not used: the document function reads through the resolver given to <c>Load</c>.</summary>
    public void Transform(IXPathNavigable input, XsltArgumentList? arguments, XmlWriter results, XmlResolver? documentResolver)
    {
        GC.KeepAlive(documentResolver);
        Transform(input, arguments, results);
    }

    private XsltTransformer Run(XdmNode source, XsltArgumentList? arguments)
    {
        _ = source;
        XsltExecutable executable = _executable ?? throw new InvalidOperationException("No stylesheet was loaded. Call Load first.");
        XsltTransformer transformer = executable.CreateTransformer();
        if (arguments is null)
        {
            return transformer;
        }

        foreach (System.Collections.Generic.KeyValuePair<string, object> parameter in arguments.Parameters)
        {
            string key = parameter.Key;
            XdmQName name = key.Length > 0 && key[0] == '{'
                ? new XdmQName(string.Empty, key.Substring(1, key.IndexOf('}') - 1), key.Substring(key.IndexOf('}') + 1))
                : new XdmQName(string.Empty, string.Empty, key);
            transformer.WithParameter(name, Interop.ToValue(parameter.Value));
        }

        foreach (System.Collections.Generic.KeyValuePair<string, object> extension in arguments.Extensions)
        {
            transformer.WithExtensionObject(extension.Key, extension.Value);
        }

        if (arguments.HasMessageHandler)
        {
            transformer.WithMessageHandler(value => arguments.RaiseMessage(value.ToString()));
        }

        return transformer;
    }

    private XmlWriterSettings BclWriterSettings()
    {
        XmlWriterSettings settings = _outputSettings.Clone();
        settings.CloseOutput = false;
        return settings;
    }

    private void ToXmlWriter(XdmNode source, XsltArgumentList? arguments, XmlWriter results)
    {
        if (results is null)
        {
            throw new ArgumentNullException(nameof(results));
        }

        XsltTransformer transformer = Run(source, arguments);
        XdmNode result;
        try
        {
            result = transformer.Transform(source);
        }
        catch (XmlZoatException ex)
        {
            throw Interop.ToRuntime(ex);
        }

        if (_executable!.OutputProperties.TryGetValue("method", out string? method) && method == "text")
        {
            results.WriteRaw(result.StringValue);
            return;
        }

        Interop.Write(result, results);
    }

    private void ToTextWriter(XdmNode source, XsltArgumentList? arguments, TextWriter results)
    {
        XsltTransformer transformer = Run(source, arguments);
        try
        {
            if (_profile == CompatibilityProfile.MatchBcl)
            {
                using XmlWriter writer = XmlWriter.Create(results ?? throw new ArgumentNullException(nameof(results)), BclWriterSettings());
                Interop.WriteDocument(transformer.Transform(source), writer, _outputProperties);
                return;
            }

            transformer.TransformToWriter(source, results ?? throw new ArgumentNullException(nameof(results)));
        }
        catch (XmlZoatException ex)
        {
            throw Interop.ToRuntime(ex);
        }
    }

    private void ToStream(XdmNode source, XsltArgumentList? arguments, Stream results)
    {
        XsltTransformer transformer = Run(source, arguments);
        try
        {
            if (_profile == CompatibilityProfile.MatchBcl)
            {
                using XmlWriter writer = XmlWriter.Create(results ?? throw new ArgumentNullException(nameof(results)), BclWriterSettings());
                Interop.WriteDocument(transformer.Transform(source), writer, _outputProperties);
                return;
            }

            transformer.TransformToStream(source, results ?? throw new ArgumentNullException(nameof(results)));
        }
        catch (XmlZoatException ex)
        {
            throw Interop.ToRuntime(ex);
        }
    }
}
