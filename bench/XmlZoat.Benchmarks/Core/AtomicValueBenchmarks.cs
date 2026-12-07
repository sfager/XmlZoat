using BenchmarkDotNet.Attributes;
using XmlZoat.Core.Items;
using XmlZoat.Core.Names;
using XmlZoat.Core.Types;
using XmlZoat.Core.Types.Casting;
using XmlZoat.Core.Types.Comparison;

namespace XmlZoat.Benchmarks.Core;

/// <summary>
/// Phase 0 micro-benchmarks for the core data model: name interning, casting and value comparison.
/// These are the operations every language layer will sit on, so their cost is tracked from the start.
/// </summary>
[MemoryDiagnoser]
public class AtomicValueBenchmarks
{
    private AtomicValue _integer = null!;
    private AtomicValue _decimal = null!;
    private AtomicValue _double = null!;
    private AtomicValue _dateTime = null!;

    [GlobalSetup]
    public void Setup()
    {
        NamePool.Shared.Allocate("urn:bench", "item");
        _integer = IntegerValue.Of(12345);
        _decimal = AtomicCaster.CastString("12345.5", BuiltInTypes.Decimal, CastContext.Default);
        _double = AtomicCaster.CastString("1.2345678e7", BuiltInTypes.Double, CastContext.Default);
        _dateTime = AtomicCaster.CastString("2002-10-10T12:00:00-05:00", BuiltInTypes.DateTime, CastContext.Default);
    }

    [Benchmark(Description = "NamePool: look up an existing name")]
    public int NamePoolLookup() => NamePool.Shared.Allocate("urn:bench", "item");

    [Benchmark(Description = "Cast string -> xs:integer")]
    public object CastStringToInteger() => AtomicCaster.CastString("123456", BuiltInTypes.Integer, CastContext.Default);

    [Benchmark(Description = "Cast string -> xs:double")]
    public object CastStringToDouble() => AtomicCaster.CastString("1.2345678e7", BuiltInTypes.Double, CastContext.Default);

    [Benchmark(Description = "Cast string -> xs:dateTime")]
    public object CastStringToDateTime() => AtomicCaster.CastString("2002-10-10T12:00:00-05:00", BuiltInTypes.DateTime, CastContext.Default);

    [Benchmark(Description = "xs:double -> canonical string")]
    public string DoubleToString() => _double.GetStringValue();

    [Benchmark(Description = "xs:dateTime -> canonical string")]
    public string DateTimeToString() => _dateTime.GetStringValue();

    [Benchmark(Description = "xs:integer lt xs:decimal")]
    public bool CompareIntegerDecimal() => ValueComparer.Compare(_integer, ComparisonOperator.Lt, _decimal, ComparisonContext.Default);
}
