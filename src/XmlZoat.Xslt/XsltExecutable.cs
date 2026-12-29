using System;
using XmlZoat.Xslt.Compilation;

namespace XmlZoat.Xslt;

/// <summary>
/// A compiled XSLT 2.0 stylesheet. It is immutable and safe to share between threads; each transformation runs in an
/// <see cref="XsltTransformer"/>.
/// </summary>
public sealed class XsltExecutable
{
    internal XsltExecutable(XsltProgram program, XsltOptions options)
    {
        Program = program;
        Options = options;
    }

    internal XsltProgram Program { get; }

    internal XsltOptions Options { get; }

    /// <summary>Compiles a stylesheet given as text.</summary>
    /// <param name="stylesheet">The stylesheet module, or a simplified stylesheet.</param>
    /// <param name="options">Settings, or null for the defaults.</param>
    /// <exception cref="XmlZoatStaticException">The stylesheet has a static error.</exception>
    public static XsltExecutable Compile(string stylesheet, XsltOptions? options = null)
    {
        if (stylesheet is null)
        {
            throw new ArgumentNullException(nameof(stylesheet));
        }

        options ??= new XsltOptions();
        var compiler = new XsltCompiler(options.Resolver ?? DenyAllResourceResolver.Instance, options.VersionMode, options.RaiseRecoverableErrors, options.ExtensionObjects?.Keys, options.Schemas);
        return new XsltExecutable(compiler.CompileText(stylesheet, options.BaseUri), options);
    }

    /// <summary>Compiles the stylesheet at an absolute URI, which <see cref="XsltOptions.Resolver"/> must be able to open.</summary>
    /// <exception cref="XmlZoatStaticException">The stylesheet cannot be read or has a static error.</exception>
    public static XsltExecutable Load(string absoluteUri, XsltOptions? options = null)
    {
        if (absoluteUri is null)
        {
            throw new ArgumentNullException(nameof(absoluteUri));
        }

        options ??= new XsltOptions();
        var compiler = new XsltCompiler(options.Resolver ?? DenyAllResourceResolver.Instance, options.VersionMode, options.RaiseRecoverableErrors, options.ExtensionObjects?.Keys, options.Schemas);
        return new XsltExecutable(compiler.CompileUri(absoluteUri), options);
    }

    /// <summary>The serialization parameters the unnamed <c>xsl:output</c> declarations give (XSLT 2.0 §20), by parameter name, for example <c>method</c> or <c>indent</c>, as written in the stylesheet. Parameters the stylesheet does not set are absent.</summary>
    public System.Collections.Generic.IReadOnlyDictionary<string, string> OutputProperties => Program.Outputs.ValuesOf(string.Empty);

    /// <summary>Creates a transformer for one run. Transformers are cheap and are not thread-safe.</summary>
    public XsltTransformer CreateTransformer() => new(this);
}
