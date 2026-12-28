using FluentAssertions;
using OctopusPLM.Api.Services;
using System.Net;
using System.Net.Http;

namespace OctopusPLM.Api.Tests;

/// <summary>
/// ModelCacheTests 会改写 VectorService 的全局静态缓存目录，并在 bin/Models 下
/// 生成稀疏「假模型」文件。若与其它测试类并行，其它 Factory 构造 VectorService 时
/// 可能命中这个假文件并尝试加载，导致商品等接口 500（CI 上曾确定性复现）。
/// 用 DisableParallelization 的 Collection 把这些用例与其它测试类隔离开。
/// </summary>
[CollectionDefinition("VectorStaticState", DisableParallelization = true)]
public class VectorStaticStateCollection;

/// <summary>CLIP 模型缓存：下载一次后长期复用，重启/重新编译不丢失。</summary>
[Collection("VectorStaticState")]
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
    public void ConfigureCacheDirectory_UsesEnvVarFallback_AndExplicitConfigWins()
    {
        var envDir = Path.Combine(Path.GetTempPath(), "octopus-model-env-" + Guid.NewGuid().ToString("N"));
        var configuredDir = Path.Combine(Path.GetTempPath(), "octopus-model-cfg-" + Guid.NewGuid().ToString("N"));
        var previous = Environment.GetEnvironmentVariable("OCTOPUS_MODEL_CACHE_DIR");
        try
        {
            Environment.SetEnvironmentVariable("OCTOPUS_MODEL_CACHE_DIR", envDir);
            VectorService.ConfigureCacheDirectory(null);
            VectorService.CacheDirectory.Should().Be(Path.GetFullPath(envDir));

            VectorService.ConfigureCacheDirectory(configuredDir);
            VectorService.CacheDirectory.Should().Be(Path.GetFullPath(configuredDir));
        }
        finally
        {
            Environment.SetEnvironmentVariable("OCTOPUS_MODEL_CACHE_DIR", previous);
            VectorService.ConfigureCacheDirectory(_tempDir);
            try { Directory.Delete(envDir, recursive: true); } catch { /* ignore */ }
            try { Directory.Delete(configuredDir, recursive: true); } catch { /* ignore */ }
        }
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
    public void OrderSources_UsesQuantizedModelAndPrefersChosenMirror()
    {
        var official = ModelDownloadService.OrderSources(useMirror: false);
        official.Should().HaveCount(3);
        official[0].Name.Should().Be("官方源");
        official.Select(x => x.Url).Should().OnlyContain(u => u.Contains("vision_model_quantized.onnx"));

        var mirror = ModelDownloadService.OrderSources(useMirror: true);
        mirror[0].Name.Should().Be("镜像源");
        mirror.Should().BeEquivalentTo(official); // 同一组源，只是顺序不同
    }

    [Fact]
    public void CreateDownloadClient_UsesProxyFromEnvironment()
    {
        var factory = new TestHttpClientFactory();
        var previous = Environment.GetEnvironmentVariable("HTTPS_PROXY");
        try
        {
            Environment.SetEnvironmentVariable("HTTPS_PROXY", "http://127.0.0.1:18923");
            using var client = ModelDownloadService.CreateDownloadClient(factory);
            client.Timeout.Should().Be(TimeSpan.FromMinutes(15));
            factory.Calls.Should().Be(0, "有代理时应自建 client，不走工厂默认 client");
        }
        finally
        {
            Environment.SetEnvironmentVariable("HTTPS_PROXY", previous);
        }
    }

    [Fact]
    public void CreateDownloadClient_FallsBackToFactoryWithoutProxy()
    {
        var factory = new TestHttpClientFactory();
        var vars = new[] { "HTTPS_PROXY", "https_proxy", "HTTP_PROXY", "http_proxy" };
        var saved = vars.ToDictionary(v => v, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var v in vars) Environment.SetEnvironmentVariable(v, null);
            using var client = ModelDownloadService.CreateDownloadClient(factory);
            client.Should().NotBeNull();
            factory.Calls.Should().Be(1);
        }
        finally
        {
            foreach (var v in vars) Environment.SetEnvironmentVariable(v, saved[v]);
        }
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

/// <summary>记录 CreateClient 调用次数，验证代理分支是否绕开工厂。</summary>
internal sealed class TestHttpClientFactory : IHttpClientFactory
{
    public int Calls { get; private set; }
    public HttpClient CreateClient(string name)
    {
        Calls++;
        return new HttpClient(new HttpClientHandler { Proxy = null, UseProxy = false });
    }
}
