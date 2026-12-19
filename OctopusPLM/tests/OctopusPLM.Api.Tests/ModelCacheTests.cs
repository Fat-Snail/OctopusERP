using FluentAssertions;
using OctopusPLM.Api.Services;

namespace OctopusPLM.Api.Tests;

/// <summary>CLIP 模型缓存：下载一次后长期复用，重启/重新编译不丢失。</summary>
public class ModelCacheTests : IDisposable
{
    private readonly string _tempDir;

    public ModelCacheTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "octopus-model-cache-" + Guid.NewGuid().ToString("N"));
        VectorService.ConfigureCacheDirectory(_tempDir);
    }

    public void Dispose()
    {
        VectorService.ConfigureCacheDirectory(null);
        try { Directory.Delete(_tempDir, recursive: true); } catch { /* ignore */ }
    }

    private static void CreateSparseFile(string path, long bytes)
    {
        using var fs = File.Create(path);
        fs.SetLength(bytes);
    }

    [Fact]
    public void ConfigureCacheDirectory_PointsToStableCache()
    {
        VectorService.CacheDirectory.Should().Be(Path.GetFullPath(_tempDir));
        VectorService.ModelPath.Should().Be(Path.Combine(Path.GetFullPath(_tempDir), "clip_vision.onnx"));
    }

    [Fact]
    public void IsUsableModel_RequiresMinimumSize()
    {
        var path = VectorService.ModelPath;
        VectorService.IsUsableModel(path).Should().BeFalse();

        CreateSparseFile(path, 1024);
        VectorService.IsUsableModel(path).Should().BeFalse();

        CreateSparseFile(path, 51L * 1024 * 1024);
        VectorService.IsUsableModel(path).Should().BeTrue();
    }

    [Fact]
    public void FindUsableModel_PrefersCache()
    {
        var path = VectorService.ModelPath;
        VectorService.FindUsableModel().Should().BeNull();

        CreateSparseFile(path, 51L * 1024 * 1024);
        VectorService.FindUsableModel().Should().Be(path);
    }

    [Fact]
    public void MigrateLegacyModel_CopiesOldFileIntoCache()
    {
        var legacyDir = Path.Combine(AppContext.BaseDirectory, "Models");
        Directory.CreateDirectory(legacyDir);
        var legacy = Path.Combine(legacyDir, "clip_vision.onnx");
        CreateSparseFile(legacy, 51L * 1024 * 1024);
        try
        {
            VectorService.MigrateLegacyModel().Should().BeTrue();
            VectorService.IsUsableModel(VectorService.ModelPath).Should().BeTrue();
        }
        finally
        {
            if (File.Exists(legacy)) File.Delete(legacy);
        }
    }
}
