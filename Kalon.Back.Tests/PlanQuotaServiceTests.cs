using Kalon.Back.Data;
using Kalon.Back.Models;
using Kalon.Back.Services;
using Microsoft.EntityFrameworkCore;

namespace Kalon.Back.Tests;

public class PlanQuotaServiceTests
{
    private sealed class FakePlanService : IPlanService
    {
        public string PlanName { get; set; } = PlanTypes.Free;
        public int? MaxContacts { get; set; }
        public int? MaxEmailsAnnual { get; set; }
        public int? MaxDocumentsAnnual { get; set; }
        public int? ArchivesAnnual { get; set; }
        public int? DonorsSearchCountLimit { get; set; }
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

    private static Organization CreateOrganization(Guid id, string plan = PlanTypes.Free) => new()
    {
        Id = id,
        Name = "Org",
        Email = "org@test.local",
        UserId = Guid.NewGuid(),
        RNA = "W1",
        SIRET = "1",
        FiscalStatus = FiscalStatus.GeneralInterest,
        DefaultReceiptFrequency = ReceiptFrequency.Annually,
        CreatedAt = DateTime.UtcNow.AddYears(-2),
        CachedPlan = plan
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

    private static Contact CreateContact(Guid orgId, bool isOut = false) => new()
    {
        Id = Guid.NewGuid(),
        OrganizationId = orgId,
        Firstname = "A",
        Lastname = "B",
        IsOut = isOut,
        CreatedAt = DateTime.UtcNow
    };

    private static FakePlanService CreateFreePlanFromMeran() => new()
    {
        PlanName = PlanTypes.Free,
        MaxContacts = 200,
        MaxEmailsAnnual = 200,
        MaxDocumentsAnnual = 200,
        ArchivesAnnual = 1,
        DonorsSearchCountLimit = 10,
        SearchQueryCost = 0.1m,
        SearchDetailCost = 2.5m
    };

    private static PlanQuotaService CreateService(
        ApplicationDbContext db,
        FakePlanService plan,
        IArchivePurgeConfirmationStore? store = null) =>
        new(db, plan, new QuotaService(db), store ?? new ArchivePurgeConfirmationStore());

    [Fact]
    public async Task GetQuotaStatusAsync_UsesLimitsFromMeranFeatures()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId));
        db.Contacts.AddRange(CreateContact(orgId), CreateContact(orgId), CreateContact(orgId, isOut: true));
        db.QuotaUsages.Add(new QuotaUsage
        {
            Id = Guid.NewGuid(),
            OrganizationId = orgId,
            QuotaType = QuotaTypes.Emails,
            Period = QuotaTypes.GetPeriod(QuotaTypes.Emails),
            Count = 50,
            LastUpdatedAt = DateTime.UtcNow
        });
        db.QuotaUsages.Add(new QuotaUsage
        {
            Id = Guid.NewGuid(),
            OrganizationId = orgId,
            QuotaType = QuotaTypes.Documents,
            Period = QuotaTypes.GetPeriod(QuotaTypes.Documents),
            Count = 200,
            LastUpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var service = CreateService(db, CreateFreePlanFromMeran());
        var status = await service.GetQuotaStatusAsync(orgId);

        Assert.Equal(PlanTypes.Free, status.Plan);
        Assert.Equal(2, status.Contacts.Current);
        Assert.Equal(200, status.Contacts.Limit);
        Assert.Equal(50, status.Emails.Current);
        Assert.Equal(200, status.Emails.Limit);
        Assert.Equal(200, status.Documents.Current);
        Assert.True(status.Documents.IsExceeded);
        Assert.Equal(0, status.Documents.Remaining);
        Assert.Equal(1, status.Archives.RetentionYears);
        Assert.Equal(10, status.DonorsSearch.MonthlySearchLimit.Limit);
        Assert.Equal(0.1m, status.DonorsSearch.DonorsSearchCost);
        Assert.Equal(2.5m, status.DonorsSearch.DonorsDetailCost);
    }

    [Fact]
    public async Task GetEmailsQuotaAsync_ReturnsCurrentAndMeranLimit()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId));
        db.QuotaUsages.Add(new QuotaUsage
        {
            Id = Guid.NewGuid(),
            OrganizationId = orgId,
            QuotaType = QuotaTypes.Emails,
            Period = QuotaTypes.GetPeriod(QuotaTypes.Emails),
            Count = 42,
            LastUpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var service = CreateService(db, CreateFreePlanFromMeran());
        var emails = await service.GetEmailsQuotaAsync(orgId);

        Assert.Equal(42, emails.Current);
        Assert.Equal(200, emails.Limit);
        Assert.Equal(158, emails.Remaining);
    }

    [Fact]
    public async Task GetArchivesLimitAsync_ReturnsRetentionFromMeran()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId));
        db.GeneratedDocuments.AddRange(
            CreateDocument(orgId, DateTime.UtcNow.AddDays(-400)),
            CreateDocument(orgId, DateTime.UtcNow.AddDays(-10)));
        await db.SaveChangesAsync();

        var service = CreateService(db, CreateFreePlanFromMeran());
        var archives = await service.GetArchivesLimitAsync(orgId);

        Assert.False(archives.IsUnlimited);
        Assert.Equal(1, archives.RetentionYears);
        Assert.Equal(365, archives.RetentionDays);
        Assert.Equal(2, archives.TotalDocumentsCount);
        Assert.Equal(1, archives.ExpiredDocumentsCount);
    }

    [Fact]
    public async Task GetDonorsSearchLimitsAsync_ReturnsMonthlyLimitAndCosts()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId));
        db.QuotaUsages.Add(new QuotaUsage
        {
            Id = Guid.NewGuid(),
            OrganizationId = orgId,
            QuotaType = QuotaTypes.DonorsSearchMonthlyLimit,
            Period = QuotaTypes.GetPeriod(QuotaTypes.DonorsSearchMonthlyLimit),
            Count = 3,
            LastUpdatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var service = CreateService(db, CreateFreePlanFromMeran());
        var donors = await service.GetDonorsSearchLimitsAsync(orgId);

        Assert.Equal(3, donors.MonthlySearchLimit.Current);
        Assert.Equal(10, donors.MonthlySearchLimit.Limit);
        Assert.Equal(7, donors.MonthlySearchLimit.Remaining);
        Assert.Equal(0.1m, donors.DonorsSearchCost);
        Assert.Equal(2.5m, donors.DonorsDetailCost);
    }

    [Fact]
    public async Task GetQuotaStatusAsync_MarksUnlimited_WhenMeranFeaturesHaveNoLimits()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId, PlanTypes.Basic));
        await db.SaveChangesAsync();

        var service = CreateService(db, new FakePlanService
        {
            PlanName = PlanTypes.Basic,
            MaxContacts = null,
            MaxEmailsAnnual = null,
            MaxDocumentsAnnual = null,
            ArchivesAnnual = null
        });
        var status = await service.GetQuotaStatusAsync(orgId);

        Assert.True(status.Contacts.IsUnlimited);
        Assert.True(status.Emails.IsUnlimited);
        Assert.True(status.Documents.IsUnlimited);
        Assert.Null(status.Contacts.Limit);
    }

    [Fact]
    public async Task GetArchiveStatusAsync_RequiresAction_WhenAnnualArchivesLimitAndExpiredDocumentsExist()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId));
        db.GeneratedDocuments.AddRange(
            CreateDocument(orgId, DateTime.UtcNow.AddDays(-400)),
            CreateDocument(orgId, DateTime.UtcNow.AddDays(-10)));
        await db.SaveChangesAsync();

        var service = CreateService(db, CreateFreePlanFromMeran());
        var status = await service.GetArchiveStatusAsync(orgId);

        Assert.True(status.Applies);
        Assert.True(status.RequiresAction);
        Assert.Equal(365, status.RetentionDays);
        Assert.Equal(1, status.ExpiredDocumentsCount);
        Assert.Contains("supprimés", status.Message);
    }

    [Fact]
    public async Task GetArchiveStatusAsync_DoesNotApply_WhenAnnualArchivesIsUnlimited()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId, PlanTypes.Premium));
        db.GeneratedDocuments.Add(CreateDocument(orgId, DateTime.UtcNow.AddDays(-400)));
        await db.SaveChangesAsync();

        var service = CreateService(db, new FakePlanService
        {
            PlanName = PlanTypes.Premium,
            ArchivesAnnual = null
        });
        var status = await service.GetArchiveStatusAsync(orgId);

        Assert.False(status.Applies);
        Assert.False(status.RequiresAction);
        Assert.Equal(0, status.ExpiredDocumentsCount);
    }

    [Fact]
    public async Task ConfirmAndPurge_DeletesOnlyExpiredDocuments()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId));
        var expired = CreateDocument(orgId, DateTime.UtcNow.AddDays(-400));
        var recent = CreateDocument(orgId, DateTime.UtcNow.AddDays(-10));
        db.GeneratedDocuments.AddRange(expired, recent);
        await db.SaveChangesAsync();

        var store = new ArchivePurgeConfirmationStore();
        var service = CreateService(db, CreateFreePlanFromMeran(), store);

        var confirm = await service.ConfirmArchivePurgeAsync(orgId);
        Assert.Equal(1, confirm.DocumentsToDelete);

        var purge = await service.PurgeExpiredDocumentsAsync(orgId, confirm.ConfirmationToken);
        Assert.Equal(1, purge.DeletedCount);

        var remaining = await db.GeneratedDocuments.ToListAsync();
        Assert.Single(remaining);
        Assert.Equal(recent.Id, remaining[0].Id);
    }

    [Fact]
    public async Task PurgeExpiredDocumentsAsync_Throws_WhenConfirmationMissing()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId));
        await db.SaveChangesAsync();

        var service = CreateService(db, CreateFreePlanFromMeran());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.PurgeExpiredDocumentsAsync(orgId, Guid.NewGuid()));
    }

    [Fact]
    public async Task ConfirmArchivePurgeAsync_Throws_WhenNothingToDelete()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId));
        await db.SaveChangesAsync();

        var service = CreateService(db, CreateFreePlanFromMeran());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ConfirmArchivePurgeAsync(orgId));
    }

    [Fact]
    public async Task UpgradePlanAsync_UpdatesCachedPlan_AsMock()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId));
        await db.SaveChangesAsync();

        var service = CreateService(db, CreateFreePlanFromMeran());
        var result = await service.UpgradePlanAsync(orgId, "Basic");

        Assert.True(result.IsMock);
        Assert.Equal(PlanTypes.Free, result.PreviousPlan);
        Assert.Equal(PlanTypes.Basic, result.CurrentPlan);

        var org = await db.Organizations.SingleAsync();
        Assert.Equal(PlanTypes.Basic, org.CachedPlan);
        Assert.NotNull(org.CachedPlanUpdatedAt);
    }

    [Fact]
    public async Task UpgradePlanAsync_Throws_WhenTargetIsFree()
    {
        using var db = CreateDbContext(Guid.NewGuid().ToString());
        var orgId = Guid.NewGuid();
        db.Organizations.Add(CreateOrganization(orgId));
        await db.SaveChangesAsync();

        var service = CreateService(db, CreateFreePlanFromMeran());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpgradePlanAsync(orgId, PlanTypes.Free));
    }
}
