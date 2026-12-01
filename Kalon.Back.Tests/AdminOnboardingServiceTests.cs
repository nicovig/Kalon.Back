using System.Net;
using System.Text;
using Kalon.Back.Configuration;
using Kalon.Back.Data;
using Kalon.Back.DTOs;
using Kalon.Back.Models;
using Kalon.Back.Services;
using Kalon.Back.Services.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kalon.Back.Tests;

public class AdminOnboardingServiceTests
{
    private const string Pepper = "viser_lindependance_financiere_002";
    private static readonly Guid ApplicationId = Guid.Parse("356c9115-ca1e-4fd7-aa89-d6b07ade1530");
    private static readonly Guid FreePlanId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private sealed class FakeOnboardingMailService : IOnboardingMailService
    {
        public WelcomeMailData? LastData { get; private set; }

        public Task SendWelcomeAsync(WelcomeMailData data, CancellationToken ct)
        {
            LastData = data;
            return Task.CompletedTask;
        }
    }

    private sealed class CountingTokenProvider : IMeranTokenProvider
    {
        public int CallCount { get; private set; }

        public Task<string> GetBearerTokenAsync(CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult("token123");
        }
    }

    private sealed class SequenceHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _responses;
        public List<(HttpRequestMessage Request, string? Body)> Calls { get; } = [];

        public SequenceHandler(params (HttpStatusCode Status, string Body)[] responses)
        {
            _responses = new Queue<(HttpStatusCode, string)>(responses);
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            string? body = null;
            if (request.Content is not null)
                body = await request.Content.ReadAsStringAsync(cancellationToken);

            Calls.Add((request, body));

            if (_responses.Count == 0)
                throw new InvalidOperationException("No more mocked Meran responses.");

            var next = _responses.Dequeue();
            return new HttpResponseMessage(next.Status)
            {
                Content = new StringContent(next.Body, Encoding.UTF8, "application/json")
            };
        }
    }

    private static ApplicationDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        return new ApplicationDbContext(options);
    }

    private static PasswordService CreatePasswordService() =>
        new(Options.Create(new PasswordOptions
        {
            Pepper = Pepper,
            Iterations = 120000,
            HashSize = 32
        }));

    private static (AdminOnboardingService Service, CountingTokenProvider Tokens) CreateService(
        ApplicationDbContext db,
        SequenceHandler handler,
        FakeOnboardingMailService mail,
        Guid? applicationId = null,
        Guid? freePlanId = null)
    {
        var meranOptions = new MeranOptions
        {
            BaseUrl = "http://meran.local",
            ApplicationId = applicationId ?? ApplicationId,
            FreePlanId = freePlanId ?? FreePlanId
        };

        var tokens = new CountingTokenProvider();
        var meranClient = new MeranClient(
            new HttpClient(handler),
            Options.Create(meranOptions),
            tokens);

        var service = new AdminOnboardingService(
            db,
            CreatePasswordService(),
            meranClient,
            mail,
            Options.Create(meranOptions));

        return (service, tokens);
    }

    private static AdminOnboardingRequest ValidRequest() => new()
    {
        Firstname = "Marie",
        Lastname = "Dupont",
        Email = " Marie.Dupont@Asso.FR ",
        AssociationName = " Asso Test ",
        Phone = "0600000000",
        Website = "https://asso.fr",
        RNA = "W441234567"
    };

    private static SequenceHandler SuccessMeranSequence(Guid meranUserId) =>
        new(
            (HttpStatusCode.OK, $"{{\"id\":\"{meranUserId}\"}}"),
            (HttpStatusCode.OK, "{}"));

    [Fact]
    public async Task OnboardAsync_CreatesUserSubscriptionOrganizationAndSendsWelcomeMail()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var meranUserId = Guid.Parse("7fa94a46-e440-4fce-b52b-be011a952c49");
        var handler = SuccessMeranSequence(meranUserId);
        var mail = new FakeOnboardingMailService();
        var (service, tokens) = CreateService(db, handler, mail);

        var result = await service.OnboardAsync(ValidRequest(), CancellationToken.None);

        Assert.Equal(1, tokens.CallCount);
        Assert.Equal("marie.dupont@asso.fr", result.Email);
        Assert.False(string.IsNullOrWhiteSpace(result.TemporaryPassword));

        var user = await db.Users.SingleAsync();
        Assert.Equal(result.UserId, user.Id);
        Assert.Equal(meranUserId, user.MeranId);
        Assert.True(CreatePasswordService().VerifyPassword(
            result.TemporaryPassword,
            user.PasswordHash,
            user.Salt));

        Assert.Equal(PlanTypes.Free, (await db.Organizations.SingleAsync()).CachedPlan);
        Assert.Equal("W441234567", (await db.Organizations.SingleAsync()).RNA);

        var settings = await db.ContactStatusSettings.SingleAsync();
        Assert.Equal(DefaultTagValue.DefaultNewDurationDays, settings.NewDurationDays);
        Assert.Equal(DefaultTagValue.DefaultToRemindAfterMonths, settings.ToRemindAfterMonths);
        Assert.Equal(DefaultTagValue.DefaultInactiveAfterMonths, settings.InactiveAfterMonths);

        Assert.NotNull(mail.LastData);
        Assert.Equal("marie.dupont@asso.fr", mail.LastData!.Email);
        Assert.Equal(result.TemporaryPassword, mail.LastData.TemporaryPassword);

        Assert.Equal(2, handler.Calls.Count);

        var createUser = handler.Calls[0];
        Assert.Equal(HttpMethod.Post, createUser.Request.Method);
        Assert.Equal(
            $"http://meran.local/api/applications/{ApplicationId}/users",
            createUser.Request.RequestUri!.ToString());
        Assert.Contains("Dupont Marie", createUser.Body);
        Assert.Contains("marie.dupont@asso.fr", createUser.Body);
        Assert.DoesNotContain("Password", createUser.Body, StringComparison.OrdinalIgnoreCase);

        var createSubscription = handler.Calls[1];
        Assert.Equal(HttpMethod.Post, createSubscription.Request.Method);
        Assert.Equal(
            $"http://meran.local/api/applications/{ApplicationId}/users/{meranUserId}/subscriptions",
            createSubscription.Request.RequestUri!.ToString());
        Assert.Contains(FreePlanId.ToString(), createSubscription.Body);
        Assert.Contains("applicationPlanId", createSubscription.Body);
        Assert.Contains("active", createSubscription.Body);
        Assert.Equal("Bearer", createSubscription.Request.Headers.Authorization!.Scheme);
        Assert.Equal("token123", createSubscription.Request.Headers.Authorization!.Parameter);
    }

    [Fact]
    public async Task OnboardAsync_Throws_WhenApplicationIdEmpty()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var handler = SuccessMeranSequence(Guid.Parse("11111111-1111-1111-1111-111111111111"));
        var (service, tokens) = CreateService(db, handler, new FakeOnboardingMailService(), Guid.Empty);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.OnboardAsync(ValidRequest(), CancellationToken.None));

        Assert.Contains("ApplicationId", ex.Message);
        Assert.Empty(handler.Calls);
        Assert.Equal(0, tokens.CallCount);
    }

    [Fact]
    public async Task OnboardAsync_Throws_WhenFreePlanIdEmpty()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var handler = SuccessMeranSequence(Guid.Parse("11111111-1111-1111-1111-111111111111"));
        var (service, tokens) = CreateService(db, handler, new FakeOnboardingMailService(), freePlanId: Guid.Empty);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.OnboardAsync(ValidRequest(), CancellationToken.None));

        Assert.Contains("FreePlanId", ex.Message);
        Assert.Empty(handler.Calls);
        Assert.Equal(0, tokens.CallCount);
    }

    [Fact]
    public async Task OnboardAsync_Throws_WhenEmailAlreadyExists()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        db.Users.Add(new User
        {
            Id = Guid.NewGuid(),
            MeranId = Guid.NewGuid(),
            Firstname = "Existing",
            Lastname = "User",
            Email = "marie.dupont@asso.fr",
            AssociationName = "Other",
            PasswordHash = "hash",
            Salt = "salt"
        });
        await db.SaveChangesAsync();

        var handler = SuccessMeranSequence(Guid.Parse("11111111-1111-1111-1111-111111111111"));
        var (service, tokens) = CreateService(db, handler, new FakeOnboardingMailService());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.OnboardAsync(ValidRequest(), CancellationToken.None));

        Assert.Contains("marie.dupont@asso.fr", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.Calls);
        Assert.Equal(0, tokens.CallCount);
    }

    [Fact]
    public async Task OnboardAsync_DoesNotPersist_WhenMeranCreateUserFails()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var handler = new SequenceHandler((HttpStatusCode.BadRequest, "{\"error\":\"fail\"}"));
        var mail = new FakeOnboardingMailService();
        var (service, tokens) = CreateService(db, handler, mail);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.OnboardAsync(ValidRequest(), CancellationToken.None));

        Assert.Empty(db.Users);
        Assert.Empty(db.Organizations);
        Assert.Null(mail.LastData);
        Assert.Single(handler.Calls);
        Assert.Equal(1, tokens.CallCount);
    }

    [Fact]
    public async Task OnboardAsync_DoesNotPersist_WhenMeranCreateSubscriptionFails()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var meranUserId = Guid.Parse("7fa94a46-e440-4fce-b52b-be011a952c49");
        var handler = new SequenceHandler(
            (HttpStatusCode.OK, $"{{\"id\":\"{meranUserId}\"}}"),
            (HttpStatusCode.BadRequest, "{\"error\":\"subscription failed\"}"));
        var mail = new FakeOnboardingMailService();
        var (service, tokens) = CreateService(db, handler, mail);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.OnboardAsync(ValidRequest(), CancellationToken.None));

        Assert.Empty(db.Users);
        Assert.Empty(db.Organizations);
        Assert.Null(mail.LastData);
        Assert.Equal(2, handler.Calls.Count);
        Assert.Equal(1, tokens.CallCount);
    }
}
