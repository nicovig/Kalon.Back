using System.Security.Claims;
using Kalon.Back.DTOs;
using Kalon.Back.Services;
using Kalon.Back.Services.OrganizationAccess;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kalon.Back.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "organization_master")]
public class PlanController(
    IPlanQuotaService planQuotaService,
    IUserOrganizationAccessService userOrganizationAccess) : ControllerBase
{
    [HttpGet("quotas")]
    [ProducesResponseType(typeof(PlanQuotaStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetQuotas(CancellationToken cancellationToken)
    {
        var access = await ResolveOrganizationAccessAsync(cancellationToken);
        if (!access.Success)
            return access.Error!;

        var status = await planQuotaService.GetQuotaStatusAsync(access.OrganizationId, cancellationToken);
        return Ok(status);
    }

    [HttpGet("emails")]
    [ProducesResponseType(typeof(PlanQuotaItemResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetEmailsQuota(CancellationToken cancellationToken)
    {
        var access = await ResolveOrganizationAccessAsync(cancellationToken);
        if (!access.Success)
            return access.Error!;

        var status = await planQuotaService.GetEmailsQuotaAsync(access.OrganizationId, cancellationToken);
        return Ok(status);
    }

    [HttpGet("archives/limit")]
    [ProducesResponseType(typeof(PlanArchiveLimitResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetArchivesLimit(CancellationToken cancellationToken)
    {
        var access = await ResolveOrganizationAccessAsync(cancellationToken);
        if (!access.Success)
            return access.Error!;

        var status = await planQuotaService.GetArchivesLimitAsync(access.OrganizationId, cancellationToken);
        return Ok(status);
    }

    [HttpGet("donors-search")]
    [ProducesResponseType(typeof(PlanDonorsSearchLimitsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetDonorsSearchLimits(CancellationToken cancellationToken)
    {
        var access = await ResolveOrganizationAccessAsync(cancellationToken);
        if (!access.Success)
            return access.Error!;

        var status = await planQuotaService.GetDonorsSearchLimitsAsync(access.OrganizationId, cancellationToken);
        return Ok(status);
    }

    [HttpGet("archive")]
    [ProducesResponseType(typeof(ArchiveStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetArchiveStatus(CancellationToken cancellationToken)
    {
        var access = await ResolveOrganizationAccessAsync(cancellationToken);
        if (!access.Success)
            return access.Error!;

        var status = await planQuotaService.GetArchiveStatusAsync(access.OrganizationId, cancellationToken);
        return Ok(status);
    }

    [HttpPost("archive/confirm")]
    [ProducesResponseType(typeof(ArchiveConfirmResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ConfirmArchivePurge(CancellationToken cancellationToken)
    {
        var access = await ResolveOrganizationAccessAsync(cancellationToken);
        if (!access.Success)
            return access.Error!;

        try
        {
            var result = await planQuotaService.ConfirmArchivePurgeAsync(access.OrganizationId, cancellationToken);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ApiMessageResponse { Message = ex.Message });
        }
    }

    [HttpPost("archive/purge")]
    [ProducesResponseType(typeof(ArchivePurgeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PurgeArchive(
        [FromBody] ArchivePurgeRequest request,
        CancellationToken cancellationToken)
    {
        var access = await ResolveOrganizationAccessAsync(cancellationToken);
        if (!access.Success)
            return access.Error!;

        if (request.ConfirmationToken == Guid.Empty)
            return BadRequest(new ApiMessageResponse { Message = "ConfirmationToken is required." });

        try
        {
            var result = await planQuotaService.PurgeExpiredDocumentsAsync(
                access.OrganizationId,
                request.ConfirmationToken,
                cancellationToken);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ApiMessageResponse { Message = ex.Message });
        }
    }

    [HttpPost("upgrade")]
    [ProducesResponseType(typeof(PlanUpgradeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Upgrade(
        [FromBody] PlanUpgradeRequest request,
        CancellationToken cancellationToken)
    {
        var access = await ResolveOrganizationAccessAsync(cancellationToken);
        if (!access.Success)
            return access.Error!;

        if (string.IsNullOrWhiteSpace(request.TargetPlan))
            return BadRequest(new ApiMessageResponse { Message = "TargetPlan is required." });

        try
        {
            var result = await planQuotaService.UpgradePlanAsync(
                access.OrganizationId,
                request.TargetPlan,
                cancellationToken);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new ApiMessageResponse { Message = ex.Message });
        }
    }

    private async Task<OrganizationAccessActionResult> ResolveOrganizationAccessAsync(
        CancellationToken cancellationToken)
    {
        var userId = ResolveUserIdFromJwt();
        if (userId is null)
            return new OrganizationAccessActionResult(false, Guid.Empty,
                BadRequest(new ApiMessageResponse { Message = "userId is required." }));

        var access = await userOrganizationAccess.ResolveAsync(userId.Value, cancellationToken);
        return access.ToActionResult();
    }

    private Guid? ResolveUserIdFromJwt()
    {
        var principal = HttpContext?.User;
        if (principal is null)
            return null;

        var claimValue = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                         ?? principal.FindFirstValue("sub");
        return Guid.TryParse(claimValue, out var parsed) ? parsed : null;
    }
}
