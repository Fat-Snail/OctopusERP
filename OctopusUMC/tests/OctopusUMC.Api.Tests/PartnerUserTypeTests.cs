using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OctopusUMC.Api.DTOs;
using OctopusUMC.Core.Domain.Entities;
using OctopusUMC.Infrastructure.Persistence;
using System.Net.Http.Json;

namespace OctopusUMC.Api.Tests;

/// <summary>
/// 邀约店面会员（partner）类型可查：
/// 1) 存量迁移把 retail/customer 订正为 partner，且不碰 employee / umc 来源；
/// 2) UMC 用户列表按 userType=partner 能筛出这些人；
/// 3) 管理端编辑可改类型，非法值被拒。
/// </summary>
public class PartnerUserTypeTests : IClassFixture<PartnerUserTypeTests.PartnerFactory>
{
    /// <summary>独立内存库，避免与其它用例共享数据导致断言互相污染。</summary>
    public class PartnerFactory : TestWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Keycloak:SyncEnabled", "false");
        }
    }

    private readonly PartnerFactory _factory;
    private readonly HttpClient _client;

    public PartnerUserTypeTests(PartnerFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private ApplicationDbContext NewDb()
    {
        var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    }

    private static User U(string name, string type, string source) => new()
    {
        UserName = name,
        NickName = name,
        Email = $"{name}@octopus.com",
        PasswordHash = "unused",
        UserType = type,
        Source = source,
        CreateTime = DateTime.UtcNow,
    };

    [Fact]
    public void Migration_ConvertsRetailCustomersToPartner_Only()
    {
        using var db = NewDb();
        db.Users.AddRange(
            U("mig_retail_cust", UserTypes.Customer, "retail"),   // 应改 partner
            U("mig_retail_part", UserTypes.Partner, "retail"),    // 已是 partner，不动
            U("mig_umc_cust", UserTypes.Customer, "umc"),         // umc 来源，不动
            U("mig_umc_emp", UserTypes.Employee, "umc"),          // 员工，不动
            U("mig_retail_emp", UserTypes.Employee, "retail"));   // 存量误标员工也不动
        db.SaveChanges();

        // 同类的其它用例可能已触发过本迁移并记入 sys_data_migration；删掉该记录强制重放 SQL，
        // 确保验证的是脚本本身（脚本幂等，重放安全），而不是被 runner 跳过。
        db.Database.ExecuteSqlRaw("DELETE FROM sys_data_migration WHERE Id LIKE '20261212_001%'");
        OctopusUMC.Infrastructure.Persistence.DataMigrationRunner.Apply(db, throwOnError: true);

        db.Users.AsNoTracking().Single(x => x.UserName == "mig_retail_cust").UserType.Should().Be(UserTypes.Partner);
        db.Users.AsNoTracking().Single(x => x.UserName == "mig_retail_part").UserType.Should().Be(UserTypes.Partner);
        db.Users.AsNoTracking().Single(x => x.UserName == "mig_umc_cust").UserType.Should().Be(UserTypes.Customer);
        db.Users.AsNoTracking().Single(x => x.UserName == "mig_umc_emp").UserType.Should().Be(UserTypes.Employee);
        db.Users.AsNoTracking().Single(x => x.UserName == "mig_retail_emp").UserType.Should().Be(UserTypes.Employee,
            "迁移只按类型订正，绝不擅自改变身份归属（employee）");
    }

    [Fact]
    public void Migration_IsIdempotent()
    {
        using var db = NewDb();
        OctopusUMC.Infrastructure.Persistence.DataMigrationRunner.Apply(db, throwOnError: true);
        var first = db.Users.Count(x => x.UserType == UserTypes.Partner);

        OctopusUMC.Infrastructure.Persistence.DataMigrationRunner.Apply(db, throwOnError: true);
        var second = db.Users.Count(x => x.UserType == UserTypes.Partner);

        second.Should().Be(first);
    }

    [Fact]
    public async Task UserList_FilterByPartner_ReturnsPartners()
    {
        using (var db = NewDb())
        {
            db.Users.AddRange(
                U("filter_partner_01", UserTypes.Partner, "retail"),
                U("filter_customer_01", UserTypes.Customer, "retail"));
            db.SaveChanges();
        }

        var resp = await _client.GetFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>(
            "/api/system/user/list?userType=partner&pageSize=100");

        resp!.Code.Should().Be(200, resp.Msg);
        var names = resp.Data!.Rows.Select(x => x.UserName).ToList();
        names.Should().Contain("filter_partner_01");
        names.Should().NotContain("filter_customer_01");
    }

    [Fact]
    public async Task UserList_NoTypeFilter_IncludesPartner()
    {
        // 「查全部」（不传 userType）必须能返回 partner 用户。
        using (var db = NewDb())
        {
            db.Users.AddRange(
                U("all_partner_01", UserTypes.Partner, "retail"),
                U("all_employee_01", UserTypes.Employee, "umc"));
            db.SaveChanges();
        }

        var resp = await _client.GetFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>(
            "/api/system/user/list?pageSize=100");

        resp!.Code.Should().Be(200, resp.Msg);
        var names = resp.Data!.Rows.Select(x => x.UserName).ToList();
        names.Should().Contain("all_partner_01", "查全部应包含 partner");
        names.Should().Contain("all_employee_01", "查全部应包含 employee");
    }

    [Fact]
    public async Task UserList_NoTypeFilter_NewestPartnerOnFirstPage()
    {
        // 后端分页无 ORDER BY 时顺序不稳定，最新建的用户可能沉到第二页。
        // 该用例验证「按 UserId 倒序」后，最新邀约的 partner 在第一页可见。
        long newestId;
        using (var db = NewDb())
        {
            for (var i = 0; i < 12; i++)
                db.Users.Add(U($"page_emp_{i:00}", UserTypes.Employee, "umc"));
            var newest = U("page_partner_new", UserTypes.Partner, "retail");
            db.Users.Add(newest);
            db.SaveChanges();
            newestId = newest.UserId;
        }

        var resp = await _client.GetFromJsonAsync<ApiResponse<PagedResult<UserResponse>>>(
            "/api/system/user/list?pageNum=1&pageSize=10");

        resp!.Code.Should().Be(200, resp.Msg);
        resp.Data!.Rows.Select(x => x.UserId).Should().Contain(newestId,
            "最新邀约的店面会员应在查全部的第一页可见");
    }

    [Fact]
    public async Task Update_ChangeTypeToPartner_Works_ForAdmin()
    {
        long userId;
        using (var db = NewDb())
        {
            var u = U("edit_type_01", UserTypes.Customer, "retail");
            db.Users.Add(u);
            db.SaveChanges();
            userId = u.UserId;
        }

        var req = new
        {
            UserId = userId,
            UserName = "edit_type_01",
            NickName = "改为伙伴",
            Email = "edit_type_01@octopus.com",
            Sex = "1",
            DeptIds = Array.Empty<long>(),
            PostIds = Array.Empty<long>(),
            RoleIds = Array.Empty<long>(),
            Status = 1,
            UserType = "partner",
        };
        var resp = await _client.PutAsJsonAsync("/api/system/user", req);
        var result = await resp.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>();
        result!.Code.Should().Be(200, result.Msg);
        result.Data!.UserType.Should().Be(UserTypes.Partner);

        using var verify = NewDb();
        verify.Users.Single(x => x.UserId == userId).UserType.Should().Be(UserTypes.Partner);
    }

    [Fact]
    public async Task Update_InvalidType_IsRejected()
    {
        long userId;
        using (var db = NewDb())
        {
            var u = U("edit_bad_01", UserTypes.Customer, "retail");
            db.Users.Add(u);
            db.SaveChanges();
            userId = u.UserId;
        }

        var req = new
        {
            UserId = userId,
            UserName = "edit_bad_01",
            NickName = "非法类型",
            Email = "edit_bad_01@octopus.com",
            Sex = "1",
            DeptIds = Array.Empty<long>(),
            PostIds = Array.Empty<long>(),
            RoleIds = Array.Empty<long>(),
            Status = 1,
            UserType = "superadmin",
        };
        var resp = await _client.PutAsJsonAsync("/api/system/user", req);
        var result = await resp.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>();
        result!.Code.Should().Be(400);
        result.Msg.Should().Contain("employee");

        using var verify = NewDb();
        verify.Users.Single(x => x.UserId == userId).UserType.Should().Be(UserTypes.Customer,
            "非法类型不得写入脏数据");
    }
}
