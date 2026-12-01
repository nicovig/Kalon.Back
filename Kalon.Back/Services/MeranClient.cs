using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Kalon.Back.Configuration;
using Kalon.Back.DTOs;
using Microsoft.Extensions.Options;

namespace Kalon.Back.Services;

public class MeranClient(HttpClient httpClient, IOptions<MeranOptions> options, IMeranTokenProvider meranTokenProvider)
{
    private readonly MeranOptions _options = options.Value;
    private readonly IMeranTokenProvider _meranTokenProvider = meranTokenProvider;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<MeranAuthContext> CreateAuthContextAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
            throw new InvalidOperationException("MeranOptions:BaseUrl is not configured.");

        var bearer = await _meranTokenProvider.GetBearerTokenAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(bearer))
            throw new InvalidOperationException("Meran bearer token is empty.");

        return new MeranAuthContext(_options.BaseUrl, bearer);
    }

    public async Task<MeranMembershipStatus> GetUserStatusAsync(
        Guid applicationId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var auth = await CreateAuthContextAsync(cancellationToken);
        return await GetUserStatusAsync(auth, applicationId, userId, cancellationToken);
    }

    public async Task<MeranMembershipStatus> GetUserStatusAsync(
        MeranAuthContext auth,
        Guid applicationId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{auth.BaseUrl}/api/applications/{applicationId}/users/{userId}/status";
        using var request = CreateAuthorizedRequest(HttpMethod.Get, url, auth);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var meranResponse = await JsonSerializer.DeserializeAsync<MeranMembershipStatus>(
            contentStream,
            JsonOptions,
            cancellationToken);

        if (meranResponse is null)
            throw new InvalidOperationException("Authentication web service status response is empty.");

        return meranResponse;
    }

    public async Task<Guid> CreateUserAsync(
        Guid applicationId,
        MeranCreateUserRequest createRequest,
        CancellationToken cancellationToken = default)
    {
        var auth = await CreateAuthContextAsync(cancellationToken);
        return await CreateUserAsync(auth, applicationId, createRequest, cancellationToken);
    }

    public async Task<Guid> CreateUserAsync(
        MeranAuthContext auth,
        Guid applicationId,
        MeranCreateUserRequest createRequest,
        CancellationToken cancellationToken = default)
    {
        var url = $"{auth.BaseUrl}/api/applications/{applicationId}/users";
        using var request = CreateAuthorizedRequest(HttpMethod.Post, url, auth);
        request.Content = JsonContent.Create(createRequest);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var created = await JsonSerializer.DeserializeAsync<MeranCreateUserResponse>(
            contentStream,
            JsonOptions,
            cancellationToken);

        if (created is null || created.Id == Guid.Empty)
            throw new InvalidOperationException("Meran create user response is empty.");

        return created.Id;
    }

    public async Task CreateSubscriptionAsync(
        Guid applicationId,
        Guid meranUserId,
        Guid planId,
        CancellationToken cancellationToken = default)
    {
        var auth = await CreateAuthContextAsync(cancellationToken);
        await CreateSubscriptionAsync(auth, applicationId, meranUserId, planId, cancellationToken);
    }

    public async Task CreateSubscriptionAsync(
        MeranAuthContext auth,
        Guid applicationId,
        Guid meranUserId,
        Guid planId,
        CancellationToken cancellationToken = default)
    {
        if (planId == Guid.Empty)
            throw new InvalidOperationException("Meran planId is required.");

        var url = $"{auth.BaseUrl}/api/applications/{applicationId}/users/{meranUserId}/subscriptions";
        using var request = CreateAuthorizedRequest(HttpMethod.Post, url, auth);
        request.Content = JsonContent.Create(new
        {
            applicationPlanId = planId,
            status = "active",
            startedAt = DateTime.UtcNow
        });

        using var response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private static HttpRequestMessage CreateAuthorizedRequest(
        HttpMethod method,
        string url,
        MeranAuthContext auth)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.BearerToken);
        return request;
    }
}
