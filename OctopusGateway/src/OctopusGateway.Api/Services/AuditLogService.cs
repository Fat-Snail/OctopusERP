using Microsoft.Data.Sqlite;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace OctopusGateway.Api.Services;

/// <summary>统一审计事件（跨系统同一模型，追加写不可篡改）。</summary>
public sealed record AuditEvent(
    long EventId,
    string Tenant,
    string System,
    string UserId,
    string Operation,
    string Method,
    string Path,
    string Params,
    string Result,
    int Status,
    string? Error,
    DateTimeOffset OccurredAt,
    long CostMs,
    string TraceId);

/// <summary>审计查询条件。</summary>
public sealed record AuditQuery(
    string? System = null,
    string? UserId = null,
    string? Operation = null,
    int? Status = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    int PageNum = 1,
    int PageSize = 50);

/// <summary>
/// FR-12：网关统一审计日志。所有经 /gw/{system}/** 的请求由中间件写入此处，
/// 提供跨系统查询与按系统/用户/操作/状态/时间筛选。
/// 只暴露 Append / Query —— 没有 Update / Delete，保证追加写不可篡改。
/// </summary>
public sealed class AuditLogService : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly object _gate = new();

    public AuditLogService(IConfiguration config, IWebHostEnvironment env)
    {
        var configured = config["Audit:DbPath"];
        var dbPath = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(env.ContentRootPath, "data", "audit.db")
            : configured;
        if (!string.Equals(dbPath, ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            var dir = Path.GetDirectoryName(dbPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }

        _connection = new SqliteConnection($"Data Source={dbPath}");
        _connection.Open();
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS audit_events (
                    EventId    INTEGER PRIMARY KEY AUTOINCREMENT,
                    Tenant     TEXT NOT NULL DEFAULT '',
                    System     TEXT NOT NULL,
                    UserId     TEXT NOT NULL,
                    Operation  TEXT NOT NULL,
                    Method     TEXT NOT NULL,
                    Path       TEXT NOT NULL,
                    Params     TEXT NOT NULL DEFAULT '',
                    Result     TEXT NOT NULL DEFAULT '',
                    Status     INTEGER NOT NULL,
                    Error      TEXT,
                    OccurredAt TEXT NOT NULL,
                    CostMs     INTEGER NOT NULL DEFAULT 0,
                    TraceId    TEXT NOT NULL DEFAULT ''
                );
                CREATE INDEX IF NOT EXISTS idx_audit_system ON audit_events(System);
                CREATE INDEX IF NOT EXISTS idx_audit_user ON audit_events(UserId);
                CREATE INDEX IF NOT EXISTS idx_audit_time ON audit_events(OccurredAt);
                """;
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>追加一条审计事件。失败由调用方吞掉，不影响请求主链路。</summary>
    public void Append(AuditEvent e)
    {
        lock (_gate)
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO audit_events
                    (Tenant, System, UserId, Operation, Method, Path, Params, Result, Status, Error, OccurredAt, CostMs, TraceId)
                VALUES
                    ($tenant, $system, $user, $op, $method, $path, $params, $result, $status, $error, $at, $cost, $trace)
                """;
            cmd.Parameters.AddWithValue("$tenant", e.Tenant ?? "");
            cmd.Parameters.AddWithValue("$system", e.System ?? "");
            cmd.Parameters.AddWithValue("$user", e.UserId ?? "anonymous");
            cmd.Parameters.AddWithValue("$op", e.Operation ?? "");
            cmd.Parameters.AddWithValue("$method", e.Method ?? "");
            cmd.Parameters.AddWithValue("$path", e.Path ?? "");
            cmd.Parameters.AddWithValue("$params", e.Params ?? "");
            cmd.Parameters.AddWithValue("$result", e.Result ?? "");
            cmd.Parameters.AddWithValue("$status", e.Status);
            cmd.Parameters.AddWithValue("$error", (object?)e.Error ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$at", e.OccurredAt.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$cost", e.CostMs);
            cmd.Parameters.AddWithValue("$trace", e.TraceId ?? "");
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>跨系统分页查询。</summary>
    public (List<AuditEvent> Rows, int Total) Query(AuditQuery q)
    {
        var where = new List<string>();
        var ps = new List<(string Name, object Value)>();
        if (!string.IsNullOrWhiteSpace(q.System)) { where.Add("System = $system"); ps.Add(("$system", q.System)); }
        if (!string.IsNullOrWhiteSpace(q.UserId)) { where.Add("UserId = $user"); ps.Add(("$user", q.UserId)); }
        if (!string.IsNullOrWhiteSpace(q.Operation)) { where.Add("Operation LIKE $op"); ps.Add(("$op", $"%{q.Operation}%")); }
        if (q.Status.HasValue) { where.Add("Status = $status"); ps.Add(("$status", q.Status.Value)); }
        if (q.From.HasValue) { where.Add("OccurredAt >= $from"); ps.Add(("$from", q.From.Value.ToString("O", CultureInfo.InvariantCulture))); }
        if (q.To.HasValue) { where.Add("OccurredAt <= $to"); ps.Add(("$to", q.To.Value.ToString("O", CultureInfo.InvariantCulture))); }
        var clause = where.Count == 0 ? "" : "WHERE " + string.Join(" AND ", where);
        var pageNum = Math.Max(1, q.PageNum);
        var pageSize = Math.Clamp(q.PageSize, 1, 200);

        lock (_gate)
        {
            int total;
            using (var count = _connection.CreateCommand())
            {
                count.CommandText = $"SELECT COUNT(*) FROM audit_events {clause}";
                foreach (var (name, value) in ps) count.Parameters.AddWithValue(name, value);
                total = Convert.ToInt32(count.ExecuteScalar(), CultureInfo.InvariantCulture);
            }

            var rows = new List<AuditEvent>();
            using (var cmd = _connection.CreateCommand())
            {
                cmd.CommandText = $"""
                    SELECT EventId, Tenant, System, UserId, Operation, Method, Path, Params, Result,
                           Status, Error, OccurredAt, CostMs, TraceId
                    FROM audit_events {clause}
                    ORDER BY EventId DESC
                    LIMIT $take OFFSET $skip
                    """;
                foreach (var (name, value) in ps) cmd.Parameters.AddWithValue(name, value);
                cmd.Parameters.AddWithValue("$take", pageSize);
                cmd.Parameters.AddWithValue("$skip", (pageNum - 1) * pageSize);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    rows.Add(new AuditEvent(
                        reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                        reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetString(7),
                        reader.GetString(8), reader.GetInt32(9),
                        reader.IsDBNull(10) ? null : reader.GetString(10),
                        DateTimeOffset.Parse(reader.GetString(11), CultureInfo.InvariantCulture),
                        reader.GetInt64(12), reader.GetString(13)));
                }
            }
            return (rows, total);
        }
    }

    /// <summary>脱敏：把 query string 里口令/令牌类参数替换为 ***</summary>
    public static string MaskParams(string? query)
    {
        if (string.IsNullOrEmpty(query)) return "";
        var result = new StringBuilder();
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            var key = eq < 0 ? part : part[..eq];
            // 用完整键名或明确的后缀匹配，避免 "keyword" 被 "key" 子串误伤
            var sensitive = key.Equals("password", StringComparison.OrdinalIgnoreCase)
                         || key.Equals("token", StringComparison.OrdinalIgnoreCase)
                         || key.Equals("secret", StringComparison.OrdinalIgnoreCase)
                         || key.Equals("key", StringComparison.OrdinalIgnoreCase)
                         || key.Equals("apikey", StringComparison.OrdinalIgnoreCase)
                         || key.Equals("api_key", StringComparison.OrdinalIgnoreCase)
                         || key.Equals("authorization", StringComparison.OrdinalIgnoreCase)
                         || key.EndsWith("_password", StringComparison.OrdinalIgnoreCase)
                         || key.EndsWith("_token", StringComparison.OrdinalIgnoreCase)
                         || key.EndsWith("_secret", StringComparison.OrdinalIgnoreCase);
            if (result.Length > 0) result.Append('&');
            result.Append(key).Append('=').Append(sensitive ? "***" : (eq < 0 ? "" : part[(eq + 1)..]));
        }
        return result.ToString();
    }

    /// <summary>从 /gw/{system}/... 提取子系统名。</summary>
    public static string ExtractSystem(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "unknown";
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 2 && segments[0].Equals("gw", StringComparison.OrdinalIgnoreCase)
            ? segments[1]
            : "self";
    }

    public void Dispose()
    {
        _connection.Dispose();
    }
}
