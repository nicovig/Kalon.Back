namespace Kalon.Back.DTOs;

public class PlanQuotaStatusResponse
{
    public string Plan { get; set; } = string.Empty;
    public PlanQuotaItemResponse Contacts { get; set; } = new();
    public PlanQuotaItemResponse Emails { get; set; } = new();
    public PlanQuotaItemResponse Documents { get; set; } = new();
    public PlanArchiveLimitResponse Archives { get; set; } = new();
    public PlanDonorsSearchLimitsResponse DonorsSearch { get; set; } = new();
    public bool MailAiEnabled { get; set; }
}

public class PlanQuotaItemResponse
{
    public int Current { get; set; }
    public int? Limit { get; set; }
    public bool IsUnlimited { get; set; }
    public bool IsExceeded { get; set; }
    public int? Remaining { get; set; }
}

public class PlanArchiveLimitResponse
{
    public int? RetentionYears { get; set; }
    public int RetentionDays { get; set; }
    public bool IsUnlimited { get; set; }
    public int TotalDocumentsCount { get; set; }
    public int ExpiredDocumentsCount { get; set; }
}

public class PlanDonorsSearchLimitsResponse
{
    public PlanQuotaItemResponse MonthlySearchLimit { get; set; } = new();
    public decimal DonorsSearchCost { get; set; }
    public decimal DonorsDetailCost { get; set; }
}

public class ArchiveStatusResponse
{
    public bool Applies { get; set; }
    public string Message { get; set; } = string.Empty;
    public int RetentionDays { get; set; }
    public DateTime CutoffDate { get; set; }
    public int ExpiredDocumentsCount { get; set; }
    public bool RequiresAction { get; set; }
    public List<ArchiveDocumentSummary> ExpiredDocuments { get; set; } = [];
}

public class ArchiveDocumentSummary
{
    public Guid Id { get; set; }
    public string DocumentType { get; set; } = string.Empty;
    public string? OrderNumber { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ArchiveConfirmResponse
{
    public Guid ConfirmationToken { get; set; }
    public DateTime ExpiresAt { get; set; }
    public int DocumentsToDelete { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class ArchivePurgeRequest
{
    public Guid ConfirmationToken { get; set; }
}

public class ArchivePurgeResponse
{
    public int DeletedCount { get; set; }
    public string Message { get; set; } = string.Empty;
}

public class PlanUpgradeRequest
{
    public string TargetPlan { get; set; } = string.Empty;
}

public class PlanUpgradeResponse
{
    public string PreviousPlan { get; set; } = string.Empty;
    public string CurrentPlan { get; set; } = string.Empty;
    public bool IsMock { get; set; } = true;
    public string Message { get; set; } = string.Empty;
}
