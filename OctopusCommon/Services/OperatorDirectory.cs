namespace OctopusCommon.Services;

/// <summary>
/// 带「创建人」审计字段的实体可实现本接口，从而复用统一的 UMC 操作人补全逻辑。
/// 三个展示字段建议标 [NotMapped]，只用于响应序列化，不落库。
/// </summary>
public interface IOperatorStamped
{
    long CreatedBy { get; }
    string? CreatedByName { get; set; }
    string? CreatedByDept { get; set; }
    string? CreatedByDisplay { get; set; }
}

public static class OperatorDirectoryExtensions
{
    /// <summary>
    /// 批量把 CreatedBy（UMC UserId）解析成「姓名（部门）」。
    ///
    /// - 一次 GetBatchAsync 取完本页所有操作人，避免 N+1；
    /// - UMC 不可达时保持 null，前端显示「未知用户」，不展示无意义的数字 ID；
    /// - 停用用户仍显示姓名，由调用方按业务决定是否加「已停用」标记。
    /// </summary>
    public static async Task FillOperatorsAsync<T>(
        this UmcUserService umc, IEnumerable<T> rows) where T : IOperatorStamped
    {
        var list = rows as IReadOnlyCollection<T> ?? rows.ToList();
        if (list.Count == 0) return;

        var ids = list.Select(x => x.CreatedBy).Where(x => x > 0).Distinct().ToList();
        if (ids.Count == 0) return;

        var users = await umc.GetBatchAsync(ids);
        if (users.Count == 0) return;

        var map = users.ToDictionary(x => x.UserId);
        foreach (var row in list)
        {
            if (!map.TryGetValue(row.CreatedBy, out var user)) continue;
            var name = string.IsNullOrWhiteSpace(user.NickName) ? user.UserName : user.NickName;
            row.CreatedByName = name;
            row.CreatedByDept = user.DeptName;
            row.CreatedByDisplay = string.IsNullOrWhiteSpace(user.DeptName)
                ? name
                : $"{name}（{user.DeptName}）";
        }
    }
}
