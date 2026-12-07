using System;
using System.IO;

namespace XmlZoat.Core.Platform;

/// <summary>
/// <c>TextWriter.Write(ReadOnlySpan&lt;char&gt;)</c> exists only on .NET Core 2.1 and later. On those
/// targets the instance method wins overload resolution and this extension is never called; on
/// netstandard2.0 and net462 it falls back to a string.
/// </summary>
internal static class TextWriterExtensions
{
    public static void Write(this TextWriter writer, ReadOnlySpan<char> text) => writer.Write(text.ToString());
}
