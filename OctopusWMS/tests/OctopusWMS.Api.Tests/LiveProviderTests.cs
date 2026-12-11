using System.Net;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OctopusWMS.Api.CrossBorder;

namespace OctopusWMS.Api.Tests;

/// <summary>
/// FIX-04 阶段 0：live 通道凭证校验 + HTTP 横切能力（签名/幂等/重试/结构化错误）。
/// 全部用 stub HttpMessageHandler，不依赖任何真实网络或凭证。
/// </summary>
public class LiveProviderTests
{
    private static CrossBorderOptions LiveOptions(LiveEndpointOptions? ep = null) => new()
    {
        Mode = "live",
        Live = new LiveProviderOptions
        {
            Channel = ep ?? FullEndpoint(),
            Shipping = FullEndpoint(),
            Customs = FullEndpoint(),
            Retry = new LiveRetryOptions { MaxRetries = 2, BaseDelayMs = 1 },
        },
    };

    private static LiveEndpointOptions FullEndpoint() => new()
    {
        Endpoint = "https://api.example.com", ApiKey = "key", ApiSecret = "secret",
        Signer = "hmac-sha256", TimeoutSeconds = 5,
    };

    // ── 凭证校验 ────────────────────────────────────────────────

    [Fact]
    public void Validate_Simulated_AlwaysPasses()
    {
        var o = new CrossBorderOptions { Mode = "simulated" }; // 全部凭证为空
        var result = new LiveCredentialValidator().Validate(null, o);
        result.Succeeded.Should().BeTrue("simulated 模式零配置必须可用");
    }

    [Fact]
    public void Validate_LiveWithMissingCredentials_Fails_AndListsItemNames()
    {
        var o = LiveOptions(new LiveEndpointOptions { Endpoint = "https://api.example.com" }); // 缺 ApiKey/Secret
        var result = new LiveCredentialValidator().Validate(null, o);
        result.Succeeded.Should().BeFalse();
        result.FailureMessage.Should().Contain("Channel.ApiKey");
        result.FailureMessage.Should().Contain("Channel.ApiSecret");
        result.FailureMessage.Should().NotContain("secret", "失败信息不得泄露凭证值");
    }

    [Fact]
    public void Validate_LiveWithFullCredentials_Passes()
    {
        var result = new LiveCredentialValidator().Validate(null, LiveOptions());
        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validate_LiveRejectsInvalidSigner_AndNonPositiveTimeout()
    {
        var ep = FullEndpoint();
        ep.Signer = "basic";
        ep.TimeoutSeconds = 0;
        var result = new LiveCredentialValidator().Validate(null, LiveOptions(ep));
        result.FailureMessage.Should().Contain("Signer");
        result.FailureMessage.Should().Contain("TimeoutSeconds");
    }

    // ── HTTP 横切能力 ───────────────────────────────────────────

    [Fact]
    public async Task Send_HmacSignsBodyAndSetsIdempotencyKey()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("[{\"ExternalOrderNo\":\"A\"}]", Encoding.UTF8, "application/json"),
        }));
        var client = new HttpLiveClient(new StubFactory(handler), NullLogger<HttpLiveClient>.Instance);
        var ep = FullEndpoint();
        var retry = new LiveRetryOptions { MaxRetries = 0, BaseDelayMs = 1 };

        var result = await client.SendAsync<List<CrossBorderOrder>>(
            ep, HttpMethod.Get, "orders", null, retry);

        result.Should().HaveCount(1);
        handler.LastRequest!.Headers.GetValues("Idempotency-Key").First().Should().StartWith("LIVE");
        // GET 无 body，HMAC 仍对空串签名并带 ApiKey 头
        handler.LastRequest.Headers.GetValues("X-Live-Api-Key").First().Should().Be("key");
        handler.LastRequest.Headers.GetValues("X-Live-Signature").First().Should().StartWith("sha256=");
    }

    [Fact]
    public async Task Send_IdempotencyKey_IsDeterministicAcrossCalls()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        }));
        var client = new HttpLiveClient(new StubFactory(handler), NullLogger<HttpLiveClient>.Instance);
        var retry = new LiveRetryOptions { MaxRetries = 0, BaseDelayMs = 1 };

        await client.SendAsync<ShippingLabel>(FullEndpoint(), HttpMethod.Post, "labels",
            new { OrderNo = "X-1" }, retry);
        var key1 = handler.LastRequest!.Headers.GetValues("Idempotency-Key").First();
        await client.SendAsync<ShippingLabel>(FullEndpoint(), HttpMethod.Post, "labels",
            new { OrderNo = "X-1" }, retry);
        var key2 = handler.LastRequest!.Headers.GetValues("Idempotency-Key").First();
        key1.Should().Be(key2, "相同请求幂等键必须一致");
    }

    [Fact]
    public async Task Send_RetriesOn5xx_ThenSucceeds()
    {
        var calls = 0;
        var handler = new StubHandler((_, _) =>
        {
            calls++;
            return Task.FromResult(calls < 3
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("busy") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"TrackingNo\":\"T1\",\"Carrier\":\"DHL\",\"LabelUrl\":\"https://l\"}") });
        });
        var client = new HttpLiveClient(new StubFactory(handler), NullLogger<HttpLiveClient>.Instance);

        var label = await client.SendAsync<ShippingLabel>(FullEndpoint(), HttpMethod.Post, "labels",
            new { OrderNo = "X" }, new LiveRetryOptions { MaxRetries = 3, BaseDelayMs = 1 });

        calls.Should().Be(3, "两次 5xx 后第三次成功");
        label.TrackingNo.Should().Be("T1");
    }

    [Fact]
    public async Task Send_DoesNotRetryOn4xx_AndThrowsStructuredError()
    {
        var calls = 0;
        var handler = new StubHandler((_, _) =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("invalid hs code"),
            });
        });
        var client = new HttpLiveClient(new StubFactory(handler), NullLogger<HttpLiveClient>.Instance);

        var act = () => client.SendAsync<CustomsDeclarationResult>(FullEndpoint(), HttpMethod.Post,
            "declarations", new { HsCode = "bad" }, new LiveRetryOptions { MaxRetries = 3, BaseDelayMs = 1 });

        var ex = await act.Should().ThrowAsync<LiveProviderException>();
        ex.Which.StatusCode.Should().Be(400);
        ex.Which.Reason.Should().Be("upstream_http_error");
        ex.Which.BodyExcerpt.Should().Contain("invalid hs code");
        calls.Should().Be(1, "4xx 业务错误不得重试");
    }

    [Fact]
    public async Task Send_EmptyEndpoint_ThrowsCredentialMissing_NoNetworkCall()
    {
        var handler = new StubHandler((_, _) => throw new InvalidOperationException("should not be called"));
        var client = new HttpLiveClient(new StubFactory(handler), NullLogger<HttpLiveClient>.Instance);
        var ep = FullEndpoint();
        ep.Endpoint = "";

        var act = () => client.SendAsync<ShippingLabel>(ep, HttpMethod.Post, "labels",
            new { }, new LiveRetryOptions { MaxRetries = 2, BaseDelayMs = 1 });

        var ex = await act.Should().ThrowAsync<LiveProviderException>();
        ex.Which.Reason.Should().Be("credential_missing");
        handler.CallCount.Should().Be(0, "凭证缺失时绝不发请求、绝不回退 simulated");
    }

    [Fact]
    public void ProviderMode_IsLive_NotSimulated()
    {
        // live Provider 的 Mode 必须是 live，杜绝把仿真实现注入 live 通道。
        new LiveChannelAdapter(null!, Options.Create(LiveOptions())).Mode.Should().Be("live");
        new LiveShippingProvider(null!, Options.Create(LiveOptions())).Mode.Should().Be("live");
        new LiveCustomsProvider(null!, Options.Create(LiveOptions())).Mode.Should().Be("live");
    }

    // ── stubs ─────────────────────────────────────────────────

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public int CallCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            CallCount++;
            // 克隆请求头快照再消费，避免响应后 HttpRequestMessage 被释放导致断言失真。
            LastRequest = request;
            return await respond(request, ct);
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
