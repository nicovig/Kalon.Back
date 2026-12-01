using System.Net;
using System.Text;
using Kalon.Back.Configuration;
using Kalon.Back.DTOs;
using Kalon.Back.Services;
using Microsoft.Extensions.Options;

namespace Kalon.Back.Tests;

public sealed class FakeMeranTokenProvider : IMeranTokenProvider
{
    private readonly string _token;

    public FakeMeranTokenProvider(string token)
    {
        _token = token;
    }

    public Task<string> GetBearerTokenAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_token);
    }
}

public class MeranClientTests
{
    private sealed class CapturingHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }
        private readonly string _responseJson;
        private readonly HttpStatusCode _statusCode;

        public CapturingHandler(string responseJson, HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            _responseJson = responseJson;
            _statusCode = statusCode;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (request.Content is not null)
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken);

            var response = new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_responseJson, Encoding.UTF8, "application/json")
            };
            return response;
        }
    }

    private sealed class SequenceCapturingHandler : HttpMessageHandler
    {
        private readonly Queue<string> _responses;
        public List<HttpRequestMessage> Requests { get; } = [];

        public SequenceCapturingHandler(params string[] responses)
        {
            _responses = new Queue<string>(responses);
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (_responses.Count == 0)
                throw new InvalidOperationException("No more mocked Meran responses.");

            var body = _responses.Dequeue();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    [Fact]
    public async Task GetUserStatusAsync_BuildsUrlAndAuthorizationHeader()
    {
        var handler = new CapturingHandler("{\"isActive\":true,\"plan\":\"basic\"}");
        var httpClient = new HttpClient(handler);
        var options = new MeranOptions
        {
            BaseUrl = "http://example.com",
            ApiClientToken = "token123"
        };

        var client = new MeranClient(httpClient, Options.Create(options), new FakeMeranTokenProvider("token123"));

        var applicationId = Guid.Parse("356c9115-ca1e-4fd7-aa89-d6b07ade1530");
        var userId = Guid.Parse("7fa94a46-e440-4fce-b52b-be011a952c49");

        var result = await client.GetUserStatusAsync(applicationId, userId);

        Assert.NotNull(handler.LastRequest);
        Assert.Equal(HttpMethod.Get, handler.LastRequest!.Method);
        Assert.Equal($"http://example.com/api/applications/{applicationId}/users/{userId}/status", handler.LastRequest.RequestUri!.ToString());

        Assert.NotNull(handler.LastRequest.Headers.Authorization);
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("token123", handler.LastRequest.Headers.Authorization!.Parameter);

        Assert.True(result.IsActive);
        Assert.Equal("basic", result.Plan);
    }

    [Fact]
    public async Task CreateAuthContextAsync_ReturnsBaseUrlAndBearerToken()
    {
        var client = new MeranClient(
            new HttpClient(new CapturingHandler("{}")),
            Options.Create(new MeranOptions { BaseUrl = "http://example.com/" }),
            new FakeMeranTokenProvider("token123"));

        var auth = await client.CreateAuthContextAsync();

        Assert.Equal("http://example.com", auth.BaseUrl);
        Assert.Equal("token123", auth.BearerToken);
    }

    [Fact]
    public async Task CreateAuthContextAsync_Throws_WhenBaseUrlMissing()
    {
        var client = new MeranClient(
            new HttpClient(new CapturingHandler("{}")),
            Options.Create(new MeranOptions { BaseUrl = "" }),
            new FakeMeranTokenProvider("token123"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.CreateAuthContextAsync());

        Assert.Contains("BaseUrl", ex.Message);
    }

    [Fact]
    public async Task CreateUserAsync_PostsPayloadAndReturnsId()
    {
        var createdId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var handler = new CapturingHandler($"{{\"id\":\"{createdId}\"}}");
        var httpClient = new HttpClient(handler);
        var client = new MeranClient(
            httpClient,
            Options.Create(new MeranOptions { BaseUrl = "http://example.com" }),
            new FakeMeranTokenProvider("token123"));

        var applicationId = Guid.Parse("356c9115-ca1e-4fd7-aa89-d6b07ade1530");
        var auth = await client.CreateAuthContextAsync();
        var result = await client.CreateUserAsync(auth, applicationId, new MeranCreateUserRequest
        {
            Name = "Dupont Marie",
            Email = "marie@asso.fr",
            Plan = "Free"
        });

        Assert.Equal(createdId, result);
        Assert.NotNull(handler.LastRequest);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal(
            $"http://example.com/api/applications/{applicationId}/users",
            handler.LastRequest.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("token123", handler.LastRequest.Headers.Authorization!.Parameter);
    }

    [Fact]
    public async Task CreateUserAndCreateSubscription_ReuseSameAuthContext()
    {
        var createdId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var tokens = new CountingFakeMeranTokenProvider("token123");
        var handler = new SequenceCapturingHandler(
            $"{{\"id\":\"{createdId}\"}}",
            "{}");
        var client = new MeranClient(
            new HttpClient(handler),
            Options.Create(new MeranOptions { BaseUrl = "http://example.com" }),
            tokens);

        var applicationId = Guid.Parse("356c9115-ca1e-4fd7-aa89-d6b07ade1530");
        var planId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var auth = await client.CreateAuthContextAsync();
        var meranUserId = await client.CreateUserAsync(auth, applicationId, new MeranCreateUserRequest
        {
            Name = "Dupont Marie",
            Email = "marie@asso.fr",
            Plan = "Free"
        });
        await client.CreateSubscriptionAsync(auth, applicationId, meranUserId, planId);

        Assert.Equal(1, tokens.CallCount);
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal("Bearer", r.Headers.Authorization!.Scheme);
            Assert.Equal("token123", r.Headers.Authorization!.Parameter);
        });
    }

    [Fact]
    public async Task GetUserStatusAsync_AllowsBearerTokenValue()
    {
        var handler = new CapturingHandler("{\"isActive\":false}");
        var httpClient = new HttpClient(handler);
        var options = new MeranOptions
        {   
            BaseUrl = "http://example.com",
            ApiClientToken = "Bearer token456"
        };

        var client = new MeranClient(httpClient, Options.Create(options), new FakeMeranTokenProvider("token456"));
        await client.GetUserStatusAsync(Guid.NewGuid(), Guid.NewGuid());

        Assert.NotNull(handler.LastRequest);
        Assert.NotNull(handler.LastRequest!.Headers.Authorization);
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("token456", handler.LastRequest.Headers.Authorization!.Parameter);
    }

    [Fact]
    public async Task CreateSubscriptionAsync_PostsPayloadWithBearerToken()
    {
        var handler = new CapturingHandler("{}");
        var httpClient = new HttpClient(handler);
        var client = new MeranClient(
            httpClient,
            Options.Create(new MeranOptions { BaseUrl = "http://example.com/" }),
            new FakeMeranTokenProvider("token123"));

        var applicationId = Guid.Parse("356c9115-ca1e-4fd7-aa89-d6b07ade1530");
        var meranUserId = Guid.Parse("7fa94a46-e440-4fce-b52b-be011a952c49");
        var planId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var auth = await client.CreateAuthContextAsync();

        await client.CreateSubscriptionAsync(auth, applicationId, meranUserId, planId);

        Assert.NotNull(handler.LastRequest);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal(
            $"http://example.com/api/applications/{applicationId}/users/{meranUserId}/subscriptions",
            handler.LastRequest.RequestUri!.ToString());
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("token123", handler.LastRequest.Headers.Authorization!.Parameter);
        Assert.Contains(planId.ToString(), handler.LastBody);
        Assert.Contains("applicationPlanId", handler.LastBody);
        Assert.Contains("active", handler.LastBody);
        Assert.Contains("startedAt", handler.LastBody);
    }

    [Fact]
    public async Task CreateSubscriptionAsync_Throws_WhenPlanIdEmpty()
    {
        var handler = new CapturingHandler("{}");
        var client = new MeranClient(
            new HttpClient(handler),
            Options.Create(new MeranOptions { BaseUrl = "http://example.com" }),
            new FakeMeranTokenProvider("token123"));
        var auth = await client.CreateAuthContextAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.CreateSubscriptionAsync(auth, Guid.NewGuid(), Guid.NewGuid(), Guid.Empty));

        Assert.Contains("planId", ex.Message);
        Assert.Null(handler.LastRequest);
    }
}

public sealed class CountingFakeMeranTokenProvider : IMeranTokenProvider
{
    private readonly string _token;

    public CountingFakeMeranTokenProvider(string token)
    {
        _token = token;
    }

    public int CallCount { get; private set; }

    public Task<string> GetBearerTokenAsync(CancellationToken cancellationToken = default)
    {
        CallCount++;
        return Task.FromResult(_token);
    }
}

