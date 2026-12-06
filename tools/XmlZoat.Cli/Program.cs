using System;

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
        """;

    private static int Main(string[] args)
    {
        Console.Out.WriteLine(Usage);
        return args.Length == 0 ? 0 : 1;
    }
}
