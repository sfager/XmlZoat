using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

namespace XmlZoat.Benchmarks;

/// <summary>
/// Entry point. Run with <c>dotnet run -c Release -f net8.0 -- --filter *</c>; see bench/README.md.
/// </summary>
public static class Program
{
    /// <summary>Runs the benchmarks selected on the command line.</summary>
    /// <returns>1 if a benchmark failed, so that CI notices; BenchmarkDotNet reports a failure only in its output.</returns>
    public static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--print-sizes")
        {
            foreach (int items in new[] { 1_000, 20_000 })
            {
                System.Console.WriteLine(items + " items: " + System.Text.Encoding.UTF8.GetByteCount(Documents.SampleDocument.Generate(items)) + " bytes");
            }

            return 0;
        }

        foreach (Summary summary in BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args))
        {
            if (summary.HasCriticalValidationErrors)
            {
                return 1;
            }

            foreach (BenchmarkReport report in summary.Reports)
            {
                if (!report.Success)
                {
                    return 1;
                }
            }
        }

        return 0;
    }
}
