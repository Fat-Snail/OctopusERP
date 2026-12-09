using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// 内存版 Keycloak Admin REST（测试专用，有状态）。
///
/// 覆盖 UMC 同步实际会打的端点：token、users（查/建/改/删/重置密码）、
/// groups（顶层树 / children / 建 / 删）、用户组成员关系（查/加/移）。
///
/// 刻意模拟 **Keycloak 26** 的形态：<c>GET /groups</c> 只给 <c>subGroupCount</c>、
/// 不内联 <c>subGroups</c>，调用方必须二次拉 <c>GET /groups/{id}/children</c>
/// 才能解析多级组路径 —— 这正是历史上「EnsureGroup 反复 409 最终返回 null」的根因，
/// 用假数据把它测出来才有意义。
/// </summary>
internal sealed class FakeKeycloakAdmin : HttpMessageHandler
{
    private readonly Dictionary<string, string> _idByPath = new(StringComparer.Ordinal);
    private int _seq;

    /// <summary>已存在的 Keycloak 用户：username → kc id</summary>
    public Dictionary<string, string> Users { get; } = new(StringComparer.Ordinal);
    /// <summary>成员关系：kc 用户 id → 组路径</summary>
    public HashSet<(string UserId, string GroupPath)> Memberships { get; } = new();
    /// <summary>请求流水，形如 <c>PUT /admin/realms/octopus/users/u1/groups/g2</c></summary>
    public List<string> Log { get; } = new();
    public int GroupCreateCalls;
    public int UserCreateCalls;
    public int PasswordResetCalls;

    public FakeKeycloakAdmin(bool withRootGroups = true)
    {
        if (withRootGroups) { Add("/tenants"); Add("/depts"); }
    }

    public IReadOnlyCollection<string> Paths => _idByPath.Keys.ToList();
    public string Add(string path) =>
        _idByPath.TryGetValue(path, out var hit) ? hit : (_idByPath[path] = "g-" + ++_seq);

    public bool HasPath(string path) => _idByPath.ContainsKey(path);
    public bool IsMember(string kcUserId, string groupPath) => Memberships.Contains((kcUserId, groupPath));
    public bool AnyRequestContaining(string fragment) => Log.Any(l => l.Contains(fragment));

    private string? PathOf(string id) => _idByPath.FirstOrDefault(kv => kv.Value == id).Key;

    private List<object> Children(string? parentPath) => _idByPath.Keys
        .Where(k => parentPath is null
            ? k.Count(c => c == '/') == 1
            : k.StartsWith(parentPath + "/") && !k[(parentPath.Length + 1)..].Contains('/'))
        .Select(Node)
        .ToList();

    private object Node(string path) => new
    {
        id = _idByPath[path],
        name = path.Split('/')[^1],
        path,
        subGroupCount = Children(path).Count,
        subGroups = Array.Empty<object>(),   // KC26：不内联，逼调用方拉 children
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var m = req.Method.Method;
        var uri = req.RequestUri!;
        var p = uri.AbsolutePath;
        Log.Add($"{m} {p}");

        if (p.EndsWith("/protocol/openid-connect/token"))
            return Json(HttpStatusCode.OK, new { access_token = "fake-jwt", expires_in = 300 });

        // ── 用户组成员关系 ────────────────────────────────
        var membership = Regex.Match(p, @"/users/([^/]+)/groups/([^/]+)$");
        if (membership.Success)
        {
            var uid = membership.Groups[1].Value;
            var gpath = PathOf(membership.Groups[2].Value);
            if (gpath is null) return Status(HttpStatusCode.NotFound);
            if (m == "PUT") Memberships.Add((uid, gpath));
            else if (m == "DELETE") Memberships.Remove((uid, gpath));
            return Status(HttpStatusCode.NoContent);
        }

        // ⚠️ 必须早于「顶层组树」判定：两者 AbsolutePath 都以 /groups 结尾，
        // 顺序写反会把整棵顶层树当成「用户当前所在组」，reconcile 结果全错。
        var userGroups = Regex.Match(p, @"/users/([^/]+)/groups$");
        if (m == "GET" && userGroups.Success)
            return Json(HttpStatusCode.OK, Memberships
                .Where(x => x.UserId == userGroups.Groups[1].Value && _idByPath.ContainsKey(x.GroupPath))
                .Select(x => Node(x.GroupPath)).ToList());

        // ── 用户 ──────────────────────────────────────────
        if (m == "GET" && p.EndsWith("/users"))
        {
            var name = Regex.Match(uri.Query, @"username=([^&]+)").Groups[1].Value;
            return Json(HttpStatusCode.OK, Users.TryGetValue(name, out var id)
                ? new[] { new { id } } : Array.Empty<object>());
        }

        if (m == "POST" && p.EndsWith("/users"))
        {
            UserCreateCalls++;
            var created = (await ReadStringAsync(req, "username", ct)) ?? "unnamed";
            var newId = "u-" + ++_seq;
            Users[created] = newId;
            var resp = Status(HttpStatusCode.Created);
            resp.Headers.Location = new Uri($"http://fake-kc{p}/{newId}");
            return resp;
        }

        if (p.EndsWith("/reset-password"))
        {
            PasswordResetCalls++;
            return Status(HttpStatusCode.NoContent);
        }

        if (m == HttpMethod.Put.Method && Regex.IsMatch(p, @"/users/[^/]+$"))
            return Status(HttpStatusCode.NoContent);

        if (m == "DELETE" && Regex.IsMatch(p, @"/users/[^/]+$"))
        {
            var id = p.Split('/')[^1];
            foreach (var k in Users.Where(kv => kv.Value == id).Select(kv => kv.Key).ToList()) Users.Remove(k);
            Memberships.RemoveWhere(x => x.UserId == id);
            return Status(HttpStatusCode.NoContent);
        }

        // ── 组 ────────────────────────────────────────────
        var children = Regex.Match(p, @"/groups/([^/]+)/children$");
        if (children.Success)
        {
            var parent = PathOf(children.Groups[1].Value);
            if (m == "GET") return Json(HttpStatusCode.OK, Children(parent));
            if (m == "POST")
            {
                GroupCreateCalls++;
                var name = await ReadStringAsync(req, "name", ct);
                if (name is not null && parent is not null) Add($"{parent}/{name}");
                return Status(HttpStatusCode.Created);
            }
        }

        if (m == "GET" && p.EndsWith("/groups")) return Json(HttpStatusCode.OK, Children(null));

        if (m == "POST" && p.EndsWith("/groups"))
        {
            GroupCreateCalls++;
            var name = await ReadStringAsync(req, "name", ct);
            if (name is not null) Add("/" + name);
            return Status(HttpStatusCode.Created);
        }

        var oneGroup = Regex.Match(p, @"/groups/([^/]+)$");
        if (m == "DELETE" && oneGroup.Success)
        {
            var path = PathOf(oneGroup.Groups[1].Value);
            if (path is not null)
            {
                foreach (var k in _idByPath.Keys.Where(x => x == path || x.StartsWith(path + "/")).ToList())
                    _idByPath.Remove(k);
                Memberships.RemoveWhere(x => x.GroupPath == path || x.GroupPath.StartsWith(path + "/"));
            }
            return Status(HttpStatusCode.NoContent);
        }

        return Status(HttpStatusCode.OK);
    }

    private static async Task<string?> ReadStringAsync(HttpRequestMessage req, string prop, CancellationToken ct)
    {
        if (req.Content is null) return null;
        using var doc = JsonDocument.Parse(await req.Content.ReadAsStringAsync(ct));
        return doc.RootElement.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;
    }

    private static HttpResponseMessage Json(HttpStatusCode code, object body) =>
        new(code) { Content = JsonContent.Create(body) };

    private static HttpResponseMessage Status(HttpStatusCode code) => new(code);
}
