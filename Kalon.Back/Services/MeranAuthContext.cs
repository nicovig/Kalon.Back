namespace Kalon.Back.Services;

public sealed class MeranAuthContext
{
    public MeranAuthContext(string baseUrl, string bearerToken)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new ArgumentException("BaseUrl is required.", nameof(baseUrl));
        if (string.IsNullOrWhiteSpace(bearerToken))
            throw new ArgumentException("BearerToken is required.", nameof(bearerToken));

        BaseUrl = baseUrl.TrimEnd('/');
        BearerToken = bearerToken;
    }

    public string BaseUrl { get; }
    public string BearerToken { get; }
}
