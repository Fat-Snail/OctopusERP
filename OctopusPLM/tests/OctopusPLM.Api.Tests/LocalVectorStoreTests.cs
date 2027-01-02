using FluentAssertions;
using OctopusPLM.Api.Services;

namespace OctopusPLM.Api.Tests;

/// <summary>本地向量索引：余弦检索、阈值/数量限制、持久化与容错。</summary>
public class LocalVectorStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly string _path;

    public LocalVectorStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "octopus-vector-store-" + Guid.NewGuid().ToString("N"));
        _path = Path.Combine(_dir, "plm_vectors.bin");
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
        catch { /* 清理失败不影响断言 */ }
    }

    private LocalVectorStore NewStore(int dim = 4) => new(_path, dim);

    [Fact]
    public void Upsert_ThenSearch_ReturnsNearestFirst()
    {
        var store = NewStore();
        store.Upsert(1, [1f, 0f, 0f, 0f]);
        store.Upsert(2, [0f, 1f, 0f, 0f]);
        store.Upsert(3, [0.7f, 0.7f, 0f, 0f]);

        var hits = store.Search([0.8f, 0.6f, 0f, 0f], limit: 10, minScore: 0.20f);

        hits.Select(h => h.ProductId).Should().Equal(3, 1, 2);
        hits[0].Score.Should().BeApproximately(0.9899f, 0.001f);
        hits[1].Score.Should().BeApproximately(0.8f, 0.001f);
        hits[2].Score.Should().BeApproximately(0.6f, 0.001f);
    }

    [Fact]
    public void Search_FiltersBelowMinScore()
    {
        var store = NewStore();
        store.Upsert(1, [1f, 0f, 0f, 0f]);
        store.Upsert(2, [0f, 1f, 0f, 0f]);

        var hits = store.Search([1f, 0f, 0f, 0f], limit: 10, minScore: 0.20f);

        hits.Should().ContainSingle();
        hits[0].ProductId.Should().Be(1);
    }

    [Fact]
    public void Search_RespectsLimit()
    {
        var store = NewStore();
        for (var i = 1; i <= 5; i++)
            store.Upsert(i, [1f, 0.01f * i, 0f, 0f]);

        var hits = store.Search([1f, 0f, 0f, 0f], limit: 2, minScore: 0.20f);

        hits.Should().HaveCount(2);
        hits.Select(h => h.ProductId).Should().Equal(1, 2);
    }

    [Fact]
    public void Search_IgnoresZeroVector()
    {
        var store = NewStore();
        store.Upsert(1, [0f, 0f, 0f, 0f]);
        store.Upsert(2, [1f, 0f, 0f, 0f]);

        var hits = store.Search([1f, 0f, 0f, 0f], limit: 10);

        hits.Should().ContainSingle();
        hits[0].ProductId.Should().Be(2);
    }

    [Fact]
    public void Search_ZeroQuery_ReturnsEmpty()
    {
        var store = NewStore();
        store.Upsert(1, [1f, 0f, 0f, 0f]);

        store.Search([0f, 0f, 0f, 0f], limit: 10).Should().BeEmpty();
        store.Search([1f, 0f, 0f, 0f], limit: 0).Should().BeEmpty();
    }

    [Fact]
    public void Upsert_SameProduct_ReplacesVector()
    {
        var store = NewStore();
        store.Upsert(1, [1f, 0f, 0f, 0f]);
        store.Upsert(1, [0f, 1f, 0f, 0f]);

        store.Count.Should().Be(1);
        var hits = store.Search([0f, 1f, 0f, 0f], limit: 10);
        hits.Should().ContainSingle();
        hits[0].Score.Should().BeApproximately(1f, 0.0001f);
    }

    [Fact]
    public void PersistsAcrossInstances_AndLoadsLazily()
    {
        var first = NewStore();
        first.Upsert(42, [1f, 0f, 0f, 0f]);
        File.Exists(_path).Should().BeTrue();
        File.Exists(_path + ".tmp").Should().BeFalse();

        var second = NewStore();
        second.Count.Should().Be(1);
        var hits = second.Search([1f, 0f, 0f, 0f], limit: 10);
        hits.Should().ContainSingle();
        hits[0].ProductId.Should().Be(42);
    }

    [Fact]
    public void MissingFile_IsEmptyStore()
    {
        var store = NewStore();
        store.Count.Should().Be(0);
        store.Search([1f, 0f, 0f, 0f], limit: 10).Should().BeEmpty();
    }

    [Fact]
    public void CorruptFile_IsTreatedAsEmpty()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(_path, [1, 2, 3, 4, 5, 6, 7]);

        var store = NewStore();
        store.Count.Should().Be(0);
        store.Upsert(1, [1f, 0f, 0f, 0f]);
        store.Count.Should().Be(1);
    }

    [Fact]
    public void DimensionMismatch_Throws()
    {
        var store = NewStore(dim: 4);

        store.Invoking(s => s.Upsert(1, [1f, 0f])).Should().Throw<ArgumentException>();
        store.Invoking(s => s.Search([1f, 0f], limit: 5)).Should().Throw<ArgumentException>();
    }
}
