using Kalon.Back.Data;
using Kalon.Back.DTOs;
using Kalon.Back.Models;
using Microsoft.EntityFrameworkCore;

namespace Kalon.Back.Services;

public interface IPlanQuotaService
{
    Task<PlanQuotaStatusResponse> GetQuotaStatusAsync(Guid organizationId, CancellationToken cancellationToken = default);
    Task<PlanQuotaItemResponse> GetEmailsQuotaAsync(Guid organizationId, CancellationToken cancellationToken = default);
    Task<PlanArchiveLimitResponse> GetArchivesLimitAsync(Guid organizationId, CancellationToken cancellationToken = default);
    Task<PlanDonorsSearchLimitsResponse> GetDonorsSearchLimitsAsync(Guid organizationId, CancellationToken cancellationToken = default);
    Task<ArchiveStatusResponse> GetArchiveStatusAsync(Guid organizationId, CancellationToken cancellationToken = default);
    Task<ArchiveConfirmResponse> ConfirmArchivePurgeAsync(Guid organizationId, CancellationToken cancellationToken = default);
    Task<ArchivePurgeResponse> PurgeExpiredDocumentsAsync(Guid organizationId, Guid confirmationToken, CancellationToken cancellationToken = default);
    Task<PlanUpgradeResponse> UpgradePlanAsync(Guid organizationId, string targetPlan, CancellationToken cancellationToken = default);
}

public class PlanQuotaService(
    ApplicationDbContext db,
    IPlanService planService,
    IQuotaService quotaService,
    IArchivePurgeConfirmationStore confirmationStore) : IPlanQuotaService
{
    private static readonly TimeSpan ConfirmationTtl = TimeSpan.FromMinutes(15);

    public async Task<PlanQuotaStatusResponse> GetQuotaStatusAsync(
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        var plan = PlanTypes.Normalize(planService.PlanName);

        var contactsCurrent = await db.Contacts
            .CountAsync(c => c.OrganizationId == organizationId && !c.IsOut, cancellationToken);
        var emails = await GetEmailsQuotaAsync(organizationId, cancellationToken);
        var documentsCurrent = await quotaService.GetCurrentCountAsync(organizationId, QuotaTypes.Documents);
        var archives = await GetArchivesLimitAsync(organizationId, cancellationToken);
        var donorsSearch = await GetDonorsSearchLimitsAsync(organizationId, cancellationToken);

        return new PlanQuotaStatusResponse
        {
            Plan = plan,
            Contacts = BuildItem(contactsCurrent, planService.MaxContacts),
            Emails = emails,
            Documents = BuildItem(documentsCurrent, planService.MaxDocumentsAnnual),
            Archives = archives,
            DonorsSearch = donorsSearch,
            MailAiEnabled = planService.IaMailEnabled
        };
    }

    public async Task<PlanQuotaItemResponse> GetEmailsQuotaAsync(
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        var current = await quotaService.GetCurrentCountAsync(organizationId, QuotaTypes.Emails);
        return BuildItem(current, planService.MaxEmailsAnnual);
    }

    public async Task<PlanArchiveLimitResponse> GetArchivesLimitAsync(
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        var retentionYears = planService.ArchivesAnnual;
        var unlimited = !retentionYears.HasValue || retentionYears.Value <= 0;
        var retentionDays = unlimited ? 0 : retentionYears!.Value * 365;
        var cutoff = unlimited ? DateTime.UtcNow : DateTime.UtcNow.AddDays(-retentionDays);

        var totalDocuments = await db.GeneratedDocuments
            .CountAsync(d => d.OrganizationId == organizationId, cancellationToken);

        var expiredDocuments = unlimited
            ? 0
            : await db.GeneratedDocuments
                .CountAsync(d => d.OrganizationId == organizationId && d.CreatedAt < cutoff, cancellationToken);

        return new PlanArchiveLimitResponse
        {
            RetentionYears = unlimited ? null : retentionYears,
            RetentionDays = retentionDays,
            IsUnlimited = unlimited,
            TotalDocumentsCount = totalDocuments,
            ExpiredDocumentsCount = expiredDocuments
        };
    }

    public async Task<PlanDonorsSearchLimitsResponse> GetDonorsSearchLimitsAsync(
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        var current = await quotaService.GetCurrentCountAsync(organizationId, QuotaTypes.DonorsSearchMonthlyLimit);
        return new PlanDonorsSearchLimitsResponse
        {
            MonthlySearchLimit = BuildItem(current, planService.DonorsSearchCountLimit),
            DonorsSearchCost = planService.SearchQueryCost,
            DonorsDetailCost = planService.SearchDetailCost
        };
    }

    public async Task<ArchiveStatusResponse> GetArchiveStatusAsync(
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        var retentionYears = planService.ArchivesAnnual;
        if (!retentionYears.HasValue || retentionYears.Value <= 0)
        {
            return new ArchiveStatusResponse
            {
                Applies = false,
                Message = "L'archivage illimité est inclus dans votre plan. Aucune suppression automatique.",
                RetentionDays = 0,
                CutoffDate = DateTime.UtcNow,
                ExpiredDocumentsCount = 0,
                RequiresAction = false
            };
        }

        var retentionDays = retentionYears.Value * 365;
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);

        var expired = await db.GeneratedDocuments
            .AsNoTracking()
            .Where(d => d.OrganizationId == organizationId && d.CreatedAt < cutoff)
            .OrderBy(d => d.CreatedAt)
            .Select(d => new ArchiveDocumentSummary
            {
                Id = d.Id,
                DocumentType = d.DocumentType,
                OrderNumber = d.OrderNumber,
                CreatedAt = d.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var requiresAction = expired.Count > 0;
        var yearsLabel = retentionYears.Value == 1 ? "un an" : $"{retentionYears.Value} ans";
        return new ArchiveStatusResponse
        {
            Applies = true,
            Message = requiresAction
                ? $"Vos documents de plus de {yearsLabel} ({expired.Count}) doivent être supprimés. Confirmez puis validez la suppression."
                : $"Aucun document de plus de {yearsLabel} à supprimer pour le moment.",
            RetentionDays = retentionDays,
            CutoffDate = cutoff,
            ExpiredDocumentsCount = expired.Count,
            RequiresAction = requiresAction,
            ExpiredDocuments = expired
        };
    }

    public async Task<ArchiveConfirmResponse> ConfirmArchivePurgeAsync(
        Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        var status = await GetArchiveStatusAsync(organizationId, cancellationToken);
        if (!status.Applies)
            throw new InvalidOperationException("La suppression d'archives ne s'applique pas à votre plan.");
        if (!status.RequiresAction)
            throw new InvalidOperationException("Aucun document expiré à supprimer.");

        var token = confirmationStore.Create(organizationId, status.ExpiredDocumentsCount, ConfirmationTtl);
        return new ArchiveConfirmResponse
        {
            ConfirmationToken = token,
            ExpiresAt = DateTime.UtcNow.Add(ConfirmationTtl),
            DocumentsToDelete = status.ExpiredDocumentsCount,
            Message = "Confirmation enregistrée. Appelez l'endpoint de suppression avec ce token sous 15 minutes."
        };
    }

    public async Task<ArchivePurgeResponse> PurgeExpiredDocumentsAsync(
        Guid organizationId,
        Guid confirmationToken,
        CancellationToken cancellationToken = default)
    {
        if (!confirmationStore.TryConsume(organizationId, confirmationToken, out _))
            throw new InvalidOperationException("Confirmation invalide ou expirée. Relancez la confirmation.");

        var retentionYears = planService.ArchivesAnnual;
        if (!retentionYears.HasValue || retentionYears.Value <= 0)
            throw new InvalidOperationException("La suppression d'archives ne s'applique pas à votre plan.");

        var cutoff = DateTime.UtcNow.AddDays(-(retentionYears.Value * 365));
        var expired = await db.GeneratedDocuments
            .Where(d => d.OrganizationId == organizationId && d.CreatedAt < cutoff)
            .ToListAsync(cancellationToken);

        foreach (var document in expired)
        {
            if (!string.IsNullOrWhiteSpace(document.PdfPath) && File.Exists(document.PdfPath))
            {
                try { File.Delete(document.PdfPath); }
                catch { }
            }
        }

        db.GeneratedDocuments.RemoveRange(expired);
        await db.SaveChangesAsync(cancellationToken);

        var yearsLabel = retentionYears.Value == 1 ? "un an" : $"{retentionYears.Value} ans";
        return new ArchivePurgeResponse
        {
            DeletedCount = expired.Count,
            Message = $"{expired.Count} document(s) de plus de {yearsLabel} ont été supprimés."
        };
    }

    public async Task<PlanUpgradeResponse> UpgradePlanAsync(
        Guid organizationId,
        string targetPlan,
        CancellationToken cancellationToken = default)
    {
        var normalizedTarget = PlanTypes.Normalize(targetPlan);
        if (normalizedTarget == PlanTypes.Free)
            throw new InvalidOperationException("Le plan cible doit être Basic ou Premium.");

        var organization = await db.Organizations
            .FirstOrDefaultAsync(o => o.Id == organizationId, cancellationToken)
            ?? throw new InvalidOperationException("Organisation introuvable.");

        var previous = PlanTypes.Normalize(organization.CachedPlan);
        organization.CachedPlan = normalizedTarget;
        organization.CachedPlanUpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        return new PlanUpgradeResponse
        {
            PreviousPlan = previous,
            CurrentPlan = normalizedTarget,
            IsMock = true,
            Message = "Upgrade mock effectué. L'appel Meran sera branché ultérieurement. Reconnectez-vous pour rafraîchir le JWT."
        };
    }

    private static PlanQuotaItemResponse BuildItem(int current, int? limit)
    {
        if (!limit.HasValue)
        {
            return new PlanQuotaItemResponse
            {
                Current = current,
                Limit = null,
                IsUnlimited = true,
                IsExceeded = false,
                Remaining = null
            };
        }

        var capped = limit.Value;
        return new PlanQuotaItemResponse
        {
            Current = current,
            Limit = capped,
            IsUnlimited = false,
            IsExceeded = current >= capped,
            Remaining = Math.Max(0, capped - current)
        };
    }
}
