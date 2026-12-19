using System.Net;

namespace OctopusPLM.Api.Services;

public enum DownloadState { Idle, Downloading, Done, Error }

public record DownloadStatus(
    DownloadState State,
    double ProgressPct,
    double DownloadedMb,
    double TotalMb,
    bool ModelLoaded,
    string? Error,
    string Phase,
    string? Source = null); // checking | downloading | verifying | loading | ready | error

/// <summary>
/// 管理 CLIP 模型的手动下载进度（Singleton）。
///
/// 下载走显式代理 + 多源回退：
/// - .NET HttpClient 不读 HTTP_PROXY/HTTPS_PROXY 环境变量（与 curl 不同），
///   直连 HuggingFace 在国内网络会被 TLS 重置（unexpected EOF during handshake），
///   因此这里显式读环境变量并配置 WebProxy。
/// - 任一源失败自动换下一个，错误汇总所有源，避免「两个源都报同一个错」却不知道原因。
/// - 使用量化版（约 85MB）而非完整版（约 350MB），下载更快、更不易中断。
/// </summary>
public class ModelDownloadService
{
    private const string ModelFile = "vision_model_quantized.onnx";
    private static readonly (string Name, string Url)[] Sources =
    [
        ("官方源", $"https://huggingface.co/Xenova/clip-vit-base-patch32/resolve/main/onnx/{ModelFile}"),
        ("镜像源", $"https://hf-mirror.com/Xenova/clip-vit-base-patch32/resolve/main/onnx/{ModelFile}"),
        ("ModelScope", $"https://www.modelscope.cn/models/Xenova/clip-vit-base-patch32/resolve/master/onnx/{ModelFile}"),
    ];

    private volatile DownloadState _state = DownloadState.Idle;
    private long _downloaded;
    private long _total = -1;
    private string? _error;
    private string _phase = "checking";
    private string? _source;

    private readonly IHttpClientFactory _http;
    private readonly ILogger<ModelDownloadService> _log;

    public ModelDownloadService(IHttpClientFactory http, ILogger<ModelDownloadService> log)
    {
        _http = http;
        _log = log;
    }

    /// <summary>显式读代理环境变量；无代理时退回工厂默认 client。</summary>
    public static HttpClient CreateDownloadClient(IHttpClientFactory factory)
    {
        var proxyUrl = Environment.GetEnvironmentVariable("HTTPS_PROXY")
                    ?? Environment.GetEnvironmentVariable("https_proxy")
                    ?? Environment.GetEnvironmentVariable("HTTP_PROXY")
                    ?? Environment.GetEnvironmentVariable("http_proxy");

        if (string.IsNullOrWhiteSpace(proxyUrl))
            return factory.CreateClient();

        var handler = new HttpClientHandler
        {
            Proxy = new WebProxy(proxyUrl),
            UseProxy = true,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(15) };
    }

    /// <summary>按用户偏好排序源：选镜像时镜像优先，否则官方优先；其余依次回退。</summary>
    public static (string Name, string Url)[] OrderSources(bool useMirror) =>
        useMirror
            ? [Sources[1], Sources[0], Sources[2]]
            : [Sources[0], Sources[1], Sources[2]];

    public DownloadStatus GetStatus(bool modelLoaded) => new(
        State: _state,
        ProgressPct: _total > 0 ? Math.Round(_downloaded * 100.0 / _total, 1) : 0,
        DownloadedMb: Math.Round(_downloaded / 1048576.0, 1),
        TotalMb: Math.Round(_total > 0 ? _total / 1048576.0 : 0, 1),
        ModelLoaded: modelLoaded,
        Error: _error,
        Phase: modelLoaded ? "ready" : _state == DownloadState.Error ? "error" : _phase,
        Source: _source);

    /// <summary>触发下载。已在下载中返回 false。</summary>
    public bool TryStart(bool useMirror, VectorService vector)
    {
        if (_state == DownloadState.Downloading) return false;

        _state = DownloadState.Downloading;
        _downloaded = 0;
        _total = -1;
        _error = null;
        _phase = "checking";
        _source = null;

        _ = Task.Run(() => RunAsync(useMirror, vector));
        return true;
    }

    private async Task RunAsync(bool useMirror, VectorService vector)
    {
        var dest = VectorService.ModelPath;
        var tmp = dest + ".tmp";
        var failures = new List<string>();

        _phase = "checking";
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

        using var client = CreateDownloadClient(_http);
        var sources = OrderSources(useMirror);

        foreach (var (name, url) in sources)
        {
            _source = name;
            _downloaded = 0;
            _total = -1;

            try
            {
                _phase = "downloading";
                _log.LogInformation("CLIP 模型下载：尝试 {Source} ({Url})", name, url);

                using var resp = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();

                _total = resp.Content.Headers.ContentLength ?? -1;

                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var dst = File.Create(tmp);

                var buf = new byte[65536];
                int read;
                while ((read = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, read));
                    Interlocked.Add(ref _downloaded, read);
                }

                _phase = "verifying";
                await dst.FlushAsync();
                dst.Close();

                if (!VectorService.IsUsableModel(tmp))
                {
                    var len = File.Exists(tmp) ? new FileInfo(tmp).Length : 0;
                    throw new IOException($"下载文件不完整（{len / 1048576.0:F1} MB，小于 50 MB 阈值）");
                }

                File.Move(tmp, dest, overwrite: true);

                _phase = "loading";
                _log.LogInformation("CLIP 模型下载完成（{MB:F1} MB，来源 {Source}），正在加载...",
                    _downloaded / 1048576.0, name);
                vector.LoadModel();
                _state = DownloadState.Done;
                _phase = "ready";
                return;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "CLIP 模型从 {Source} 下载失败，尝试下一个源", name);
                failures.Add($"{name}：{ex.Message}");
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        _error = "所有模型源均下载失败 → " + string.Join(" | ", failures);
        _state = DownloadState.Error;
        _phase = "error";
        _log.LogError("CLIP 模型下载失败：{Error}", _error);
    }
}
