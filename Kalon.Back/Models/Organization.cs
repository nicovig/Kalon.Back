using System.ComponentModel.DataAnnotations;

namespace Kalon.Back.Models;

public class Organization
{
    [Key]
    public Guid Id { get; set; }

    [Required]
    public string Name { get; set; } = string.Empty;

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string? Country { get; set; }

    [Required]
    [MaxLength(255)]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;

    public string? Phone { get; set; }

    public string? Website { get; set; }

    [Required]
    public Guid UserId { get; set; }

    public User User { get; set; }

    [Required]
    public string RNA { get; set; } = string.Empty;

    public string SIRET { get; set; } = string.Empty;

    public string FiscalStatus { get; set; } = string.Empty;

    [Required]
    public ReceiptFrequency DefaultReceiptFrequency { get; set; } = ReceiptFrequency.Annually;

    public DateTime CreatedAt { get; set; }

    public string? SenderEmail { get; set; }
    public string? SenderName { get; set; }

    // navigation Logo - null si pas encore uploadé
    public OrganizationLogo? Logo { get; set; }

    public ContactStatusSettings? ContactStatusSettings { get; set; }

    // description libre de l'association - utilisée par l'IA pour contextualiser
    public string? Description { get; set; }

    // année de création - ex: 1994
    public int? FoundedYear { get; set; }

    // secteur d'activité principal
    // "humanitaire" | "sportif" | "culturel" | "médical" | "éducatif" | "environnemental" | "autre"
    public string? ActivitySector { get; set; }

    // description du public cible - ex: "parrains et marraines de 40 à 70 ans"
    public string? AudienceDescription { get; set; }

    public List<string> SendingPreferences { get; set; } = ["message", "tax_receipt", "payment_attestation", "membership_certificate"];

    public string ContactLinkingMode { get; set; } = ContactLinkingModes.None;

    public string? ContactLinkingNote { get; set; }

    public string CachedPlan { get; set; } = PlanTypes.Free;
    public DateTime? CachedPlanUpdatedAt { get; set; }

    // navigation collections
    public ICollection<Contact> Contacts { get; set; } = new List<Contact>();
    public ICollection<EmailTemplate> EmailTemplates { get; set; } = new List<EmailTemplate>();
    public ICollection<MailLog> MailLogs { get; set; } = new List<MailLog>();
    public ICollection<GeneratedDocument> GeneratedDocuments { get; set; } = new List<GeneratedDocument>();
    public ICollection<ContentBlock> ContentBlocks { get; set; } = new List<ContentBlock>();
    public ICollection<Tag> Tags { get; set; } = new List<Tag>();
}

public enum ReceiptFrequency
{
    Monthly,
    Quarterly,
    HalfYearly,
    Annually,
    OneTime,
}

public static class PlanTypes
{
    public const string Free = "Free";
    public const string Basic = "Basic";
    public const string Premium = "Premium";

    public static readonly IReadOnlyList<string> All =
    [
        Free,
        Basic,
        Premium
    ];

    public static bool IsValid(string? value) =>
        value is not null && All.Contains(value);

    public static bool IsFree(string? value) =>
        string.Equals(Normalize(value), Free, StringComparison.Ordinal);

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Free;

        if (string.Equals(value, Free, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "Gratuit", StringComparison.OrdinalIgnoreCase))
            return Free;
        if (string.Equals(value, Basic, StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "Pro", StringComparison.OrdinalIgnoreCase))
            return Basic;
        if (string.Equals(value, Premium, StringComparison.OrdinalIgnoreCase))
            return Premium;

        return Free;
    }
}

public static class FiscalStatus
{
    public const string GeneralInterest  = "general_interest";  // réduction IR 66% - Cerfa 11580
    public const string PublicUtility    = "public_utility";    // réduction IR 66% - Cerfa 11580
    public const string AidOrganization  = "aid_organization";  // réduction IR 75% - loi Coluche

    public static readonly IReadOnlyList<string> All = new[]
    {
        GeneralInterest,
        PublicUtility,
        AidOrganization
    };

    public static bool IsValid(string? value) =>
        value is not null && All.Contains(value);
}

public static class ContactLinkingModes
{
    public const string None = "none";
    public const string SameId = "same_id";
    public const string SameAddress = "same_address";
    public const string Manual = "manual";

    public static readonly IReadOnlyList<string> All =
    [
        None,
        SameId,
        SameAddress,
        Manual
    ];

    public static bool IsValid(string? value) =>
        value is not null && All.Contains(value);

    public static bool IsEnabled(string? value) =>
        IsValid(value) && value != None;
}