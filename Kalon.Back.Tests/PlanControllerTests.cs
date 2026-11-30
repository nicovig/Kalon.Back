using Kalon.Back.Controllers;
using Kalon.Back.Data;
using Kalon.Back.DTOs;
using Kalon.Back.Models;
using Kalon.Back.Services;
using Kalon.Back.Services.OrganizationAccess;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Kalon.Back.Tests;

public class PlanControllerTests
{
    private sealed class FakePlanService : IPlanService
    {
        public string PlanName { get; set; } = PlanTypes.Free;
        public int? MaxContacts { get; set; } = 200;
        public int? MaxEmailsAnnual { get; set; } = 200;
        public int? MaxDocumentsAnnual { get; set; } = 200;
        public int? ArchivesAnnual { get; set; } = 1;
        public int? DonorsSearchCountLimit { get; set; } = 10;
        public decimal SearchQueryCost { get; set; } = 0.1m;
        public decimal SearchDetailCost { get; set; } = 2.5m;
        public bool IaMailEnabled { get; set; }
        public bool RechercheMecenesEnabled => false;
    }

    private static ApplicationDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        return new ApplicationDbContext(options);
    }

    private static User CreateUser(Guid id) => new()
    {
        Id = id,
        MeranId = Guid.NewGuid(),
        Firstname = "Test",
        Lastname = "User",
        Email = $"{id}@example.com",
        AssociationName = "Asso",
        PasswordHash = "hash",
        Salt = "salt"
    };

    private static Organization CreateOrganization(Guid id, Guid userId, User user) => new()
    {
        Id = id,
        Name = "Test Organization",
        Email = "org@test.local",
        UserId = userId,
        User = user,
        RNA = "W442009999",
        SIRET = "12345678901234",
        FiscalStatus = FiscalStatus.GeneralInterest,
        DefaultReceiptFrequency = ReceiptFrequency.Annually,
        CreatedAt = DateTime.UtcNow.AddYears(-2),
        CachedPlan = PlanTypes.Free
    };

    private static GeneratedDocument CreateDocument(Guid orgId, DateTime createdAt) => new()
    {
        Id = Guid.NewGuid(),
        OrganizationId = orgId,
        DocumentType = DocumentType.Cerfa11580,
        OrderNumber = "2024-001",
        SnapshotOrgName = "Org",
        SnapshotContactDisplayName = "Contact",
        SnapshotAmount = 10m,
        SnapshotDonationDate = createdAt,
        SnapshotDonationCount = 1,
        SnapshotDonationType = "donation",
        Status = GeneratedDocumentStatuses.Generated,
        CreatedAt = createdAt
    };

    private static PlanController CreateController(
        ApplicationDbContext db,
        FakePlanService? plan = null,
        IArchivePurgeConfirmationStore? store = null)
    {
        plan ??= new FakePlanService();
        store ??= new ArchivePurgeConfirmationStore();
        var service = new PlanQuotaService(db, plan, new QuotaService(db), store);
        return new PlanController(service, new UserOrganizationAccessService(db));
    }

    private static void SetAuthenticatedUser(ControllerBase controller, Guid userId)
    {
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim("sub", userId.ToString())
                ], "TestAuth"))
            }
        };
    }

    [Fact]
    public async Task GetQuotas_ReturnsOk_WithFreeLimits()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var userId = Guid.NewGuid();
        var user = CreateUser(userId);
        var org = CreateOrganization(Guid.NewGuid(), userId, user);
        db.Users.Add(user);
        db.Organizations.Add(org);
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        SetAuthenticatedUser(controller, userId);

        var result = await controller.GetQuotas(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var payload = Assert.IsType<PlanQuotaStatusResponse>(ok.Value);
        Assert.Equal(PlanTypes.Free, payload.Plan);
        Assert.Equal(200, payload.Contacts.Limit);
        Assert.Equal(200, payload.Emails.Limit);
        Assert.Equal(200, payload.Documents.Limit);
        Assert.Equal(1, payload.Archives.RetentionYears);
        Assert.Equal(10, payload.DonorsSearch.MonthlySearchLimit.Limit);
        Assert.Equal(0.1m, payload.DonorsSearch.DonorsSearchCost);
        Assert.Equal(2.5m, payload.DonorsSearch.DonorsDetailCost);
    }

    [Fact]
    public async Task GetEmailsQuota_ReturnsOk()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var userId = Guid.NewGuid();
        var user = CreateUser(userId);
        var org = CreateOrganization(Guid.NewGuid(), userId, user);
        db.Users.Add(user);
        db.Organizations.Add(org);
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        SetAuthenticatedUser(controller, userId);

        var result = await controller.GetEmailsQuota(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var payload = Assert.IsType<PlanQuotaItemResponse>(ok.Value);
        Assert.Equal(200, payload.Limit);
        Assert.Equal(0, payload.Current);
    }

    [Fact]
    public async Task GetArchivesLimit_ReturnsOk()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var userId = Guid.NewGuid();
        var user = CreateUser(userId);
        var org = CreateOrganization(Guid.NewGuid(), userId, user);
        db.Users.Add(user);
        db.Organizations.Add(org);
        db.GeneratedDocuments.Add(CreateDocument(org.Id, DateTime.UtcNow.AddDays(-400)));
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        SetAuthenticatedUser(controller, userId);

        var result = await controller.GetArchivesLimit(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var payload = Assert.IsType<PlanArchiveLimitResponse>(ok.Value);
        Assert.Equal(1, payload.RetentionYears);
        Assert.Equal(1, payload.ExpiredDocumentsCount);
    }

    [Fact]
    public async Task GetDonorsSearchLimits_ReturnsOk()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var userId = Guid.NewGuid();
        var user = CreateUser(userId);
        var org = CreateOrganization(Guid.NewGuid(), userId, user);
        db.Users.Add(user);
        db.Organizations.Add(org);
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        SetAuthenticatedUser(controller, userId);

        var result = await controller.GetDonorsSearchLimits(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var payload = Assert.IsType<PlanDonorsSearchLimitsResponse>(ok.Value);
        Assert.Equal(10, payload.MonthlySearchLimit.Limit);
        Assert.Equal(0.1m, payload.DonorsSearchCost);
        Assert.Equal(2.5m, payload.DonorsDetailCost);
    }

    [Fact]
    public async Task GetArchiveStatus_ReturnsRequiresAction_WhenExpiredDocumentsExist()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var userId = Guid.NewGuid();
        var user = CreateUser(userId);
        var org = CreateOrganization(Guid.NewGuid(), userId, user);
        db.Users.Add(user);
        db.Organizations.Add(org);
        db.GeneratedDocuments.Add(CreateDocument(org.Id, DateTime.UtcNow.AddDays(-400)));
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        SetAuthenticatedUser(controller, userId);

        var result = await controller.GetArchiveStatus(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var payload = Assert.IsType<ArchiveStatusResponse>(ok.Value);
        Assert.True(payload.RequiresAction);
        Assert.Equal(1, payload.ExpiredDocumentsCount);
    }

    [Fact]
    public async Task ConfirmAndPurge_ReturnsOk_AndDeletesDocuments()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var userId = Guid.NewGuid();
        var user = CreateUser(userId);
        var org = CreateOrganization(Guid.NewGuid(), userId, user);
        db.Users.Add(user);
        db.Organizations.Add(org);
        db.GeneratedDocuments.Add(CreateDocument(org.Id, DateTime.UtcNow.AddDays(-400)));
        await db.SaveChangesAsync();

        var store = new ArchivePurgeConfirmationStore();
        var controller = CreateController(db, store: store);
        SetAuthenticatedUser(controller, userId);

        var confirmResult = await controller.ConfirmArchivePurge(CancellationToken.None);
        var confirmOk = Assert.IsType<OkObjectResult>(confirmResult);
        var confirm = Assert.IsType<ArchiveConfirmResponse>(confirmOk.Value);

        var purgeResult = await controller.PurgeArchive(
            new ArchivePurgeRequest { ConfirmationToken = confirm.ConfirmationToken },
            CancellationToken.None);

        var purgeOk = Assert.IsType<OkObjectResult>(purgeResult);
        var purge = Assert.IsType<ArchivePurgeResponse>(purgeOk.Value);
        Assert.Equal(1, purge.DeletedCount);
        Assert.Empty(db.GeneratedDocuments);
    }

    [Fact]
    public async Task PurgeArchive_ReturnsBadRequest_WithoutConfirmation()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var userId = Guid.NewGuid();
        var user = CreateUser(userId);
        var org = CreateOrganization(Guid.NewGuid(), userId, user);
        db.Users.Add(user);
        db.Organizations.Add(org);
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        SetAuthenticatedUser(controller, userId);

        var result = await controller.PurgeArchive(
            new ArchivePurgeRequest { ConfirmationToken = Guid.NewGuid() },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Upgrade_ReturnsOk_WithMockResponse()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var userId = Guid.NewGuid();
        var user = CreateUser(userId);
        var org = CreateOrganization(Guid.NewGuid(), userId, user);
        db.Users.Add(user);
        db.Organizations.Add(org);
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        SetAuthenticatedUser(controller, userId);

        var result = await controller.Upgrade(
            new PlanUpgradeRequest { TargetPlan = "Premium" },
            CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        var payload = Assert.IsType<PlanUpgradeResponse>(ok.Value);
        Assert.True(payload.IsMock);
        Assert.Equal(PlanTypes.Premium, payload.CurrentPlan);
    }

    [Fact]
    public async Task Upgrade_ReturnsBadRequest_WhenTargetIsFree()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var userId = Guid.NewGuid();
        var user = CreateUser(userId);
        var org = CreateOrganization(Guid.NewGuid(), userId, user);
        db.Users.Add(user);
        db.Organizations.Add(org);
        await db.SaveChangesAsync();

        var controller = CreateController(db);
        SetAuthenticatedUser(controller, userId);

        var result = await controller.Upgrade(
            new PlanUpgradeRequest { TargetPlan = PlanTypes.Free },
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }
}
