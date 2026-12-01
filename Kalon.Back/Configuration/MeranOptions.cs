namespace Kalon.Back.Configuration;

public class MeranOptions
{
    public const string Section = "Meran";

    public string BaseUrl { get; set; } = string.Empty;

    public Guid ApplicationId { get; set; }

    public string? TokenEndpoint { get; set; }

    public string? ClientSecret { get; set; }

    public string? Scope { get; set; }

    public string ApiClientToken { get; set; } = string.Empty;

    public Guid FreePlanId { get; set; }

    public Guid BasicPlanId { get; set; }

    public Guid PremiumPlanId { get; set; }
}

