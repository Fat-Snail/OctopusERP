using System.Text;

namespace OctopusPLM.Api.Services;

/// <summary>
/// 商品主图向量的本地持久化索引（不依赖 Qdrant / Docker）。
/// 512 维向量写入单个二进制文件，检索用余弦相似度线性扫描；
/// 万级商品规模下单次检索在毫秒级，重启后自动从文件加载。
/// </summary>
public sealed class LocalVectorStore
{
    private const int Magic = 0x4F504C56; // "OPLV"
    private const int FormatVersion = 1;

    private readonly object _gate = new();
    private readonly Dictionary<long, float[]> _vectors = new();
    private readonly string _path;
    private readonly int _dim;
    private readonly ILogger? _log;
    private bool _loaded;

    public LocalVectorStore(string filePath, int dimension, ILogger? log = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("向量库文件路径不能为空", nameof(filePath));
        if (dimension <= 0)
            throw new ArgumentOutOfRangeException(nameof(dimension));

        _path = filePath;
        _dim = dimension;
        _log = log;
    }

    public string FilePath => _path;

    public int Dimension => _dim;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                EnsureLoadedLocked();
                return _vectors.Count;
            }
        }
    }

    /// <summary>从文件加载索引（幂等）。文件不存在视为空库。</summary>
    public void EnsureLoaded()
    {
        lock (_gate)
        {
            EnsureLoadedLocked();
        }
    }

    /// <summary>新增或更新某个商品的向量，并立即持久化（原子替换文件）。</summary>
    public void Upsert(long productId, float[] vector)
    {
        ArgumentNullException.ThrowIfNull(vector);
        if (vector.Length != _dim)
            throw new ArgumentException($"向量维度应为 {_dim}，实际 {vector.Length}", nameof(vector));

        lock (_gate)
        {
            EnsureLoadedLocked();
            _vectors[productId] = (float[])vector.Clone();
            SaveLocked();
        }
    }

    /// <summary>按余弦相似度检索最相似的 Top-N 商品（余弦值需达到 minScore）。</summary>
    public List<VectorHit> Search(float[] query, int limit, float minScore = 0.20f)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Length != _dim)
            throw new ArgumentException($"查询向量维度应为 {_dim}，实际 {query.Length}", nameof(query));
        if (limit <= 0)
            return [];

        lock (_gate)
        {
            EnsureLoadedLocked();

            var queryNorm = 0.0;
            foreach (var q in query) queryNorm += q * q;
            if (queryNorm <= 0)
                return [];
            var queryInvNorm = 1.0 / Math.Sqrt(queryNorm);

            var hits = new List<VectorHit>();
            foreach (var (id, v) in _vectors)
            {
                var dot = 0.0;
                var norm = 0.0;
                for (var i = 0; i < _dim; i++)
                {
                    dot += query[i] * v[i];
                    norm += v[i] * v[i];
                }
                if (norm <= 0) continue;

                var score = (float)(dot * queryInvNorm / Math.Sqrt(norm));
                if (score >= minScore)
                    hits.Add(new VectorHit(id, score));
            }

            return hits
                .OrderByDescending(h => h.Score)
                .ThenBy(h => h.ProductId)
                .Take(limit)
                .ToList();
        }
    }

    private void EnsureLoadedLocked()
    {
        if (_loaded) return;
        _loaded = true;

        if (!File.Exists(_path)) return;

        try
        {
            using var fs = File.OpenRead(_path);
            using var br = new BinaryReader(fs, Encoding.UTF8);
            if (fs.Length < 16
                || br.ReadInt32() != Magic
                || br.ReadInt32() != FormatVersion
                || br.ReadInt32() != _dim)
            {
                _log?.LogWarning("本地向量库格式或维度不匹配，已按空库处理：{Path}", _path);
                return;
            }

            var count = br.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var id = br.ReadInt64();
                var vector = new float[_dim];
                for (var j = 0; j < _dim; j++)
                    vector[j] = br.ReadSingle();
                _vectors[id] = vector;
            }
        }
        catch (Exception ex)
        {
            _vectors.Clear();
            _log?.LogWarning(ex, "本地向量库读取失败，已按空库处理：{Path}", _path);
        }
    }

    private void SaveLocked()
    {
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var tmp = _path + ".tmp";
            using (var fs = File.Create(tmp))
            using (var bw = new BinaryWriter(fs, Encoding.UTF8))
            {
                bw.Write(Magic);
                bw.Write(FormatVersion);
                bw.Write(_dim);
                bw.Write(_vectors.Count);
                foreach (var (id, vector) in _vectors)
                {
                    bw.Write(id);
                    foreach (var x in vector)
                        bw.Write(x);
                }
            }
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "本地向量库写入失败：{Path}", _path);
        }
    }
}

public readonly record struct VectorHit(long ProductId, float Score);
