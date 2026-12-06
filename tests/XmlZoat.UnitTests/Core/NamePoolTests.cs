using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using XmlZoat.Core.Names;

namespace XmlZoat.UnitTests.Core;

[TestFixture]
public class NamePoolTests
{
    [Test]
    public void Allocate_SameName_ReturnsSameCode()
    {
        // Arrange
        var pool = new NamePool();

        // Act
        int first = pool.Allocate("urn:a", "item");
        int second = pool.Allocate("urn:a", "item");

        // Assert
        Assert.That(second, Is.EqualTo(first));
    }

    [Test]
    public void Allocate_DifferentNamespaceOrLocalName_ReturnsDifferentCodes()
    {
        var pool = new NamePool();

        int a = pool.Allocate("urn:a", "item");
        int b = pool.Allocate("urn:b", "item");
        int c = pool.Allocate("urn:a", "other");

        Assert.That(new[] { a, b, c }, Is.Unique);
    }

    [Test]
    public void Accessors_ReturnTheInternedParts()
    {
        var pool = new NamePool();

        int code = pool.Allocate(NamespaceUris.Xs, "integer");

        Assert.Multiple(() =>
        {
            Assert.That(pool.GetLocalName(code), Is.EqualTo("integer"));
            Assert.That(pool.GetNamespaceUri(code), Is.EqualTo(NamespaceUris.Xs));
            Assert.That(pool.GetUriCode(code), Is.EqualTo(UriCodes.Xs));
            Assert.That(pool.GetClarkName(code), Is.EqualTo("{http://www.w3.org/2001/XMLSchema}integer"));
        });
    }

    [Test]
    public void Constructor_PreallocatesWellKnownUris()
    {
        var pool = new NamePool();

        for (int code = 0; code < UriCodes.Predefined.Length; code++)
        {
            Assert.That(pool.GetUri(code), Is.EqualTo(UriCodes.Predefined[code]));
        }
    }

    [Test]
    public void TryGetNameCode_UnknownName_ReturnsFalse()
    {
        var pool = new NamePool();

        bool found = pool.TryGetNameCode("urn:none", "missing", out _);

        Assert.That(found, Is.False);
    }

    [Test]
    public void Allocate_ManyNames_GrowsAcrossChunks()
    {
        var pool = new NamePool();

        int[] codes = Enumerable.Range(0, 5000).Select(i => pool.Allocate("urn:x", "n" + i)).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(codes, Is.EqualTo(Enumerable.Range(0, 5000).ToArray()));
            Assert.That(pool.GetLocalName(codes[4321]), Is.EqualTo("n4321"));
        });
    }

    [Test]
    public void Allocate_Concurrently_GivesEachNameOneCode()
    {
        // Arrange
        var pool = new NamePool();
        var seen = new ConcurrentDictionary<string, int>();
        bool consistent = true;

        // Act
        Parallel.For(0, 64, worker =>
        {
            for (int i = 0; i < 2000; i++)
            {
                string local = "n" + ((i * 7 + worker) % 1500);
                int code = pool.Allocate("urn:p", local);
                int existing = seen.GetOrAdd(local, code);
                if (existing != code || pool.GetLocalName(code) != local)
                {
                    consistent = false;
                }
            }
        });

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(consistent, Is.True);
            Assert.That(pool.NameCount, Is.EqualTo(1500));
        });
    }
}
