using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OctopusPLM.Api.Controllers;
using OctopusPLM.Api.Filters;
using System.Net;

namespace OctopusPLM.Api.Tests;

/// <summary>
/// FR-11 验收：PLM 限流（高频请求返回 429）+ 关键写操作挂接操作日志过滤器。
/// 与 CRM/WMS/MES 保持同一套约定：固定窗口限流 + [OperationLog] Action Filter。
/// </summary>
public class InfrastructureGuardTests : IClassFixture<PlmTestFactory>
{
    private readonly PlmTestFactory _factory;

    public InfrastructureGuardTests(PlmTestFactory factory) => _factory = factory;

    [Fact]
    public async Task RateLimit_ExceedsPermitLimit_Returns429()
    {
        using var factory = new PlmLowRateLimitFactory();
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Test-UserId", "1"); // admin

        // 低配额工厂 PermitLimit=3：前 3 次通过，第 4 次 429
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
            codes.Add((await client.GetAsync("/api/category/tree")).StatusCode);

        codes.Take(3).Should().OnlyContain(c => c == HttpStatusCode.OK);
        codes[3].Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public void OperationLog_FilterIsRegisteredGlobally()
    {
        var options = _factory.Services.GetRequiredService<IOptions<MvcOptions>>();
        var registered = options.Value.Filters.Any(f =>
            f is IFilterFactory factory && factory.CreateInstance(_factory.Services) is OperationLogFilter);
        registered.Should().BeTrue("OperationLogFilter 应注册为全局 MVC Action Filter");
    }

    [Fact]
    public void OperationLog_KeyWriteActionsAreAnnotated()
    {
        void AssertAnnotated(Type controller, string method, string expectedName)
        {
            var attr = controller.GetMethod(method)!
                .GetCustomAttributes(typeof(OperationLogAttribute), inherit: false)
                .Cast<OperationLogAttribute>()
                .SingleOrDefault();
            attr.Should().NotBeNull($"{controller.Name}.{method} 应标注操作日志");
            attr!.OperationName.Should().Be(expectedName);
        }

        AssertAnnotated(typeof(ProductController), nameof(ProductController.Create), "创建商品");
        AssertAnnotated(typeof(ProductController), nameof(ProductController.Approve), "审核通过商品");
        AssertAnnotated(typeof(ProductController), nameof(ProductController.Publish), "上架商品");
        AssertAnnotated(typeof(CategoryController), nameof(CategoryController.Create), "创建类目");
        AssertAnnotated(typeof(CategoryController), nameof(CategoryController.PublishModelVersion), "发布模板版本");
    }

    /// <summary>仅用于限流验收：覆盖为小配额，与常规测试工厂隔离。</summary>
    private sealed class PlmLowRateLimitFactory : PlmTestFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["RateLimit:PermitLimit"] = "3",
                    ["RateLimit:WindowSeconds"] = "60",
                }));
        }
    }
}
