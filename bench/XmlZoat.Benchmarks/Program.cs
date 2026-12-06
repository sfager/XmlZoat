using BenchmarkDotNet.Running;

namespace XmlZoat.Benchmarks;

/// <summary>
/// Entry point. Run with <c>dotnet run -c Release -f net8.0 -- --filter *</c>; see bench/README.md.
/// </summary>
public static class Program
{
    /// <summary>Runs the benchmarks selected on the command line.</summary>
    public static void Main(string[] args) => BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
}
