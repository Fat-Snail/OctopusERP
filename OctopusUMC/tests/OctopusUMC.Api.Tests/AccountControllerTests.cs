using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using OctopusUMC.Api.DTOs;
using System.Net;
using System.Net.Http.Json;

namespace OctopusUMC.Api.Tests;

public class AccountControllerTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client;

    public AccountControllerTests(TestWebApplicationFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Fact]
    public async Task Login_WithValidCredentials_Returns200AndContainsUserInfo()
    {
        var response = await _client.PostAsJsonAsync("/api/account/login",
            new { UserName = "admin", Password = "Admin@123" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        result.Should().NotBeNull();
        result!.Code.Should().Be(200);
        result.Data.Should().NotBeNull();
        result.Data!.UserName.Should().Be("admin");
        result.Data.Roles.Should().Contain("admin");
        result.Data.Permissions.Should().Contain("*:*:*");
        // 租户信息来自部门树根，未命中时不伪造；数据范围按角色下发
        result.Data.ScopeLabel.Should().Be("全局管理员");
        if (result.Data.TenantId is null) result.Data.Tenant.Should().BeNullOrEmpty();
    }

    [Fact]
    public async Task Login_WithWrongPassword_Returns401()
    {
        var response = await _client.PostAsJsonAsync("/api/account/login",
            new { UserName = "admin", Password = "WrongPassword" });

        response.StatusCode.Should().Be(HttpStatusCode.OK); // HTTP 200, code=401 in body
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        result!.Code.Should().Be(401);
    }

    [Fact]
    public async Task Login_WithNonExistentUser_Returns401()
    {
        var response = await _client.PostAsJsonAsync("/api/account/login",
            new { UserName = "nobody", Password = "Pass@123" });

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        result!.Code.Should().Be(401);
    }

    [Fact]
    public async Task Login_WithDisabledUser_Returns403()
    {
        // wangwu (UserId=4) has Status=0
        var response = await _client.PostAsJsonAsync("/api/account/login",
            new { UserName = "wangwu", Password = "Admin@123" });

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        result!.Code.Should().Be(403);
        result.Msg.Should().Contain("禁用");
    }

    [Fact]
    public async Task Logout_Returns200()
    {
        var response = await _client.PostAsync("/api/account/logout", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        result!.Code.Should().Be(200);
    }

    [Fact]
    public async Task Login_WithEditorUser_ReturnsRoleInfo()
    {
        var response = await _client.PostAsJsonAsync("/api/account/login",
            new { UserName = "editor", Password = "Admin@123" });

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        result!.Code.Should().Be(200);
        result.Data!.Roles.Should().Contain("editor");
        // editor 角色仅绑定目录/菜单型菜单，没有按钮型权限节点，Permissions 可为空
        result.Data.Permissions.Should().NotContain("*:*:*", "非超级管理员不应有通配权限");
    }

    [Fact]
    public async Task UpdateProfile_WithValidData_Returns200AndPersists()
    {
        var resp = await _client.PutAsJsonAsync("/api/account/me", new
        {
            NickName = "管理员(改)",
            PhoneNumber = "13900001234",
            Email = "admin_new@octopus.com",
            Sex = "0",
        });
        var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
        result!.Code.Should().Be(200);

        var me = await _client.GetFromJsonAsync<ApiResponse<LoginResponse>>("/api/account/me");
        me!.Code.Should().Be(200);
        me.Data!.NickName.Should().Be("管理员(改)");
        me.Data.Email.Should().Be("admin_new@octopus.com");
        me.Data.PhoneNumber.Should().Be("13900001234");
        me.Data.Sex.Should().Be("0");
    }

    [Fact]
    public async Task UpdateProfile_WithEmptyNickName_Returns400()
    {
        var resp = await _client.PutAsJsonAsync("/api/account/me", new { NickName = "   " });
        var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
        result!.Code.Should().Be(400);
    }

    [Fact]
    public async Task ChangePassword_WithWrongOldPassword_Returns400()
    {
        var resp = await _client.PutAsJsonAsync("/api/account/password",
            new { OldPassword = "Wrong@123", NewPassword = "NewPass@123" });
        var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
        result!.Code.Should().Be(400);
    }

    [Fact]
    public async Task ChangePassword_WithTooShortNewPassword_Returns400()
    {
        var resp = await _client.PutAsJsonAsync("/api/account/password",
            new { OldPassword = "Admin@123", NewPassword = "short" });
        var result = await resp.Content.ReadFromJsonAsync<ApiResponse<object>>();
        result!.Code.Should().Be(400);
    }

    [Fact]
    public async Task ChangePassword_WithCorrectOldPassword_Returns200_AndNewPasswordWorks()
    {
        // 用 lisi（UserId=3）避免影响默认 admin 身份；改完立即改回
        try
        {
            var change = new HttpRequestMessage(HttpMethod.Put, "/api/account/password")
            {
                Content = JsonContent.Create(new { OldPassword = "Admin@123", NewPassword = "NewPass@123" }),
            };
            change.Headers.Add("X-Test-UserId", "3");
            var changeResp = await _client.SendAsync(change);
            var changeResult = await changeResp.Content.ReadFromJsonAsync<ApiResponse<object>>();
            changeResult!.Code.Should().Be(200);

            // 新密码可登录，证明确实写库
            var loginResp = await _client.PostAsJsonAsync("/api/account/login",
                new { UserName = "lisi", Password = "NewPass@123" });
            var loginResult = await loginResp.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
            loginResult!.Code.Should().Be(200);
        }
        finally
        {
            // 还原 lisi 密码（best-effort，不在此断言，避免掩盖主断言）
            var restore = new HttpRequestMessage(HttpMethod.Put, "/api/account/password")
            {
                Content = JsonContent.Create(new { OldPassword = "NewPass@123", NewPassword = "Admin@123" }),
            };
            restore.Headers.Add("X-Test-UserId", "3");
            await _client.SendAsync(restore);
        }
    }
}
