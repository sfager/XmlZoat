using System;
using System.Collections.Generic;
using System.Xml.Xsl;

namespace XmlZoat.Compatibility;

/// <summary>The parameters, extension objects and message handler of a transformation, as <c>System.Xml.Xsl.XsltArgumentList</c>.</summary>
public sealed class XsltArgumentList
{
    private readonly Dictionary<string, object> _parameters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _extensions = new(StringComparer.Ordinal);

    /// <summary>Raised for each <c>xsl:message</c>.</summary>
    public event XsltMessageEncounteredEventHandler? XsltMessageEncountered;

    internal IEnumerable<KeyValuePair<string, object>> Parameters => _parameters;

    internal IEnumerable<KeyValuePair<string, object>> Extensions => _extensions;

    internal bool HasMessageHandler => XsltMessageEncountered is not null;

    internal void RaiseMessage(string message) => XsltMessageEncountered?.Invoke(this, new MessageEventArgs(message));

    private static string Key(string name, string? namespaceUri) => (namespaceUri ?? string.Empty).Length == 0 ? name : "{" + namespaceUri + "}" + name;

    /// <summary>Adds a parameter. A string, a number, a boolean, a node (<c>XPathNavigator</c>, <c>IXPathNavigable</c>) or a node set (<c>XPathNodeIterator</c>) is accepted.</summary>
    /// <exception cref="ArgumentException">A parameter of that name is already there.</exception>
    public void AddParam(string name, string namespaceUri, object parameter)
    {
        if (name is null)
        {
            throw new ArgumentNullException(nameof(name));
        }

        if (parameter is null)
        {
            throw new ArgumentNullException(nameof(parameter));
        }

        string key = Key(name, namespaceUri);
        if (_parameters.ContainsKey(key))
        {
            throw new ArgumentException("The parameter " + key + " was already added.", nameof(name));
        }

        _parameters.Add(key, parameter);
    }

    /// <summary>The parameter, or null if there is none.</summary>
    public object? GetParam(string name, string namespaceUri) => _parameters.TryGetValue(Key(name, namespaceUri), out object? value) ? value : null;

    /// <summary>Removes the parameter and returns it, or returns null if there was none.</summary>
    public object? RemoveParam(string name, string namespaceUri)
    {
        string key = Key(name, namespaceUri);
        if (_parameters.TryGetValue(key, out object? value))
        {
            _parameters.Remove(key);
            return value;
        }

        return null;
    }

    /// <summary>Adds an extension object, whose public methods the stylesheet calls as functions of <paramref name="namespaceUri"/>.</summary>
    /// <exception cref="ArgumentException">The namespace already has an object.</exception>
    public void AddExtensionObject(string namespaceUri, object extension)
    {
        if (namespaceUri is null)
        {
            throw new ArgumentNullException(nameof(namespaceUri));
        }

        if (extension is null)
        {
            throw new ArgumentNullException(nameof(extension));
        }

        if (_extensions.ContainsKey(namespaceUri))
        {
            throw new ArgumentException("An extension object for " + namespaceUri + " was already added.", nameof(namespaceUri));
        }

        _extensions.Add(namespaceUri, extension);
    }

    /// <summary>The extension object of the namespace, or null.</summary>
    public object? GetExtensionObject(string namespaceUri) => _extensions.TryGetValue(namespaceUri, out object? value) ? value : null;

    /// <summary>Removes the extension object of the namespace and returns it, or returns null if there was none.</summary>
    public object? RemoveExtensionObject(string namespaceUri)
    {
        if (_extensions.TryGetValue(namespaceUri, out object? value))
        {
            _extensions.Remove(namespaceUri);
            return value;
        }

        return null;
    }

    /// <summary>Removes every parameter and extension object.</summary>
    public void Clear()
    {
        _parameters.Clear();
        _extensions.Clear();
    }

    private sealed class MessageEventArgs : XsltMessageEncounteredEventArgs
    {
        public MessageEventArgs(string message) => Message = message;

        public override string Message { get; }
    }
}
