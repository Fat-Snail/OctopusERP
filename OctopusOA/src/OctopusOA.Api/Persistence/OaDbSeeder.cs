using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using OctopusCommon.Seeding;
using OctopusOA.Api.Workflow;

namespace OctopusOA.Api.Persistence;

public static class OaDbSeeder
{
    public static void Seed(OaDbContext db)
    {
        // P17 后新增 oa_approval_delegate 表，oa_workflow_node 新增 SkipCondition/CcUsersJson 列。
        // 旧 octopus_oa.db 下 EnsureCreated 不会增量补齐，此处自愈避免阻塞 Seed。
        EnsureSchemaUpToDate(db);

        if (!db.SyncUsers.Any())
        {
            SeedMainData(db);
        }
        // 服装行业审批模板：幂等(以 TemplateCode = "garment_production" 为 marker)
        try { SeedGarmentTemplates(db); }
        catch (Exception ex) { Console.WriteLine($"[OaDbSeeder] SeedGarmentTemplates 失败(已跳过): {ex.Message}"); }

        // 报价审批模板：CRM 报价超折扣/金额权限时提交到此模板（幂等）
        try { SeedQuoteApprovalTemplate(db); }
        catch (Exception ex) { Console.WriteLine($"[OaDbSeeder] SeedQuoteApprovalTemplate 失败(已跳过): {ex.Message}"); }

        try { SeedContractPaymentApprovalTemplates(db); }
        catch (Exception ex) { Console.WriteLine($"[OaDbSeeder] SeedContractPaymentApprovalTemplates 失败(已跳过): {ex.Message}"); }

        // 审批中心：采购订单审批流程定义（图引擎，幂等）
        try { SeedFlowDefinitions(db); }
        catch (Exception ex) { Console.WriteLine($"[OaDbSeeder] SeedFlowDefinitions 失败(已跳过): {ex.Message}"); }

        // 审批中心：示例审批数据（待办/已通过/已驳回，幂等）
        try { SeedFlowDemoData(db); }
        catch (Exception ex) { Console.WriteLine($"[OaDbSeeder] SeedFlowDemoData 失败(已跳过): {ex.Message}"); }

        // 易尤集团/易潮玩 OA 案例（YE-34/35 角色与业务联动，幂等，不碰既有章鱼科技数据）
        try { SeedYiYouOaCases(db); }
        catch (Exception ex) { Console.WriteLine($"[OaDbSeeder] SeedYiYouOaCases 失败(已跳过): {ex.Message}"); }
    }

    // ── Schema 自愈：补齐缺失的表与列 ─────────────────────────────
    private static void EnsureSchemaUpToDate(OaDbContext db)
    {
        if (!db.Database.IsRelational()) return;

        var conn = db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            // 1) 表级自愈：无条件重放 CREATE TABLE/INDEX IF NOT EXISTS，
            //    补齐任何缺失的表/索引（含 wf_* 等新增表），幂等安全
            {
                var creator = (IRelationalDatabaseCreator)db.GetService<IDatabaseCreator>();
                var script = creator.GenerateCreateScript();
                foreach (var raw in script.Split(';'))
                {
                    var stmt = raw.Trim();
                    if (stmt.Length == 0) continue;
                    if (!stmt.StartsWith("CREATE TABLE", StringComparison.OrdinalIgnoreCase) &&
                        !stmt.StartsWith("CREATE INDEX", StringComparison.OrdinalIgnoreCase) &&
                        !stmt.StartsWith("CREATE UNIQUE INDEX", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var safe = stmt
                        .Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase)
                        .Replace("CREATE UNIQUE INDEX ", "CREATE UNIQUE INDEX IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase)
                        .Replace("CREATE INDEX ", "CREATE INDEX IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase);
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = safe;
                    try { cmd.ExecuteNonQuery(); }
                    catch (Exception ex) { Console.WriteLine($"[OaDbSeeder] 自愈建表跳过: {ex.Message}"); }
                }
            }

            // 2) 列级自愈：枚举 EF Core 模型，对比每张表的实际列与模型预期列，
            //    缺则 ALTER TABLE ADD COLUMN（按列的 SQL 类型推断 + 主键自增列跳过）
            foreach (var et in db.Model.GetEntityTypes())
            {
                var table = et.GetTableName();
                if (string.IsNullOrEmpty(table)) continue;
                if (!TableExists(conn, table)) continue;

                var existingCols = ReadColumns(conn, table);
                var storeId = StoreObjectIdentifier.Table(table, et.GetSchema());
                foreach (var prop in et.GetProperties())
                {
                    var col = prop.GetColumnName(storeId);
                    if (string.IsNullOrEmpty(col)) continue;
                    if (existingCols.Contains(col)) continue;
                    if (prop.IsPrimaryKey()) continue; // 主键不能用 ALTER TABLE ADD

                    var sqlType = prop.GetColumnType() ?? InferSqliteType(prop.ClrType);
                    var nullable = prop.IsNullable ? "NULL" : "NOT NULL DEFAULT " + DefaultValueLiteral(prop.ClrType);
                    var def = $"{sqlType} {nullable}";
                    try
                    {
                        using var cmd = conn.CreateCommand();
                        cmd.CommandText = $"ALTER TABLE \"{table}\" ADD COLUMN \"{col}\" {def}";
                        cmd.ExecuteNonQuery();
                        Console.WriteLine($"[OaDbSeeder] 列级自愈: {table}.{col} 已补齐 ({def})");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[OaDbSeeder] ALTER TABLE 失败 {table}.{col}: {ex.Message}");
                    }
                }
            }
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }
    }

    private static bool TableExists(System.Data.Common.DbConnection conn, string tableName)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name=@n LIMIT 1";
        var p = cmd.CreateParameter();
        p.ParameterName = "@n";
        p.Value = tableName;
        cmd.Parameters.Add(p);
        return cmd.ExecuteScalar() != null;
    }

    private static HashSet<string> ReadColumns(System.Data.Common.DbConnection conn, string tableName)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info(\"{tableName}\")";
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) set.Add(reader.GetString(1));
        return set;
    }

    private static string InferSqliteType(Type clr)
    {
        var t = Nullable.GetUnderlyingType(clr) ?? clr;
        if (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte) || t == typeof(bool))
            return "INTEGER";
        if (t == typeof(double) || t == typeof(float)) return "REAL";
        if (t == typeof(decimal)) return "decimal(18,4)";
        if (t == typeof(byte[])) return "BLOB";
        return "TEXT";
    }

    private static string DefaultValueLiteral(Type clr)
    {
        var t = Nullable.GetUnderlyingType(clr) ?? clr;
        if (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte) || t == typeof(bool))
            return "0";
        if (t == typeof(double) || t == typeof(float) || t == typeof(decimal)) return "0";
        if (t == typeof(DateTime)) return "'1970-01-01 00:00:00'";
        return "''";
    }

    private static void SeedMainData(OaDbContext db)
    {
        var now = DateTime.UtcNow;

        // ── 同步用户 ──
        db.SyncUsers.AddRange(
            new SyncUser { Id = 1, UmcUserId = 1, UserName = "admin",    NickName = "超级管理员", Email = "admin@octopus.com",    Status = 1, OaRoles = new(){"oa_admin"}, LastSyncAt = now },
            new SyncUser { Id = 2, UmcUserId = 2, UserName = "zhangsan", NickName = "张三",       Email = "zhangsan@octopus.com", Status = 1, OaRoles = new(){"oa_user"},  LastSyncAt = now },
            new SyncUser { Id = 3, UmcUserId = 3, UserName = "lisi",     NickName = "李四",       Email = "lisi@octopus.com",     Status = 1, OaRoles = new(){"oa_user"},  LastSyncAt = now }
        );

        // ── 部门 ──
        db.OaDepts.AddRange(
            new OaDept { DeptId = 1,  ParentId = 0, DeptName = "章鱼科技有限公司", OrderNum = 0, Status = 1 },
            new OaDept { DeptId = 2,  ParentId = 1, DeptName = "总裁办",           OrderNum = 1, Status = 1 },
            new OaDept { DeptId = 3,  ParentId = 1, DeptName = "技术部",           OrderNum = 2, Status = 1 },
            new OaDept { DeptId = 4,  ParentId = 1, DeptName = "市场部",           OrderNum = 3, Status = 1 },
            new OaDept { DeptId = 5,  ParentId = 1, DeptName = "行政部",           OrderNum = 4, Status = 1 },
            new OaDept { DeptId = 6,  ParentId = 3, DeptName = "前端组",           OrderNum = 1, Status = 1 },
            new OaDept { DeptId = 7,  ParentId = 3, DeptName = "后端组",           OrderNum = 2, Status = 1 },
            new OaDept { DeptId = 8,  ParentId = 3, DeptName = "测试组",           OrderNum = 3, Status = 1 },
            new OaDept { DeptId = 9,  ParentId = 0, DeptName = "海星科技有限公司", OrderNum = 1, Status = 1 },
            new OaDept { DeptId = 10, ParentId = 9, DeptName = "技术部",           OrderNum = 1, Status = 1 },
            new OaDept { DeptId = 11, ParentId = 9, DeptName = "市场部",           OrderNum = 2, Status = 1 }
        );

        db.OaUserDepts.AddRange(
            new OaUserDept { UmcUserId = 1, DeptId = 2,  PostId = 1, PostName = "董事长",   IsPrimary = true },
            new OaUserDept { UmcUserId = 2, DeptId = 3,  PostId = 3, PostName = "技术总监", IsPrimary = true },
            new OaUserDept { UmcUserId = 2, DeptId = 10, PostId = 4, PostName = "工程师",   IsPrimary = false },
            new OaUserDept { UmcUserId = 3, DeptId = 3,  PostId = 4, PostName = "工程师",   IsPrimary = true }
        );

        // ── 审批模板 ──
        db.Templates.AddRange(
            new WorkflowTemplate
            {
                TemplateId = 1, TemplateName = "请假审批", TemplateCode = "leave",
                Description = "员工请假申请流程", Icon = "Calendar", Status = 1,
                FormSchema = """{"fields":[{"key":"leaveType","label":"请假类型","type":"select","options":[{"label":"年假","value":"annual"},{"label":"事假","value":"personal"},{"label":"病假","value":"sick"}],"required":true},{"key":"startDate","label":"开始日期","type":"date","required":true},{"key":"endDate","label":"结束日期","type":"date","required":true},{"key":"days","label":"天数","type":"number","required":true},{"key":"reason","label":"事由","type":"textarea","required":true}]}""",
            },
            new WorkflowTemplate
            {
                TemplateId = 2, TemplateName = "报销审批", TemplateCode = "expense",
                Description = "费用报销申请流程", Icon = "Money", Status = 1,
                FormSchema = """{"fields":[{"key":"expenseType","label":"报销类型","type":"select","options":[{"label":"差旅费","value":"travel"},{"label":"办公用品","value":"office"},{"label":"招待费","value":"entertainment"}],"required":true},{"key":"amount","label":"金额(元)","type":"number","required":true},{"key":"description","label":"说明","type":"textarea","required":true}]}""",
            },
            new WorkflowTemplate
            {
                TemplateId = 3, TemplateName = "补卡审批", TemplateCode = "attendance_fix",
                Description = "忘记打卡后申请补卡", Icon = "Timer", Status = 1,
                FormSchema = """{"fields":[{"key":"fixDate","label":"补卡日期","type":"date","required":true},{"key":"fixType","label":"补卡类型","type":"select","options":[{"label":"上班打卡","value":"checkIn"},{"label":"下班打卡","value":"checkOut"}],"required":true},{"key":"fixTime","label":"补卡时间","type":"text","required":true},{"key":"reason","label":"原因","type":"textarea","required":true}]}""",
            }
        );

        db.Nodes.AddRange(
            new WorkflowNode { NodeId = 1, TemplateId = 1, NodeName = "直属主管审批", NodeOrder = 1, ApproverType = "dept_leader", SlaHours = 24 },
            new WorkflowNode { NodeId = 2, TemplateId = 1, NodeName = "HR 确认",      NodeOrder = 2, ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 48 },
            new WorkflowNode { NodeId = 3, TemplateId = 2, NodeName = "直属主管审批", NodeOrder = 1, ApproverType = "dept_leader", SlaHours = 24 },
            new WorkflowNode { NodeId = 4, TemplateId = 2, NodeName = "财务审核",     NodeOrder = 2, ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 48 },
            new WorkflowNode { NodeId = 5, TemplateId = 2, NodeName = "总经理审批",   NodeOrder = 3, ApproverType = "user", ApproverValue = "1", SlaHours = 72 },
            new WorkflowNode { NodeId = 6, TemplateId = 3, NodeName = "直属主管审批", NodeOrder = 1, ApproverType = "dept_leader", SlaHours = 8 },
            new WorkflowNode { NodeId = 7, TemplateId = 3, NodeName = "HR 确认",      NodeOrder = 2, ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 24 }
        );

        db.Approvals.AddRange(
            new Approval
            {
                ApprovalId = 1, TemplateId = 1, Title = "张三的请假申请",
                ApplicantId = 2, ApplicantName = "张三",
                CurrentNodeOrder = 1, Status = "pending",
                FormData = """{"leaveType":"annual","startDate":"2026-04-10","endDate":"2026-04-11","days":2,"reason":"家中有事需要处理"}""",
            },
            new Approval
            {
                ApprovalId = 2, TemplateId = 2, Title = "李四的报销申请",
                ApplicantId = 3, ApplicantName = "李四",
                CurrentNodeOrder = 3, Status = "approved",
                FormData = """{"expenseType":"travel","amount":3200,"description":"北京出差差旅费"}""",
            },
            new Approval
            {
                ApprovalId = 3, TemplateId = 2, Title = "张三的报销申请",
                ApplicantId = 2, ApplicantName = "张三",
                CurrentNodeOrder = 1, Status = "rejected",
                FormData = """{"expenseType":"office","amount":150,"description":"办公用品采购"}""",
            }
        );

        db.ApprovalRecords.AddRange(
            new ApprovalRecord { RecordId = 1, ApprovalId = 2, NodeId = 3, NodeOrder = 1, ApproverId = 1, ApproverName = "超级管理员", Action = "approve", Comment = "同意",     ActionTime = now.AddDays(-3) },
            new ApprovalRecord { RecordId = 2, ApprovalId = 2, NodeId = 4, NodeOrder = 2, ApproverId = 1, ApproverName = "超级管理员", Action = "approve", Comment = "财务已核实", ActionTime = now.AddDays(-2) },
            new ApprovalRecord { RecordId = 3, ApprovalId = 2, NodeId = 5, NodeOrder = 3, ApproverId = 1, ApproverName = "超级管理员", Action = "approve", Comment = "批准报销",   ActionTime = now.AddDays(-1) },
            new ApprovalRecord { RecordId = 4, ApprovalId = 3, NodeId = 3, NodeOrder = 1, ApproverId = 1, ApproverName = "超级管理员", Action = "reject",  Comment = "金额过低，无需走报销流程", ActionTime = now.AddDays(-1) }
        );

        // ── 职员档案 ──
        db.Employees.AddRange(
            new Employee
            {
                EmployeeId = 1, Status = "temp", Name = "王小明", Gender = "male", Phone = "13600000001",
                BirthDate = "1998-05-15", Email = "wangxm@example.invalid", ApplyPosition = "前端工程师",
                ApplyDeptId = 3, ApplyDeptName = "技术部", Education = "本科", GraduateSchool = "华南理工大学", Major = "软件工程",
                WorkYears = 3, HrRemark = "面试表现良好，技术基础扎实",
                H5Token = "h5_token_001", CreatedBy = 1,
            },
            new Employee
            {
                EmployeeId = 2, Status = "pending", Name = "李小红", Gender = "female", Phone = "13600000002",
                BirthDate = "1996-08-22", Email = "lixh@example.invalid", ApplyPosition = "产品经理",
                ApplyDeptId = 3, ApplyDeptName = "技术部", Education = "硕士", GraduateSchool = "中山大学", Major = "计算机科学",
                WorkYears = 5,
                // ⚠️ 证件号一律用「校验位不成立」的占位值：
                // 校验位合法的号码可能与真实居民身份证重合（原种子值就是校验位正确的
                // 广州天河区号码，等同于泄露真人证件号）。
                // 下面这个值的校验位应为 9 实际给 0 —— 永远不可能是真实证件。
                Photo = "/uploads/photo_lixh.jpg", IdCardNo = "440106199608220000",
                PoliticalStatus = "群众", MaritalStatus = "未婚", NativePlace = "广东广州",
                CurrentAddress = "广州市天河区示例路1号", BankName = "示例银行", BankAccount = "6222000000000000",
                H5Token = "h5_token_002", H5FilledAt = now.AddDays(-1), CreatedBy = 1,
            },
            new Employee
            {
                EmployeeId = 3, Status = "rejected", Name = "赵小强", Gender = "male", Phone = "13600000003",
                ApplyPosition = "测试工程师", ApplyDeptId = 3, ApplyDeptName = "技术部", Education = "大专",
                HrRemark = "学历不符合要求",
                H5Token = "h5_token_003", CreatedBy = 1,
            }
        );

        db.EmployeeEducations.AddRange(
            new EmployeeEducation { Id = 1, EmployeeId = 2, School = "中山大学", Education = "硕士", Major = "计算机科学", StartDate = "2018-09", EndDate = "2021-06", Degree = "硕士", IsFullTime = true },
            new EmployeeEducation { Id = 2, EmployeeId = 2, School = "华南师范大学", Education = "本科", Major = "信息管理", StartDate = "2014-09", EndDate = "2018-06", Degree = "学士", IsFullTime = true }
        );
        db.EmployeeWorkHistories.AddRange(
            new EmployeeWorkHistory { Id = 1, EmployeeId = 2, Company = "腾讯科技", Position = "产品经理", StartDate = "2021-07", EndDate = "2025-12", LeaveReason = "寻求新机会" },
            new EmployeeWorkHistory { Id = 2, EmployeeId = 2, Company = "网易科技", Position = "产品助理", StartDate = "2020-06", EndDate = "2021-06", LeaveReason = "实习结束" }
        );
        db.EmployeeFamilies.AddRange(
            new EmployeeFamily { Id = 1, EmployeeId = 2, Name = "家属甲", Relation = "父亲", Workplace = "示例单位", Phone = "13800001111" },
            new EmployeeFamily { Id = 2, EmployeeId = 2, Name = "家属乙", Relation = "母亲", Workplace = "退休", Phone = "13800002222" }
        );
        db.EmployeeEmergencyContacts.AddRange(
            new EmployeeEmergencyContact { Id = 1, EmployeeId = 2, Name = "家属甲", Relation = "父亲", Phone = "13800001111" }
        );

        // ── 公告 ──
        db.OaNotices.AddRange(
            new OaNotice { NoticeId = 1, Title = "2026年五一劳动节放假通知", NoticeType = "2", Priority = 8,
                Content = "根据国家法定假日规定，公司五一假期为 5月1日至5月5日（共5天），请各位同事提前安排好工作和出行计划。",
                Publisher = "admin", PublishTime = now.AddDays(-3), Source = "umc", Status = 1 },
            new OaNotice { NoticeId = 2, Title = "【紧急】系统维护通知", NoticeType = "3", Priority = 10,
                Content = "OA 系统将于本周六凌晨 2:00-4:00 进行维护升级，期间服务不可用，请合理安排工作。",
                Publisher = "admin", PublishTime = now.AddDays(-1), Source = "umc", Status = 1 },
            new OaNotice { NoticeId = 3, Title = "新员工欢迎 — 欢迎李小红加入", NoticeType = "1", Priority = 3,
                Content = "热烈欢迎李小红入职技术部担任产品经理。请各位同事多多关照新同事。",
                Publisher = "admin", PublishTime = now.AddDays(-5), Source = "umc", Status = 1 },
            new OaNotice { NoticeId = 4, Title = "第二季度 OKR 制定启动", NoticeType = "1", Priority = 5,
                Content = "Q2 OKR 制定工作启动，请各部门负责人于本月底前完成部门目标制定，并汇报给总经理。",
                Publisher = "admin", PublishTime = now.AddDays(-7), Source = "umc", Status = 1 }
        );

        db.OaNoticeReads.Add(new OaNoticeRead { Id = 1, NoticeId = 3, UmcUserId = 1, ReadAt = now.AddDays(-4) });

        // ── 考勤班次 ──
        db.AttendanceRules.AddRange(
            new OaAttendanceRule { Id = 1, Code = "standard", Name = "标准班", WorkStartTime = "09:00", WorkEndTime = "18:00", LateThresholdMin = 15, EarlyLeaveThresholdMin = 30, IsDefault = true,  Status = 1 },
            new OaAttendanceRule { Id = 2, Code = "early",    Name = "早班",   WorkStartTime = "07:00", WorkEndTime = "16:00", LateThresholdMin = 10, EarlyLeaveThresholdMin = 20, IsDefault = false, Status = 1 },
            new OaAttendanceRule { Id = 3, Code = "late",     Name = "晚班",   WorkStartTime = "14:00", WorkEndTime = "23:00", LateThresholdMin = 10, EarlyLeaveThresholdMin = 20, IsDefault = false, Status = 1 },
            new OaAttendanceRule { Id = 4, Code = "flex",     Name = "弹性班", WorkStartTime = "11:00", WorkEndTime = "20:00", LateThresholdMin = 30, EarlyLeaveThresholdMin = 30, IsDefault = false, Status = 1 }
        );

        db.UserShifts.AddRange(
            new OaUserShift { UmcUserId = 1, ShiftId = 1 },
            new OaUserShift { UmcUserId = 2, ShiftId = 4 },
            new OaUserShift { UmcUserId = 3, ShiftId = 1 }
        );

        // 近一周工作日的考勤
        db.Attendances.AddRange(InitAttendances());

        // ── 会议室 ──
        db.MeetingRooms.AddRange(
            new OaMeetingRoom { Id = 1, Name = "星光厅", Capacity = 20, Location = "A 楼 8F", Equipment = """["投影","视频会议","白板"]""", Description = "大型会议室，适合团队会议/客户接待", Status = 1 },
            new OaMeetingRoom { Id = 2, Name = "月光厅", Capacity = 8,  Location = "A 楼 5F", Equipment = """["投影","白板"]""",           Description = "中型会议室，适合 5-8 人讨论",      Status = 1 },
            new OaMeetingRoom { Id = 3, Name = "蓝天小屋", Capacity = 4, Location = "B 楼 3F", Equipment = """["电视","白板"]""",           Description = "小型讨论室，适合 2-4 人一对一",   Status = 1 }
        );

        db.MeetingBookings.AddRange(InitBookings());

        db.SaveChanges();
    }

    // 服装行业：投产/加单/面料采购 三个审批模板（幂等）
    /// <summary>CRM 报价审批模板（TemplateId=53），节点：业务负责人 → 管理员。</summary>
    private static void SeedQuoteApprovalTemplate(OaDbContext db)
    {
        if (db.Templates.Any(t => t.TemplateCode == "quote_approval")) return;
        db.Templates.Add(new WorkflowTemplate
        {
            TemplateId = 53, TemplateName = "报价审批", TemplateCode = "quote_approval",
            Description = "CRM 报价超出折扣权限/金额红线时触发：业务负责人 → 管理员",
            Icon = "FileText", Status = 1,
            FormSchema = """{"fields":[{"key":"quoteId","label":"报价ID","type":"number","required":true},{"key":"matchedRules","label":"命中规则","type":"text"},{"key":"approverRole","label":"建议审批角色","type":"text"}]}""",
        });
        db.Nodes.AddRange(
            new WorkflowNode { NodeId = 530, TemplateId = 53, NodeName = "业务负责人审批", NodeOrder = 1, ApproverType = "role", ApproverValue = "manager", SlaHours = 24 },
            new WorkflowNode { NodeId = 531, TemplateId = 53, NodeName = "管理员审批", NodeOrder = 2, ApproverType = "role", ApproverValue = "admin", SlaHours = 24 });
        db.SaveChanges();
        Console.WriteLine("[OaDbSeeder] 报价审批模板已补齐 (TemplateId=53)");
    }

    /// <summary>CRM 合同、回款审批模板（54/55）；与报价模板一致，使用模板化审批中心而非 Flow 定义。</summary>
    private static void SeedContractPaymentApprovalTemplates(OaDbContext db)
    {
        if (!db.Templates.Any(t => t.TemplateCode == "contract_approval"))
        {
            db.Templates.Add(new WorkflowTemplate
            {
                TemplateId = 54, TemplateName = "合同审批", TemplateCode = "contract_approval",
                Description = "CRM 合同提交审批：业务负责人 → 管理员",
                Icon = "FileCheck", Status = 1,
                FormSchema = """{"fields":[{"key":"contractId","label":"合同ID","type":"number","required":true},{"key":"contractCode","label":"合同编号","type":"text"},{"key":"totalAmount","label":"合同金额","type":"number","required":true},{"key":"currency","label":"币种","type":"text"}]}""",
            });
            db.Nodes.AddRange(
                new WorkflowNode { NodeId = 540, TemplateId = 54, NodeName = "业务负责人审批", NodeOrder = 1, ApproverType = "role", ApproverValue = "manager", SlaHours = 24 },
                new WorkflowNode { NodeId = 541, TemplateId = 54, NodeName = "管理员审批", NodeOrder = 2, ApproverType = "role", ApproverValue = "admin", SlaHours = 24 });
        }

        if (!db.Templates.Any(t => t.TemplateCode == "payment_approval"))
        {
            db.Templates.Add(new WorkflowTemplate
            {
                TemplateId = 55, TemplateName = "回款审批", TemplateCode = "payment_approval",
                Description = "CRM 大额回款（≥10 万元）提交审批：财务负责人 → 管理员",
                Icon = "Receipt", Status = 1,
                FormSchema = """{"fields":[{"key":"paymentId","label":"回款ID","type":"number","required":true},{"key":"contractId","label":"合同ID","type":"number","required":true},{"key":"amount","label":"回款金额","type":"number","required":true},{"key":"paymentMethod","label":"收款方式","type":"text"}]}""",
            });
            db.Nodes.AddRange(
                new WorkflowNode { NodeId = 550, TemplateId = 55, NodeName = "财务负责人审批", NodeOrder = 1, ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 24 },
                new WorkflowNode { NodeId = 551, TemplateId = 55, NodeName = "管理员审批", NodeOrder = 2, ApproverType = "role", ApproverValue = "admin", SlaHours = 24 });
        }

        db.SaveChanges();
    }

    private static void SeedGarmentTemplates(OaDbContext db)
    {
        if (db.Templates.Any(t => t.TemplateCode == "garment_production")) return;

        // 用大 ID 段(50+)避免与主种子冲突
        db.Templates.AddRange(
            new WorkflowTemplate
            {
                TemplateId = 50, TemplateName = "服装款式投产审批", TemplateCode = "garment_production",
                Description = "排程发布前的款式投产审批：设计→技术→生产 三级", Icon = "Box", Status = 1,
                FormSchema = """{"fields":[{"key":"customerName","label":"客户","type":"text","required":true},{"key":"orderNo","label":"客户款号","type":"text","required":true},{"key":"styleCode","label":"款式编码","type":"text","required":true},{"key":"plannedQty","label":"计划数量","type":"number","required":true},{"key":"dueDate","label":"货期","type":"date","required":true},{"key":"team","label":"指派组别","type":"text","required":true}]}""",
            },
            new WorkflowTemplate
            {
                TemplateId = 51, TemplateName = "服装加单审批", TemplateCode = "garment_additional",
                Description = "客户返单/补单：业务→生管→车间", Icon = "Plus", Status = 1,
                FormSchema = """{"fields":[{"key":"originalOrderNo","label":"原款号","type":"text","required":true},{"key":"additionalQty","label":"加单数量","type":"number","required":true},{"key":"reason","label":"加单原因","type":"textarea","required":true}]}""",
            },
            new WorkflowTemplate
            {
                TemplateId = 52, TemplateName = "服装面料采购审批", TemplateCode = "garment_fabric_purchase",
                Description = "面料采购单审批", Icon = "Truck", Status = 1,
                FormSchema = """{"fields":[{"key":"fabricCode","label":"面料编号","type":"text","required":true},{"key":"colorCode","label":"色号","type":"text"},{"key":"qty","label":"采购数量","type":"number","required":true},{"key":"supplier","label":"供应商","type":"text","required":true},{"key":"expectedDate","label":"期望到货日","type":"date","required":true}]}""",
            }
        );

        db.Nodes.AddRange(
            // 投产审批 三级
            new WorkflowNode { NodeId = 50, TemplateId = 50, NodeName = "设计确认", NodeOrder = 1, ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 24 },
            new WorkflowNode { NodeId = 51, TemplateId = 50, NodeName = "技术评估", NodeOrder = 2, ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 24 },
            new WorkflowNode { NodeId = 52, TemplateId = 50, NodeName = "生产确认", NodeOrder = 3, ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 48 },
            // 加单审批 三级
            new WorkflowNode { NodeId = 53, TemplateId = 51, NodeName = "业务确认", NodeOrder = 1, ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 24 },
            new WorkflowNode { NodeId = 54, TemplateId = 51, NodeName = "生管确认", NodeOrder = 2, ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 24 },
            new WorkflowNode { NodeId = 55, TemplateId = 51, NodeName = "车间接单", NodeOrder = 3, ApproverType = "dept_leader", SlaHours = 12 },
            // 面料采购审批 二级
            new WorkflowNode { NodeId = 56, TemplateId = 52, NodeName = "采购主管", NodeOrder = 1, ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 24 },
            new WorkflowNode { NodeId = 57, TemplateId = 52, NodeName = "财务审批", NodeOrder = 2, ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 48 }
        );

        db.SaveChanges();
    }

    // 审批中心：通用流程定义（图引擎，幂等）
    private static void SeedFlowDefinitions(OaDbContext db)
    {
        string SchemaOf(string templateCode) =>
            db.Templates.FirstOrDefault(t => t.TemplateCode == templateCode)?.FormSchema ?? "{}";

        if (!db.FlowDefinitions.Any(d => d.Code == "leave"))
            AddFlowDefinition(db, "leave", "请假审批", "leave", "leave",
                Chain(
                    new FlowNode { Id = "start", Type = FlowNodeTypes.Start, Name = "开始" },
                    new FlowNode { Id = "n1", Type = FlowNodeTypes.Approval, Name = "直属主管审批",
                        Config = new FlowNodeConfig { ApproverType = "dept_leader", SlaHours = 24 } },
                    new FlowNode { Id = "n2", Type = FlowNodeTypes.Approval, Name = "HR 确认",
                        Config = new FlowNodeConfig { ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 48 } },
                    new FlowNode { Id = "end", Type = FlowNodeTypes.End, Name = "结束" }),
                SchemaOf("leave"));

        if (!db.FlowDefinitions.Any(d => d.Code == "expense"))
            AddFlowDefinition(db, "expense", "报销审批", "expense", "expense", ExpenseGraph(), SchemaOf("expense"));

        if (!db.FlowDefinitions.Any(d => d.Code == "attendance_fix"))
            AddFlowDefinition(db, "attendance_fix", "补卡审批", "attendance_fix", "attendance_fix",
                Chain(
                    new FlowNode { Id = "start", Type = FlowNodeTypes.Start, Name = "开始" },
                    new FlowNode { Id = "n1", Type = FlowNodeTypes.Approval, Name = "直属主管审批",
                        Config = new FlowNodeConfig { ApproverType = "dept_leader", SlaHours = 8 } },
                    new FlowNode { Id = "n2", Type = FlowNodeTypes.Approval, Name = "HR 确认",
                        Config = new FlowNodeConfig { ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 24 } },
                    new FlowNode { Id = "end", Type = FlowNodeTypes.End, Name = "结束" }),
                SchemaOf("attendance_fix"));

        if (!db.FlowDefinitions.Any(d => d.Code == "purchase_order"))
            AddFlowDefinition(db, "purchase_order", "采购订单审批", "purchase", "purchase_order", PurchaseGraph(),
                """{"fields":[{"key":"supplierName","label":"供应商","type":"text","required":true},{"key":"productName","label":"商品名称","type":"text","required":true},{"key":"productPicker","label":"商品选择（自定义组件）","type":"text","componentId":"demo:product-picker"},{"key":"plmProductId","label":"PLM商品ID","type":"number"},{"key":"spec","label":"规格","type":"text"},{"key":"unit","label":"单位","type":"text"},{"key":"quantity","label":"数量","type":"number","required":true},{"key":"amount","label":"金额(元)","type":"number","required":true},{"key":"reason","label":"采购说明","type":"textarea"}],"extensions":[{"type":"iframe","slot":"after_form","title":"采购单明细（来自 MES）","url":"/subsystem-demo.html","height":220}]}""");
    }

    private static void AddFlowDefinition(OaDbContext db, string code, string name, string category, string businessKey, FlowGraph graph, string formSchema)
    {
        db.FlowDefinitions.Add(new FlowDefinition
        {
            Code = code,
            Name = name,
            Category = category,
            BusinessKey = businessKey,
            Version = 1,
            Status = 1,
            GraphJson = graph.ToJson(),
            FormSchema = formSchema,
        });
        db.SaveChanges();
    }

    private static FlowGraph Chain(params FlowNode[] nodes)
    {
        var graph = new FlowGraph();
        graph.Nodes.AddRange(nodes);
        for (int i = 0; i < nodes.Length - 1; i++)
            graph.Edges.Add(new FlowEdge { From = nodes[i].Id, To = nodes[i + 1].Id });
        return graph;
    }

    private static FlowGraph ExpenseGraph() => new()
    {
        Nodes =
        {
            new FlowNode { Id = "start", Type = FlowNodeTypes.Start, Name = "开始" },
            new FlowNode { Id = "n1", Type = FlowNodeTypes.Approval, Name = "直属主管审批",
                Config = new FlowNodeConfig { ApproverType = "dept_leader", SlaHours = 24 } },
            new FlowNode { Id = "n2", Type = FlowNodeTypes.Approval, Name = "财务审核",
                Config = new FlowNodeConfig { ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 48 } },
            new FlowNode { Id = "gw", Type = FlowNodeTypes.ExclusiveGateway, Name = "金额分支" },
            new FlowNode { Id = "n3", Type = FlowNodeTypes.Approval, Name = "总经理审批",
                Config = new FlowNodeConfig { ApproverType = "user", ApproverValue = "1", SlaHours = 72 } },
            new FlowNode { Id = "end", Type = FlowNodeTypes.End, Name = "结束" },
        },
        Edges =
        {
            new FlowEdge { From = "start", To = "n1" },
            new FlowEdge { From = "n1", To = "n2" },
            new FlowEdge { From = "n2", To = "gw" },
            new FlowEdge { From = "gw", To = "n3", Condition = "amount >= 100000" },
            new FlowEdge { From = "gw", To = "end" },
            new FlowEdge { From = "n3", To = "end" },
        },
    };

    private static FlowGraph PurchaseGraph() => new()
    {
        Nodes =
        {
            new FlowNode { Id = "start", Type = FlowNodeTypes.Start, Name = "开始" },
            new FlowNode { Id = "n1", Type = FlowNodeTypes.Approval, Name = "采购主管审批",
                Config = new FlowNodeConfig { ApproverType = "dept_leader", SlaHours = 24 } },
            new FlowNode { Id = "n2", Type = FlowNodeTypes.Approval, Name = "财务审核",
                Config = new FlowNodeConfig { ApproverType = "role", ApproverValue = "oa_admin", SlaHours = 48 } },
            new FlowNode { Id = "gw", Type = FlowNodeTypes.ExclusiveGateway, Name = "金额分支" },
            new FlowNode { Id = "n3", Type = FlowNodeTypes.Approval, Name = "总经理审批",
                Config = new FlowNodeConfig { ApproverType = "user", ApproverValue = "1", SlaHours = 72 } },
            new FlowNode { Id = "svc", Type = FlowNodeTypes.ServiceTask, Name = "创建WMS入库单",
                Config = new FlowNodeConfig { ServiceKind = "create_wms_inbound" } },
            new FlowNode { Id = "end", Type = FlowNodeTypes.End, Name = "结束" },
        },
        Edges =
        {
            new FlowEdge { From = "start", To = "n1" },
            new FlowEdge { From = "n1", To = "n2" },
            new FlowEdge { From = "n2", To = "gw" },
            new FlowEdge { From = "gw", To = "n3", Condition = "amount >= 100000" },
            new FlowEdge { From = "gw", To = "svc" },
            new FlowEdge { From = "n3", To = "svc" },
            new FlowEdge { From = "svc", To = "end" },
        },
    };

    // 审批中心：示例审批数据（待办/已通过/已驳回，幂等）
    private static void SeedFlowDemoData(OaDbContext db)
    {
        if (db.FlowInstances.Any()) return;

        long DefId(string code) => db.FlowDefinitions.First(d => d.Code == code).Id;
        var now = DateTime.UtcNow;

        FlowInstance AddInstance(string defCode, string title, long applicantId, string applicantName,
            string formData, string status, DateTime createTime, string? businessKey = null)
        {
            var inst = new FlowInstance
            {
                DefinitionId = DefId(defCode),
                DefinitionVersion = 1,
                BusinessKey = businessKey,
                Title = title,
                ApplicantId = applicantId,
                ApplicantName = applicantName,
                Status = status,
                FormData = formData,
                CreateTime = createTime,
                UpdateTime = createTime,
            };
            db.FlowInstances.Add(inst);
            db.SaveChanges();
            return inst;
        }

        // 1) 待办：张三请假（主管节点待审）
        var leave = AddInstance("leave", "张三的请假申请（示例）", 2, "张三",
            """{"leaveType":"annual","startDate":"2026-03-10","endDate":"2026-03-11","days":2,"reason":"家中有事"}""",
            "pending", now.AddDays(-1));
        var leaveExec = new FlowExecution { InstanceId = leave.Id, NodeId = "n1", Status = "active" };
        db.FlowExecutions.Add(leaveExec);
        db.SaveChanges();
        db.FlowTasks.Add(new FlowTask { InstanceId = leave.Id, NodeId = "n1", ExecutionId = leaveExec.Id, AssigneeId = 1, AssigneeName = "超级管理员", Status = "pending", CreateTime = now.AddDays(-1) });

        // 2) 待办：李四报销 5000（主管节点待审）
        var expense = AddInstance("expense", "李四的报销申请（示例）", 3, "李四",
            """{"expenseType":"travel","amount":5000,"description":"上海出差"}""",
            "pending", now.AddDays(-1));
        var expenseExec = new FlowExecution { InstanceId = expense.Id, NodeId = "n1", Status = "active" };
        db.FlowExecutions.Add(expenseExec);
        db.SaveChanges();
        db.FlowTasks.Add(new FlowTask { InstanceId = expense.Id, NodeId = "n1", ExecutionId = expenseExec.Id, AssigneeId = 1, AssigneeName = "超级管理员", Status = "pending", CreateTime = now.AddDays(-1) });

        // 3) 待办：张三补卡（主管节点待审）
        var fix = AddInstance("attendance_fix", "张三的补卡申请（示例）", 2, "张三",
            """{"fixDate":"2026-03-05","fixType":"checkIn","fixTime":"09:20","reason":"忘记打卡"}""",
            "pending", now.AddHours(-6));
        var fixExec = new FlowExecution { InstanceId = fix.Id, NodeId = "n1", Status = "active" };
        db.FlowExecutions.Add(fixExec);
        db.SaveChanges();
        db.FlowTasks.Add(new FlowTask { InstanceId = fix.Id, NodeId = "n1", ExecutionId = fixExec.Id, AssigneeId = 1, AssigneeName = "超级管理员", Status = "pending", CreateTime = now.AddHours(-6) });

        // 4) 待办：采购面料 8 万（采购主管节点待审）
        var purchase = AddInstance("purchase_order", "采购面料 8 万（示例）", 2, "张三",
            """{"supplierName":"供应商A","productName":"面料X","quantity":100,"amount":80000}""",
            "pending", now.AddHours(-3), "purchase_order:9001");
        var purchaseExec = new FlowExecution { InstanceId = purchase.Id, NodeId = "n1", Status = "active" };
        db.FlowExecutions.Add(purchaseExec);
        db.SaveChanges();
        db.FlowTasks.Add(new FlowTask { InstanceId = purchase.Id, NodeId = "n1", ExecutionId = purchaseExec.Id, AssigneeId = 1, AssigneeName = "超级管理员", Status = "pending", CreateTime = now.AddHours(-3) });

        // 5) 已通过：李四报销 3000（三节点）
        var approved = AddInstance("expense", "李四的报销申请-已通过（示例）", 3, "李四",
            """{"expenseType":"travel","amount":3000,"description":"北京出差"}""",
            "approved", now.AddDays(-3));
        db.FlowExecutions.Add(new FlowExecution { InstanceId = approved.Id, NodeId = "end", Status = "completed" });
        foreach (var (nodeId, nodeName) in new[] { ("n1", "直属主管审批"), ("n2", "财务审核"), ("n3", "总经理审批") })
        {
            db.FlowTasks.Add(new FlowTask
            {
                InstanceId = approved.Id, NodeId = nodeId, AssigneeId = 1, AssigneeName = "超级管理员",
                Status = "approved", Action = "approve", Comment = "同意", ActionTime = now.AddDays(-2),
            });
            db.FlowHistories.Add(new FlowHistory
            {
                InstanceId = approved.Id, NodeId = nodeId, NodeName = nodeName, Action = "approve",
                ActorId = 1, ActorName = "超级管理员", Comment = "同意", CreateTime = now.AddDays(-2),
            });
        }

        // 6) 已驳回：张三请假（主管驳回）
        var rejected = AddInstance("leave", "张三的请假申请-已驳回（示例）", 2, "张三",
            """{"leaveType":"personal","startDate":"2026-03-20","endDate":"2026-03-25","days":5,"reason":"事假"}""",
            "rejected", now.AddDays(-2));
        db.FlowExecutions.Add(new FlowExecution { InstanceId = rejected.Id, NodeId = "n1", Status = "cancelled" });
        db.FlowTasks.Add(new FlowTask
        {
            InstanceId = rejected.Id, NodeId = "n1", AssigneeId = 1, AssigneeName = "超级管理员",
            Status = "rejected", Action = "reject", Comment = "请假天数过多", ActionTime = now.AddDays(-1),
        });
        db.FlowHistories.Add(new FlowHistory
        {
            InstanceId = rejected.Id, NodeId = "n1", NodeName = "直属主管审批", Action = "reject",
            ActorId = 1, ActorName = "超级管理员", Comment = "请假天数过多", CreateTime = now.AddDays(-1),
        });

        db.SaveChanges();
    }

    private static List<OaAttendance> InitAttendances()
    {
        var list = new List<OaAttendance>();
        long id = 1;
        var today = DateTime.UtcNow.AddHours(8).Date;
        var date = today.AddDays(-7);
        while (date < today)
        {
            var dow = date.DayOfWeek;
            if (dow != DayOfWeek.Saturday && dow != DayOfWeek.Sunday)
            {
                var checkIn = date.AddHours(9).AddMinutes(2).AddHours(-8);
                var checkOut = date.AddHours(18).AddMinutes(15).AddHours(-8);
                list.Add(new OaAttendance
                {
                    Id = id++, UmcUserId = 2, Date = date.ToString("yyyy-MM-dd"),
                    CheckInTime = checkIn, CheckOutTime = checkOut,
                    CheckInStatus = "normal", CheckOutStatus = "normal",
                    WorkHours = 9.2,
                    CheckInIp = "192.168.1.10", CheckOutIp = "192.168.1.10",
                });
                var lisiLate = dow == DayOfWeek.Monday;
                list.Add(new OaAttendance
                {
                    Id = id++, UmcUserId = 3, Date = date.ToString("yyyy-MM-dd"),
                    CheckInTime = date.AddHours(lisiLate ? 9 : 8).AddMinutes(lisiLate ? 30 : 55).AddHours(-8),
                    CheckOutTime = date.AddHours(18).AddMinutes(5).AddHours(-8),
                    CheckInStatus = lisiLate ? "late" : "normal",
                    CheckOutStatus = "normal",
                    WorkHours = 9.2,
                    CheckInIp = "192.168.1.11", CheckOutIp = "192.168.1.11",
                });
            }
            date = date.AddDays(1);
        }
        return list;
    }

    private static List<OaMeetingBooking> InitBookings()
    {
        var now = DateTime.UtcNow;
        var todayBeijing = DateTime.UtcNow.AddHours(8).Date;
        var todayStart = todayBeijing.AddHours(14).AddHours(-8);
        var todayEnd = todayBeijing.AddHours(15).AddMinutes(30).AddHours(-8);
        var tmrStart = todayBeijing.AddDays(1).AddHours(10).AddHours(-8);
        var tmrEnd = todayBeijing.AddDays(1).AddHours(11).AddMinutes(30).AddHours(-8);

        return new List<OaMeetingBooking>
        {
            new()
            {
                Id = 1, RoomId = 1, Title = "Q2 产品规划会",
                UmcUserId = 1, UserName = "超级管理员",
                StartTime = todayStart, EndTime = todayEnd,
                Description = "讨论 Q2 产品路线图和 OKR",
                Attendees = "[1,2,3]", Status = "confirmed", CreateTime = now.AddDays(-1),
            },
            new()
            {
                Id = 2, RoomId = 2, Title = "技术方案评审",
                UmcUserId = 2, UserName = "张三",
                StartTime = tmrStart, EndTime = tmrEnd,
                Description = "评审审批流引擎的技术方案",
                Attendees = "[2,3]", Status = "confirmed", CreateTime = now.AddDays(-1),
            },
            new()
            {
                Id = 3, RoomId = 3, Title = "1v1 同步",
                UmcUserId = 3, UserName = "李四",
                StartTime = todayBeijing.AddDays(2).AddHours(15).AddHours(-8),
                EndTime = todayBeijing.AddDays(2).AddHours(16).AddHours(-8),
                Description = "周度 1v1",
                Attendees = "[3,1]", Status = "confirmed", CreateTime = now,
            },
        };
    }

    // ── 易尤集团 / 易潮玩 OA 案例（统一契约 DemoCompanyProfile，幂等）─────────
    /// <summary>
    /// 把 REQUIREMENTS_YIYOU_SIMULATION.md 的易尤案例人员与业务落到 OA：
    /// 组织树(500+)、510-513 与李四同步用户/岗位/员工档案、对应 YE-34/35 的审批/公告/考勤/会议。
    /// 与既有「章鱼科技/海星科技」数据隔离；不新增 wf_definition（保持既有 4 个流程定义不变），
    /// 不修改既有 NoticeId=1..4 与示例审批；所有写入按业务键判重。
    /// </summary>
    private static void SeedYiYouOaCases(OaDbContext db)
    {
        var now = DateTime.UtcNow;
        var adminId = DemoCompanyProfile.YiYouAdminUserId;
        var buyerId = DemoCompanyProfile.BuyerLiMeiUserId;
        var mcId = DemoCompanyProfile.McHuangJianweiUserId;
        var whId = DemoCompanyProfile.WarehouseCaiMingUserId;
        var liSiId = DemoCompanyProfile.SalesRepLiSiUserId;
        var supplyChain = DemoCompanyProfile.SupplyChainDeptId;

        // 1) 组织树：与 UMC DemoCompanyProfile.Departments 完全对齐
        foreach (var (id, parent, name, order) in DemoCompanyProfile.Departments)
        {
            if (db.OaDepts.Any(d => d.DeptId == id)) continue;
            db.OaDepts.Add(new OaDept
            {
                DeptId = id, ParentId = parent, DeptName = name,
                OrderNum = order, Status = 1, LastSyncAt = now,
            });
        }
        db.SaveChanges();

        // 2) 同步用户：按 UserName 判重。开发库可能残留测试账号误占 511/512/513 的 UmcUserId，
        //    先将其 UmcUserId 让位为负值（不改其业务数据），再落真正的易尤账号。
        void EnsureSyncUser(long uid, string userName, string nickName, string email, string phone, string oaRole)
        {
            var squatter = db.SyncUsers.FirstOrDefault(u => u.UmcUserId == uid && u.UserName != userName);
            if (squatter is not null) squatter.UmcUserId = -(1000 + squatter.Id);

            var user = db.SyncUsers.FirstOrDefault(u => u.UserName == userName);
            if (user is null)
            {
                user = new SyncUser
                {
                    UmcUserId = uid, UserName = userName, NickName = nickName,
                    Email = email, PhoneNumber = phone, Status = 1,
                    OaRoles = new() { oaRole }, LastSyncAt = now,
                };
                db.SyncUsers.Add(user);
            }
            else
            {
                user.UmcUserId = uid;
                user.NickName = nickName;
                user.Email = email;
                user.PhoneNumber = phone;
                user.Status = 1;
                if (!user.OaRoles.Contains(oaRole)) user.OaRoles.Add(oaRole);
                user.LastSyncAt = now;
            }
        }
        // 易尤管理员用专属角色 yiyi_oa_admin（全量权限），不复用 oa_admin：
        // 既有审批策略 RoleStrategy/DeptLeaderStrategy 按 oa_admin 找审批人，复用会污染既有流程。
        EnsureSyncUser(adminId, DemoCompanyProfile.YiYouAdminUserName, DemoCompanyProfile.YiYouAdminDisplayName,
            "yiyi_admin@octopus.com", "13800000510", "yiyi_oa_admin");
        EnsureSyncUser(buyerId, DemoCompanyProfile.BuyerLiMeiUserName, DemoCompanyProfile.BuyerLiMeiDisplayName,
            "limei@octopus.com", "13800000511", "yiyi_oa_user");
        EnsureSyncUser(mcId, DemoCompanyProfile.McHuangJianweiUserName, DemoCompanyProfile.McHuangJianweiDisplayName,
            "huangjianwei@octopus.com", "13800000512", "yiyi_oa_user");
        EnsureSyncUser(whId, DemoCompanyProfile.WarehouseCaiMingUserName, DemoCompanyProfile.WarehouseCaiMingDisplayName,
            "caiming@octopus.com", "13800000513", "yiyi_oa_user");
        // 李四(3) 已是既有同步用户，不重建，仅补易尤岗位归属
        db.SaveChanges();

        // 3) 岗位归属：(UmcUserId, DeptId) 主键判重；李四既有 DeptId=3 主关联不动，追加渠道经销部
        void EnsureUserDept(long uid, long deptId, string post, bool primary)
        {
            if (db.OaUserDepts.Any(x => x.UmcUserId == uid && x.DeptId == deptId)) return;
            db.OaUserDepts.Add(new OaUserDept
            {
                UmcUserId = uid, DeptId = deptId, PostName = post, IsPrimary = primary,
            });
        }
        EnsureUserDept(adminId, 500, "集团管理员", true);
        EnsureUserDept(buyerId, supplyChain, "采购员", true);
        EnsureUserDept(mcId, supplyChain, "物控 MC", true);
        EnsureUserDept(whId, supplyChain, "仓库主管", true);
        EnsureUserDept(liSiId, 507, "业务员", false);
        db.SaveChanges();

        // 4) 员工花名册（在职）：按 UmcUserId 判重
        void EnsureEmployee(long uid, string name, string phone, string email, string position, long deptId, string deptName)
        {
            if (db.Employees.Any(e => e.UmcUserId == uid)) return;
            db.Employees.Add(new Employee
            {
                Status = "active", Name = name, Phone = phone, Email = email,
                ApplyPosition = position, ApplyDeptId = deptId, ApplyDeptName = deptName,
                H5Token = $"yiyi_h5_{uid}", CreatedBy = adminId,
                CreateTime = now, UpdateTime = now, UmcUserId = uid,
            });
        }
        EnsureEmployee(adminId, DemoCompanyProfile.YiYouAdminDisplayName, "13800000510", "yiyi_admin@octopus.com", "集团管理员", 500, "易尤集团");
        EnsureEmployee(buyerId, DemoCompanyProfile.BuyerLiMeiDisplayName, "13800000511", "limei@octopus.com", "采购员", supplyChain, "供应链部");
        EnsureEmployee(mcId, DemoCompanyProfile.McHuangJianweiDisplayName, "13800000512", "huangjianwei@octopus.com", "物控 MC", supplyChain, "供应链部");
        EnsureEmployee(whId, DemoCompanyProfile.WarehouseCaiMingDisplayName, "13800000513", "caiming@octopus.com", "仓库主管", supplyChain, "供应链部");
        EnsureEmployee(liSiId, DemoCompanyProfile.SalesRepLiSiName, "13800000003", "lisi@octopus.com", "业务员", 507, "渠道经销部");
        db.SaveChanges();

        // 5) 考勤班次：仓库主管走早班(2)，其余标准班(1)
        foreach (var (uid, shiftId) in new[] { (adminId, 1L), (buyerId, 1L), (mcId, 1L), (whId, 2L) })
        {
            if (db.UserShifts.Any(s => s.UmcUserId == uid)) continue;
            db.UserShifts.Add(new OaUserShift { UmcUserId = uid, ShiftId = shiftId });
        }
        // 固定日期段案例考勤（2026-12-17 ~ 12-21 工作日），与 YE-34/35 时间线一致，严格幂等
        var caseDates = new[] { "2026-12-17", "2026-12-18", "2026-12-21" };
        foreach (var date in caseDates)
        {
            void EnsureAttendance(long uid, int checkInHour, int checkInMin, string inStatus, double hours)
            {
                if (db.Attendances.Any(a => a.UmcUserId == uid && a.Date == date)) return;
                var d = DateOnly.Parse(date).ToDateTime(TimeOnly.MinValue);
                db.Attendances.Add(new OaAttendance
                {
                    UmcUserId = uid, Date = date,
                    CheckInTime = d.AddHours(checkInHour).AddMinutes(checkInMin).AddHours(-8),
                    CheckOutTime = d.AddHours(checkInHour + hours).AddHours(-8),
                    CheckInStatus = inStatus, CheckOutStatus = "normal", WorkHours = hours,
                    CheckInIp = "10.20.30.41", CheckOutIp = "10.20.30.41",
                });
            }
            EnsureAttendance(adminId, 8, 50, "normal", 9.2);
            EnsureAttendance(buyerId, 8, 55, "normal", 9.2);
            EnsureAttendance(mcId, 9, 2, "normal", 9.2);
            EnsureAttendance(whId, 6, 55, "normal", 9.5); // 仓库主管早班，07:00 到岗核对 ASN
        }
        db.SaveChanges();

        // 6) OA 审批（旧审批中心，按 Title 判重）：对应 YE-34 采购定标 / YE-35 生产仓加班补卡
        void EnsureApproval(string title, long templateId, long applicantId, string applicantName,
            int currentNodeOrder, string status, string formData)
        {
            if (db.Approvals.Any(a => a.Title == title)) return;
            db.Approvals.Add(new Approval
            {
                TemplateId = templateId, Title = title,
                ApplicantId = applicantId, ApplicantName = applicantName,
                CurrentNodeOrder = currentNodeOrder, Status = status,
                FormData = formData, CreateTime = now.AddDays(-1), UpdateTime = now,
            });
        }
        EnsureApproval("李梅的采购审批 — 生肖系列盲盒三家比价定标（RFQ-20261220-001）",
            52, buyerId, DemoCompanyProfile.BuyerLiMeiDisplayName, 1, "pending",
            """{"supplier":"SUP-EY-007","quoteA":14.2,"quoteB":14.0,"quoteC":15.0,"firstBatchQty":5000,"annualQty":30000,"moldOwnership":"company","note":"B 厂模具费高需核实寿命；C 厂模具摊销低，返单量大长期成本可能反超"}""");
        EnsureApproval("蔡明的补卡审批 — 生产仓日终盘点加班漏打卡（CC-CM-001）",
            3, whId, DemoCompanyProfile.WarehouseCaiMingDisplayName, 1, "pending",
            """{"fixDate":"2026-12-21","fixType":"checkOut","fixTime":"19:35","reason":"日终 A 类循环盘点差异确认与调整单过账，离岗时漏打卡"}""");
        db.SaveChanges();

        // 7) 审批中心（图流程引擎，按 BusinessKey 判重；复用既有 4 个 wf_definition，不新增定义）
        void EnsureFlowInstance(string definitionCode, string businessKey, string title,
            long applicantId, string applicantName, string formData, string status, long assigneeId)
        {
            if (db.FlowInstances.Any(i => i.BusinessKey == businessKey)) return;
            var def = db.FlowDefinitions.FirstOrDefault(d => d.Code == definitionCode);
            if (def is null) return;
            var inst = new FlowInstance
            {
                DefinitionId = def.Id, DefinitionVersion = 1, BusinessKey = businessKey,
                Title = title, ApplicantId = applicantId, ApplicantName = applicantName,
                Status = status, FormData = formData, CreateTime = now.AddDays(-1), UpdateTime = now,
            };
            db.FlowInstances.Add(inst);
            db.SaveChanges();
            if (status == "pending")
            {
                var exec = new FlowExecution { InstanceId = inst.Id, NodeId = "n1", Status = "active" };
                db.FlowExecutions.Add(exec);
                db.SaveChanges();
                db.FlowTasks.Add(new FlowTask
                {
                    InstanceId = inst.Id, NodeId = "n1", ExecutionId = exec.Id,
                    AssigneeId = assigneeId, AssigneeName = DemoCompanyProfile.YiYouAdminDisplayName,
                    Status = "pending", CreateTime = now.AddDays(-1),
                });
            }
        }
        EnsureFlowInstance("purchase_order", "yiyi:rfq-20261220-001",
            "生肖系列盲盒首单 5000 套采购定标（YE-34）", buyerId, DemoCompanyProfile.BuyerLiMeiDisplayName,
            """{"supplierName":"汕头澄海玩具二厂","productName":"生肖系列盲盒公仔+包装套件","quantity":5000,"amount":70000,"rfqNo":"RFQ-20261220-001","moldOwnership":"company"}""",
            "pending", adminId);
        EnsureFlowInstance("expense", "yiyi:mold-amort-20261221",
            "黄建伟的模具摊销费用报销（YE-34）", mcId, DemoCompanyProfile.McHuangJianweiDisplayName,
            """{"expenseType":"office","amount":12000,"description":"生肖系列盲盒隐藏款模具摊销首期"}""",
            "pending", adminId);
        EnsureFlowInstance("attendance_fix", "yiyi:cc-cm-001",
            "蔡明的补卡申请 — 生产仓日终盘点（YE-35）", whId, DemoCompanyProfile.WarehouseCaiMingDisplayName,
            """{"fixDate":"2026-12-21","fixType":"checkOut","fixTime":"19:35","reason":"CC-CM-001 盘点差异确认与调整单过账"}""",
            "pending", adminId);
        db.SaveChanges();

        // 8) 公告（按 Title 判重；NoticeId 走自增，避开测试引用的 3/4）
        void EnsureNotice(string title, string content, string noticeType, int priority, string publisher)
        {
            if (db.OaNotices.Any(n => n.Title == title)) return;
            db.OaNotices.Add(new OaNotice
            {
                Title = title, Content = content, NoticeType = noticeType, Priority = priority,
                Publisher = publisher, PublishTime = now.AddDays(-1), Source = "yiyi", Status = 1,
            });
        }
        EnsureNotice("【易潮玩】生产仓五大环节作业规范上线（YE-35）",
            "仓库主管蔡明负责生产仓（WH-003 + 线边仓 WH-EY-LS）日常运作：收货上架须先扫库位码再扫物料码，差异拍照留证；齐套绿灯方可释放拣选波次，交接区扫投料单逐件确认、漏扫不放行；线边 min/max 触发 JIT 补料；退料超耗须车间说明原因，余料赋码入专属货位优先领用；ABC 循环盘点差异必选原因并当日过账闭环。生产仓看板 /production-board 可实时查看每一步。",
            "1", 8, DemoCompanyProfile.YiYouAdminDisplayName);
        EnsureNotice("【供应链】生肖系列盲盒询价定标结果通报（YE-34）",
            "采购李梅联合物控黄建伟完成三家工厂比价（A=14.2 / B=14.0 / C=15.0 元/套，含模具摊销）。模具归属公司，按首单 5000 套、年度返单 3 万套签署阶梯价；后续按交期里程碑跟催与三单匹配对账。",
            "1", 6, DemoCompanyProfile.BuyerLiMeiDisplayName);
        EnsureNotice("【仓储】生产仓超耗与连续盘点差异闭环要求",
            "WO-EY-002 退料 RT-CM-001 中 MAT-EY-004 超耗 −5.3 须车间补充原因方可闭环；MAT-EY-004 在 CC-CM-000 / CC-CM-001 连续两天盘点差异，请调取出入库与扫码日志定位，并当日完成调整单过账。",
            "3", 9, DemoCompanyProfile.WarehouseCaiMingDisplayName);
        db.SaveChanges();

        // 9) 易尤会议室与案例会议预订（按 Name / Title 判重）
        void EnsureMeetingRoom(string name, int capacity, string location, string equipment, string desc)
        {
            if (db.MeetingRooms.Any(r => r.Name == name)) return;
            db.MeetingRooms.Add(new OaMeetingRoom
            {
                Name = name, Capacity = capacity, Location = location,
                Equipment = equipment, Description = desc, Status = 1, CreateTime = now,
            });
        }
        EnsureMeetingRoom("易潮玩潮玩展厅", 20, "易潮玩 A 座 3F", """["投影","视频会议","样品展台"]""", "新品评审与供应商定标会议");
        EnsureMeetingRoom("供应链调度室", 10, "易潮玩 A 座 2F", """["电视","白板"]""", "生产计划、齐套与仓储异常协调");
        db.SaveChanges();

        void EnsureBooking(string title, string roomName, long uid, string userName, string desc, string attendees)
        {
            if (db.MeetingBookings.Any(b => b.Title == title)) return;
            var room = db.MeetingRooms.FirstOrDefault(r => r.Name == roomName);
            if (room is null) return;
            var start = now.AddDays(1).AddHours(2); // 北京时间次日 10:00
            db.MeetingBookings.Add(new OaMeetingBooking
            {
                RoomId = room.Id, Title = title, UmcUserId = uid, UserName = userName,
                StartTime = start, EndTime = start.AddMinutes(90),
                Description = desc, Attendees = attendees, Status = "confirmed", CreateTime = now,
            });
        }
        EnsureBooking("生肖系列盲盒定标评审会（YE-34）", "易潮玩潮玩展厅",
            buyerId, DemoCompanyProfile.BuyerLiMeiDisplayName, "三家比价与模具归属定标",
            $"[{adminId},{buyerId},{mcId}]");
        EnsureBooking("生产仓日终盘点与超耗复盘会（YE-35）", "供应链调度室",
            whId, DemoCompanyProfile.WarehouseCaiMingDisplayName, "CC-CM-001 差异与 RT-CM-001 超耗闭环",
            $"[{adminId},{whId},{mcId}]");
        db.SaveChanges();

        Console.WriteLine("[OaDbSeeder] YE-34/35 易尤集团 OA 案例种子完成：组织/账号/员工/审批/公告/考勤/会议（幂等）");
    }
}
