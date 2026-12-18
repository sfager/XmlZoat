using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace XmlZoat.Cli;

internal static class Program
{
    private const string Usage = """
        xmlzoat <command> [options]

        Commands (implemented in later phases, see docs/design.md Section 15):
          transform   Run an XSLT 1.0 or 2.0 stylesheet
          query       Run an XQuery 1.0 query
          xpath       Evaluate an XPath 1.0 or 2.0 expression
          validate    Validate a document against an XML Schema 1.0 or 1.1
          xinclude    Expand XInclude 1.0 directives

        xmlzoat xinclude <input.xml> [-o <output.xml>] [--allow <directory>]... [--no-base-fixup] [--no-lang-fixup]
          Expands the XInclude inclusions of the input. Only the input's own directory is readable
          unless --allow names others (each allows a directory and everything beneath it).
          The result goes to the output file, or to standard output.
        """;

    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "xinclude")
        {
            return XInclude(args);
        }

        Console.Out.WriteLine(Usage);
        return args.Length == 0 ? 0 : 1;
    }

    private static int XInclude(string[] args)
    {
        string? input = null;
        string? output = null;
        var allowed = new List<string>();
        bool baseFixup = true;
        bool langFixup = true;
        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o" when i + 1 < args.Length:
                    output = args[++i];
                    break;
                case "--allow" when i + 1 < args.Length:
                    allowed.Add(args[++i]);
                    break;
                case "--no-base-fixup":
                    baseFixup = false;
                    break;
                case "--no-lang-fixup":
                    langFixup = false;
                    break;
                default:
                    if (args[i].StartsWith("-", StringComparison.Ordinal) || input is not null)
                    {
                        Console.Error.WriteLine("xmlzoat xinclude: unexpected argument '" + args[i] + "'.");
                        return 1;
                    }

                    input = args[i];
                    break;
            }
        }

        if (input is null)
        {
            Console.Error.WriteLine("xmlzoat xinclude: no input file. Usage: xmlzoat xinclude <input.xml> [-o <output.xml>]");
            return 1;
        }

        string path = Path.GetFullPath(input);
        if (allowed.Count == 0)
        {
            allowed.Add(Path.GetDirectoryName(path)!);
        }

        try
        {
            var options = new XIncludeOptions
            {
                Resolver = new FileSystemResourceResolver(allowed.ToArray()),
                FixupBaseUri = baseFixup,
                FixupLanguage = langFixup,
            };
            string xml = XIncludeProcessor.Load(new Uri(path).AbsoluteUri, options).ToXml();
            if (output is null)
            {
                Console.Out.WriteLine(xml);
            }
            else
            {
                File.WriteAllText(output, xml, new UTF8Encoding(false));
            }

            return 0;
        }
        catch (XmlZoatException ex)
        {
            Console.Error.WriteLine("xmlzoat xinclude: " + ex.ErrorCode.LocalName + ": " + ex.Message);
            return 2;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine("xmlzoat xinclude: " + ex.Message);
            return 2;
        }
    }
}
