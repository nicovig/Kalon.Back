using Hangfire;
using Hangfire.PostgreSql;
using Kalon.Back.Configuration;
using Kalon.Back.Data;
using Kalon.Back.Jobs;
using Kalon.Back.Middleware;
using Kalon.Back.Services;
using Kalon.Back.Services.Mail;
using Kalon.Back.Services.OrganizationAccess;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using QuestPDF.Infrastructure;
using System.Text;

QuestPDF.Settings.License = LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<PasswordOptions>(builder.Configuration.GetSection("Password"));
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.Section));
builder.Services.AddScoped<IPasswordService, PasswordService>();
builder.Services.AddScoped<IUserPasswordService, UserPasswordService>();
builder.Services.AddScoped<IPasswordResetService, PasswordResetService>();
builder.Services.Configure<PasswordResetOptions>(builder.Configuration.GetSection(PasswordResetOptions.Section));
builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
builder.Services.AddScoped<IUserOrganizationAccessService, UserOrganizationAccessService>();
builder.Services.AddScoped<INotificationDashboardService, NotificationDashboardService>();
builder.Services.AddScoped<IDonationService, DonationService>();
builder.Services.AddScoped<ITagService, TagService>();
builder.Services.AddScoped<IDocumentGeneratorService, DocumentGeneratorService>();
builder.Services.AddScoped<IVariableResolverService, VariableResolverService>();
builder.Services.AddScoped<ISendingService, SendingService>();
builder.Services.AddScoped<IAiMailGeneratorService, AiMailGeneratorService>();
builder.Services.AddScoped<IQuotaService, QuotaService>();
builder.Services.AddScoped<IPlanService, PlanService>();
builder.Services.AddSingleton<IArchivePurgeConfirmationStore, ArchivePurgeConfirmationStore>();
builder.Services.AddScoped<IPlanQuotaService, PlanQuotaService>();
builder.Services.AddScoped<ISearchCreditService, SearchCreditService>();
builder.Services.AddScoped<GrantMonthlySearchCreditsJob>();
builder.Services.AddScoped<IAdminOnboardingService, AdminOnboardingService>();
builder.Services.AddScoped<IOnboardingMailService, OnboardingMailService>();

builder.Services.Configure<AdminOptions>(builder.Configuration.GetSection(AdminOptions.Section));
builder.Services.Configure<AnthropicOptions>(builder.Configuration.GetSection(AnthropicOptions.Section));
builder.Services.Configure<BrevoOptions>(builder.Configuration.GetSection(BrevoOptions.Section));
builder.Services.Configure<MeranOptions>(builder.Configuration.GetSection(MeranOptions.Section));
builder.Services.Configure<PlanOptions>(builder.Configuration.GetSection(PlanOptions.Section));
builder.Services.Configure<SocieteComOptions>(builder.Configuration.GetSection(SocieteComOptions.Section));

builder.Services.AddScoped<IMailService, MailService>();

builder.Services.AddHttpClient("MeranOAuth", client =>
{
    client.Timeout = TimeSpan.FromSeconds(60);
});
builder.Services.AddSingleton<IMeranTokenProvider, MeranTokenProvider>();
builder.Services.AddHttpClient<MeranClient>();
builder.Services.AddHttpClient<ISocieteComService, SocieteComService>();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.EnableAnnotations();
});

var jwtOptions = builder.Configuration.GetSection(JwtOptions.Section).Get<JwtOptions>()
    ?? throw new InvalidOperationException("Jwt configuration is missing.");
if (string.IsNullOrWhiteSpace(jwtOptions.SigningKey))
    throw new InvalidOperationException("Jwt:SigningKey is required.");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? new[]
        {
            "http://localhost:4300",
            "https://localhost:4300"
        };
        var normalizedAllowedOrigins = new List<string>(allowedOrigins);
        if (!normalizedAllowedOrigins.Contains("http://localhost:4300"))
            normalizedAllowedOrigins.Add("http://localhost:4300");
        if (!normalizedAllowedOrigins.Contains("https://localhost:4300"))
            normalizedAllowedOrigins.Add("https://localhost:4300");

        policy.WithOrigins(normalizedAllowedOrigins.ToArray())
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});


var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string not found.");
var usePostgres = connectionString.Contains("Host=", StringComparison.OrdinalIgnoreCase);
builder.Services.AddDbContext<ApplicationDbContext>(options =>
{
    if (usePostgres)
    {
        options.UseNpgsql(connectionString);
    }
    else
    {
        options.UseSqlServer(connectionString);
    }
});

if (usePostgres)
{
    builder.Services.AddHangfire(config =>
        config.UsePostgreSqlStorage(options =>
            options.UseNpgsqlConnection(connectionString)));
    builder.Services.AddHangfireServer();
}

builder.Services.AddHttpContextAccessor();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    dbContext.Database.Migrate();
}

app.UseMiddleware<InsufficientSearchCreditsExceptionMiddleware>();

app.UseHttpsRedirection();

app.UseCors();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

if (usePostgres)
{
    var recurringJobs = app.Services.GetRequiredService<IRecurringJobManager>();
    recurringJobs.AddOrUpdate<GrantMonthlySearchCreditsJob>(
        "grant-monthly-search-credits",
        job => job.ExecuteAsync(),
        Cron.Monthly(1));
}

app.Run();
