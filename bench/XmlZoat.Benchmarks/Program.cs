using BenchmarkDotNet.Running;

namespace XmlZoat.Benchmarks;

/// <summary>
/// Entry point. Run with <c>dotnet run -c Release -f net8.0 -- --filter *</c>; see bench/README.md.
/// </summary>
public static class Program
{
    /// <summary>Runs the benchmarks selected on the command line.</summary>
    public static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--print-sizes")
        {
            foreach (int items in new[] { 1_000, 20_000 })
            {
                System.Console.WriteLine(items + " items: " + System.Text.Encoding.UTF8.GetByteCount(Documents.SampleDocument.Generate(items)) + " bytes");
            }

            return;
        }

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    }
}
