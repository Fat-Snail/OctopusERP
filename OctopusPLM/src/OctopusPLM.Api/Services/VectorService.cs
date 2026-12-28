using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Qdrant.Client;
using Qdrant.Client.Grpc;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using OnnxSessionOptions = Microsoft.ML.OnnxRuntime.SessionOptions;
using SharpImage = SixLabors.ImageSharp.Image;

namespace OctopusPLM.Api.Services;

/// <summary>以图搜商品：CLIP ONNX（图片 → 512维向量）→ Qdrant 向量搜索</summary>
public class VectorService : IDisposable
{
    private readonly QdrantClient _qdrant;
    private readonly IHttpClientFactory _http;
    private readonly ILogger<VectorService> _log;
    private InferenceSession? _session;
    private string? _embedOutputName;

    private const long MinModelBytes = 50L * 1024 * 1024; // 小于该阈值视为下载不完整
    private static string _cacheDirectory = DefaultCacheDirectory();

    /// <summary>模型缓存目录：页面下载的模型落在这里，重启/重新编译不会丢失。</summary>
    public static string CacheDirectory => _cacheDirectory;

    /// <summary>下载目标路径（稳定缓存），不再写入 bin 输出目录。</summary>
    public static string ModelPath => Path.Combine(CacheDirectory, "clip_vision.onnx");

    public bool IsModelLoaded => _session is not null;

    private static string DefaultCacheDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".octopus", "models");

    /// <summary>
    /// 缓存目录优先级：显式配置 Vector:ModelCacheDir（ASP.NET 中亦可设 Vector__ModelCacheDir）
    /// → 环境变量 OCTOPUS_MODEL_CACHE_DIR（与 restart.sh / download-models.sh 共用）
    /// → 默认 ~/.octopus/models。测试也可显式指定临时目录。
    /// </summary>
    public static void ConfigureCacheDirectory(string? configured)
    {
        var envDir = Environment.GetEnvironmentVariable("OCTOPUS_MODEL_CACHE_DIR");
        var resolved = !string.IsNullOrWhiteSpace(configured)
            ? configured
            : !string.IsNullOrWhiteSpace(envDir)
                ? envDir
                : null;
        _cacheDirectory = string.IsNullOrWhiteSpace(resolved)
            ? DefaultCacheDirectory()
            : Path.GetFullPath(resolved);
        Directory.CreateDirectory(_cacheDirectory);
    }

    public static bool IsUsableModel(string path)
    {
        try { return File.Exists(path) && new FileInfo(path).Length >= MinModelBytes; }
        catch { return false; }
    }

    /// <summary>优先返回缓存文件；旧版本写在 bin/Models 的文件作为兼容回退。</summary>
    public static string? FindUsableModel()
    {
        if (IsUsableModel(ModelPath)) return ModelPath;
        var legacy = Path.Combine(AppContext.BaseDirectory, "Models", "clip_vision.onnx");
        return IsUsableModel(legacy) ? legacy : null;
    }

    /// <summary>把旧版 bin/Models 的模型迁移到稳定缓存，避免每次 build 后丢失。</summary>
    public static bool MigrateLegacyModel()
    {
        if (IsUsableModel(ModelPath)) return false;
        var legacy = Path.Combine(AppContext.BaseDirectory, "Models", "clip_vision.onnx");
        if (!IsUsableModel(legacy)) return false;
        File.Copy(legacy, ModelPath, overwrite: true);
        return true;
    }

    /// <summary>缓存命中但当前进程未加载时，直接热加载，避免重复下载。</summary>
    public static bool TryLoadCachedModel(VectorService vector)
    {
        if (FindUsableModel() is null) return false;
        vector.LoadModel();
        return true;
    }

    private const string Collection = "plm_products";
    private const uint VectorDim = 512; // CLIP ViT-B/32

    // CLIP 标准归一化参数
    private static readonly float[] Mean = [0.48145466f, 0.4578275f, 0.40821073f];
    private static readonly float[] Std  = [0.26862954f, 0.26130258f, 0.27577711f];

    public VectorService(IConfiguration config, IHttpClientFactory http, ILogger<VectorService> log)
    {
        _http = http;
        _log = log;
        ConfigureCacheDirectory(config["Vector:ModelCacheDir"]);

        _qdrant = new QdrantClient(
            host: config["Vector:QdrantHost"] ?? "localhost",
            port: int.Parse(config["Vector:QdrantPort"] ?? "6334"));

        // 图搜是可选能力：模型初始化（迁移/加载）的任何异常都不能让构造失败，
        // 否则所有注入本服务的 Controller（商品创建/列表/审核等）都会 500。
        // 典型触发：模型文件损坏/稀疏、下载残缺，或测试并发迁移时目标目录被清理。
        // 降级为「未加载」状态即可——图搜接口会据此返回空结果，核心业务不受影响。
        try
        {
            if (MigrateLegacyModel())
                _log.LogInformation("CLIP 模型已从旧目录迁移到缓存：{Path}", ModelPath);

            if (FindUsableModel() is not null)
            {
                LoadModel();
            }
            else
                _log.LogWarning("CLIP 模型文件不存在或不完整，图搜功能不可用。请在管理页面下载模型（下载后会缓存在 {Path}）。", ModelPath);
        }
        catch (Exception ex)
        {
            // 关键：吞掉所有模型初始化异常，保证 VectorService 永远可构造。
            _log.LogWarning(ex, "CLIP 模型初始化失败，图搜功能将不可用（不影响商品等核心功能）：{Path}", ModelPath);
        }
    }

    /// <summary>下载完成后由 ModelDownloadService 调用，热加载模型无需重启</summary>
    public void LoadModel()
    {
        var options = new OnnxSessionOptions();
        try   { options.AppendExecutionProvider_CoreML(); _log.LogInformation("CLIP：CoreML EP 已启用"); }
        catch { _log.LogInformation("CLIP：CoreML 不可用，使用 CPU 推理"); }

        var modelFile = FindUsableModel() ?? ModelPath;
        _session?.Dispose();
        _session = new InferenceSession(modelFile, options);
        _embedOutputName = _session.OutputMetadata.Keys
            .FirstOrDefault(k => k.Contains("embed", StringComparison.OrdinalIgnoreCase))
            ?? _session.OutputMetadata.Keys.First();

        _log.LogInformation("CLIP 模型加载完成（{Path}），输出节点：{Name}", modelFile, _embedOutputName);
    }

    /// <summary>确保 Qdrant collection 存在且维度正确（自动重建）</summary>
    public async Task EnsureCollectionAsync()
    {
        try
        {
            if (await _qdrant.CollectionExistsAsync(Collection))
            {
                var info = await _qdrant.GetCollectionInfoAsync(Collection);
                var existingSize = info.Config?.Params?.VectorsConfig?.Params?.Size ?? 0;
                if (existingSize == VectorDim)
                {
                    _log.LogInformation("Qdrant collection '{Col}' 已存在（维度 {Dim}），跳过创建", Collection, VectorDim);
                    return;
                }
                _log.LogInformation("Qdrant collection 维度不匹配（{Old} → {New}），重建中...", existingSize, VectorDim);
                await _qdrant.DeleteCollectionAsync(Collection);
            }

            await _qdrant.CreateCollectionAsync(Collection, new VectorParams
            {
                Size = VectorDim,
                Distance = Distance.Cosine
            });
            _log.LogInformation("Qdrant collection '{Col}' 创建完成（维度 {Dim}）", Collection, VectorDim);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Qdrant collection 初始化失败，向量搜索不可用");
        }
    }

    /// <summary>下载商品主图 → CLIP 推理 → 存入 Qdrant</summary>
    public async Task<(bool ok, string description)> IndexProductAsync(
        long productId, string imageUrl, string productName)
    {
        if (!IsModelLoaded) return (false, "CLIP 模型未加载，请先在系统设置中下载模型");
        try
        {
            var client = _http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(30);
            var imageBytes = await client.GetByteArrayAsync(imageUrl);

            var vector = GetImageVector(imageBytes);
            if (vector is null) return (false, "");

            var point = new PointStruct
            {
                Id = (ulong)productId,
                Vectors = vector,
                Payload =
                {
                    ["product_id"]   = (long)productId,
                    ["product_name"] = productName,
                }
            };
            await _qdrant.UpsertAsync(Collection, [point]);
            return (true, "");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "商品 {Id} 向量化失败", productId);
            return (false, "");
        }
    }

    /// <summary>上传图片字节 → CLIP 推理 → Qdrant 搜索</summary>
    public async Task<(List<ImageSearchHit> Hits, string QueryDescription)> SearchByImageAsync(
        byte[] imageBytes, int limit = 10)
    {
        if (!IsModelLoaded) return ([], "CLIP 模型未加载，请先在系统设置中下载模型");
        try
        {
            var vector = GetImageVector(imageBytes);
            if (vector is null) return ([], "");

            // Qdrant.Client 1.20 起 SearchAsync 已过时，改用 QueryAsync + Query.Nearest
            var hits = await _qdrant.QueryAsync(
                collectionName: Collection,
                query: new Query { Nearest = vector },
                limit: (ulong)limit,
                payloadSelector: new WithPayloadSelector { Enable = true },
                scoreThreshold: 0.20f); // CLIP 余弦相似度阈值

            var result = hits
                .Select(h => new ImageSearchHit
                {
                    ProductId = h.Id.HasNum ? (long)h.Id.Num : 0,
                    Score = h.Score,
                    ImageDescription = "",
                })
                .Where(h => h.ProductId > 0)
                .ToList();

            return (result, "");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "图片搜索失败");
            return ([], "");
        }
    }

    // ── 推理核心 ──────────────────────────────────────────────────────────────

    private float[]? GetImageVector(byte[] imageBytes)
    {
        try
        {
            var tensor = PreprocessImage(imageBytes);
            var inputs = new[] { NamedOnnxValue.CreateFromTensor("pixel_values", tensor) };
            using var outputs = _session!.Run(inputs);

            var embedOutput = outputs.FirstOrDefault(o => o.Name == _embedOutputName)
                ?? outputs.First();

            var raw = embedOutput.AsEnumerable<float>().ToArray();

            // L2 归一化，保证余弦相似度计算正确
            var norm = MathF.Sqrt(raw.Sum(x => x * x));
            if (norm > 0f)
                for (int i = 0; i < raw.Length; i++)
                    raw[i] /= norm;

            return raw;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "CLIP 推理失败");
            return null;
        }
    }

    private static DenseTensor<float> PreprocessImage(byte[] imageBytes)
    {
        using var image = SharpImage.Load<Rgb24>(imageBytes);
        image.Mutate(x => x.Resize(224, 224));

        var data = new float[1 * 3 * 224 * 224];
        for (int y = 0; y < 224; y++)
        {
            for (int x = 0; x < 224; x++)
            {
                var p = image[x, y];
                data[0 * 224 * 224 + y * 224 + x] = (p.R / 255f - Mean[0]) / Std[0];
                data[1 * 224 * 224 + y * 224 + x] = (p.G / 255f - Mean[1]) / Std[1];
                data[2 * 224 * 224 + y * 224 + x] = (p.B / 255f - Mean[2]) / Std[2];
            }
        }
        return new DenseTensor<float>(data, [1, 3, 224, 224]);
    }

    public void Dispose() => _session?.Dispose();
}

public class ImageSearchHit
{
    public long ProductId { get; set; }
    public float Score { get; set; }
    public string ImageDescription { get; set; } = "";
}
