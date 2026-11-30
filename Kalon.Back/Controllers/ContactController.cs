using Kalon.Back.Data;
using Kalon.Back.DTOs;
using Kalon.Back.Models;
using Kalon.Back.Services;
using Kalon.Back.Services.OrganizationAccess;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Kalon.Back.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "organization_master")]
public class ContactController(
    ApplicationDbContext dbContext,
    IUserOrganizationAccessService userOrganizationAccess,
    IPlanService planService,
    ITagService tagService) : ControllerBase
{
    private const int MAX_BULK_CREATE_ITEMS = 500;

    [HttpPost]
    [ProducesResponseType(typeof(ContactResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Create([FromBody] ContactCreateRequest request,
        CancellationToken cancellationToken)
    {
        var userId = ResolveUserIdFromJwt();
        if (userId is null)
            return BadRequest(new ApiMessageResponse { Message = "userId is required." });

        var access = await userOrganizationAccess.ResolveAsync(userId.Value, cancellationToken);
        var resolved = access.ToActionResult();
        if (!resolved.Success)
            return resolved.Error!;

        var organizationId = resolved.OrganizationId;

        var validationError = ValidateRequest(request);
        if (validationError is not null)
            return BadRequest(new ApiMessageResponse { Message = validationError });

        var maxContacts = planService.MaxContacts;
        if (maxContacts.HasValue)
        {
            var count = await dbContext.Contacts
                .CountAsync(c => c.OrganizationId == organizationId && !c.IsOut, cancellationToken);

            if (count >= maxContacts.Value)
                return StatusCode(403, new
                {
                    error = $"Limite de {maxContacts.Value} contacts atteinte sur le plan {planService.PlanName}.",
                    quotaType = QuotaTypes.Contacts,
                    current = count,
                    limit = maxContacts.Value,
                    canUpgrade = true
                });
        }

        var contact = new Contact
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            CreatedAt = DateTime.UtcNow
        };
        ApplyRequest(contact, request);

        var tagsError = await ApplyTagsAsync(contact, organizationId, request.TagIds, cancellationToken);
        if (tagsError is not null)
            return BadRequest(new ApiMessageResponse { Message = tagsError });

        var mainContactError = await ApplyMainContactAsync(
            contact,
            organizationId,
            request.MainContactId,
            cancellationToken);
        if (mainContactError is not null)
            return BadRequest(new ApiMessageResponse { Message = mainContactError });

        dbContext.Contacts.Add(contact);
        await dbContext.SaveChangesAsync(cancellationToken);

        var result = await ProjectContacts()
            .Where(c => c.OrganizationId == organizationId && c.Id == contact.Id)
            .FirstAsync(cancellationToken);

        return CreatedAtAction(nameof(GetById), new { id = contact.Id }, result);
    }

    [HttpPost("bulk")]
    [ProducesResponseType(typeof(ContactBulkCreateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateBulk([FromBody] ContactBulkCreateRequest request,
        CancellationToken cancellationToken)
    {
        var userId = ResolveUserIdFromJwt();
        if (userId is null)
            return BadRequest(new ApiMessageResponse { Message = "userId is required." });

        var access = await userOrganizationAccess.ResolveAsync(userId.Value, cancellationToken);
        var resolved = access.ToActionResult();
        if (!resolved.Success)
            return resolved.Error!;

        var organizationId = resolved.OrganizationId;

        if (request.Items.Count == 0)
            return BadRequest(new ApiMessageResponse { Message = "Items is required." });

        if (request.Items.Count > MAX_BULK_CREATE_ITEMS)
            return BadRequest(new ApiMessageResponse { Message = $"Maximum {MAX_BULK_CREATE_ITEMS} contacts per request." });

        for (var i = 0; i < request.Items.Count; i++)
        {
            var validationError = ValidateRequest(request.Items[i]);
            if (validationError is not null)
                return BadRequest(new ApiMessageResponse { Message = $"Item {i}: {validationError}" });
        }

        var maxContacts = planService.MaxContacts;
        if (maxContacts.HasValue)
        {
            var count = await dbContext.Contacts
                .CountAsync(c => c.OrganizationId == organizationId && !c.IsOut, cancellationToken);
            if (count + request.Items.Count > maxContacts.Value)
                return StatusCode(403, new
                {
                    error = $"Limite de {maxContacts.Value} contacts atteinte sur le plan {planService.PlanName}.",
                    quotaType = QuotaTypes.Contacts,
                    current = count,
                    limit = maxContacts.Value,
                    canUpgrade = true
                });
        }

        var createdIds = new List<Guid>(request.Items.Count);
        foreach (var item in request.Items)
        {
            var contact = new Contact
            {
                Id = Guid.NewGuid(),
                OrganizationId = organizationId,
                CreatedAt = DateTime.UtcNow
            };
            ApplyRequest(contact, item);
            var tagsError = await ApplyTagsAsync(contact, organizationId, item.TagIds, cancellationToken);
            if (tagsError is not null)
                return BadRequest(new ApiMessageResponse { Message = tagsError });
            var mainContactError = await ApplyMainContactAsync(
                contact,
                organizationId,
                item.MainContactId,
                cancellationToken);
            if (mainContactError is not null)
                return BadRequest(new ApiMessageResponse { Message = mainContactError });
            createdIds.Add(contact.Id);
            dbContext.Contacts.Add(contact);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return Ok(new ContactBulkCreateResponse
        {
            CreatedCount = createdIds.Count,
            CreatedIds = createdIds
        });
    }

    [HttpGet]
    [ProducesResponseType(typeof(List<ContactResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
    {
        var userId = ResolveUserIdFromJwt();
        if (userId is null)
            return BadRequest(new ApiMessageResponse { Message = "userId is required." });

        var access = await userOrganizationAccess.ResolveAsync(userId.Value, cancellationToken);
        var resolved = access.ToActionResult();
        if (!resolved.Success)
            return resolved.Error!;

        var organizationId = resolved.OrganizationId;

        var contacts = await ProjectContacts()
            .Where(c => c.OrganizationId == organizationId)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync(cancellationToken);

        return Ok(contacts);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ContactResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById([FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        var userId = ResolveUserIdFromJwt();
        if (userId is null)
            return BadRequest(new ApiMessageResponse { Message = "userId is required." });

        var access = await userOrganizationAccess.ResolveAsync(userId.Value, cancellationToken);
        var resolved = access.ToActionResult();
        if (!resolved.Success)
            return resolved.Error!;

        var organizationId = resolved.OrganizationId;

        var contact = await ProjectContacts()
            .Where(c => c.OrganizationId == organizationId && c.Id == id)
            .FirstOrDefaultAsync(cancellationToken);

        if (contact is null)
            return NotFound(new ApiMessageResponse { Message = "Contact not found." });

        return Ok(contact);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ContactResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update([FromRoute] Guid id,
        [FromBody] ContactCreateRequest request, CancellationToken cancellationToken)
    {
        var userId = ResolveUserIdFromJwt();
        if (userId is null)
            return BadRequest(new ApiMessageResponse { Message = "userId is required." });

        var access = await userOrganizationAccess.ResolveAsync(userId.Value, cancellationToken);
        var resolved = access.ToActionResult();
        if (!resolved.Success)
            return resolved.Error!;

        var organizationId = resolved.OrganizationId;

        var validationError = ValidateRequest(request);
        if (validationError is not null)
            return BadRequest(new ApiMessageResponse { Message = validationError });

        var contact = await dbContext.Contacts
            .Include(c => c.Address)
            .Include(c => c.Enterprise)
            .Include(c => c.Tags)
            .FirstOrDefaultAsync(c => c.OrganizationId == organizationId && c.Id == id, cancellationToken);

        if (contact is null)
            return NotFound(new ApiMessageResponse { Message = "Contact not found." });

        ApplyRequest(contact, request);
        var tagsError = await ApplyTagsAsync(contact, organizationId, request.TagIds, cancellationToken);
        if (tagsError is not null)
            return BadRequest(new ApiMessageResponse { Message = tagsError });

        var mainContactError = await ApplyMainContactAsync(
            contact,
            organizationId,
            request.MainContactId,
            cancellationToken);
        if (mainContactError is not null)
            return BadRequest(new ApiMessageResponse { Message = mainContactError });

        contact.UpdatedAt = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        var result = await ProjectContacts()
            .Where(c => c.OrganizationId == organizationId && c.Id == contact.Id)
            .FirstAsync(cancellationToken);

        return Ok(result);
    }

    private static string? ValidateRequest(ContactCreateRequest request)
    {
        if (request.IsEnterprise)
        {
            if (request.Enterprise is null || string.IsNullOrWhiteSpace(request.Enterprise.Name))
                return "Enterprise name is required for enterprise contacts.";
            return null;
        }

        if (string.IsNullOrWhiteSpace(request.Firstname) || string.IsNullOrWhiteSpace(request.Lastname))
            return "Firstname and lastname are required.";
        return null;
    }

    private static void ApplyRequest(Contact contact, ContactCreateRequest request)
    {
        contact.IsEnterprise = request.IsEnterprise;
        contact.Firstname = request.Firstname?.Trim() ?? string.Empty;
        contact.Lastname = request.Lastname?.Trim() ?? string.Empty;
        contact.Email = request.Email?.Trim();
        contact.MobilePhone = request.MobilePhone?.Trim();
        contact.LandlinePhone = request.LandlinePhone?.Trim();
        contact.JobTitle = request.JobTitle?.Trim();
        contact.BirthDate = request.BirthDate;
        contact.Gender = request.Gender?.Trim();
        contact.Notes = request.Notes?.Trim();
        contact.Department = request.Department?.Trim();
        contact.PreferredFrequencySendingReceipt = request.PreferredFrequencySendingReceipt?.Trim();
        contact.LastMembershipDate = request.LastMembershipDate;
        contact.MembershipEndDate = request.MembershipEndDate;
        contact.IsFamilyMembership = request.IsFamilyMembership;
        contact.Address = request.Address;
        contact.Enterprise = request.IsEnterprise ? request.Enterprise : null;
    }

    private async Task<string?> ApplyMainContactAsync(
        Contact contact,
        Guid organizationId,
        Guid? mainContactId,
        CancellationToken cancellationToken)
    {
        if (mainContactId is null)
        {
            contact.MainContactId = null;
            return null;
        }

        if (mainContactId == contact.Id)
            return "A contact cannot be linked to itself.";

        var organization = await dbContext.Organizations
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == organizationId, cancellationToken);

        if (organization is null)
            return "Organization not found.";

        if (!ContactLinkingModes.IsEnabled(organization.ContactLinkingMode))
            return "Contact linking is disabled for this organization.";

        var mainContactExists = await dbContext.Contacts.AnyAsync(
            c => c.Id == mainContactId.Value
                 && c.OrganizationId == organizationId
                 && c.MainContactId == null,
            cancellationToken);

        if (!mainContactExists)
            return "Main contact was not found or is not a primary contact.";

        contact.MainContactId = mainContactId;
        return null;
    }

    private async Task<string?> ApplyTagsAsync(
        Contact contact,
        Guid organizationId,
        List<Guid>? tagIds,
        CancellationToken cancellationToken)
    {
        if (tagIds is null || tagIds.Count == 0)
        {
            contact.Tags.Clear();
            return null;
        }

        var distinctIds = tagIds.Distinct().ToList();
        var tags = await tagService.ResolveTagsForOrganizationAsync(
            organizationId,
            distinctIds,
            cancellationToken);

        if (tags.Count != distinctIds.Count)
            return "One or more tags were not found for this organization.";

        contact.Tags.Clear();
        foreach (var tag in tags)
            contact.Tags.Add(tag);

        return null;
    }

    private IQueryable<ContactResponse> ProjectContacts()
    {
        return dbContext.Contacts
            .AsNoTracking()
            .Select(c => new ContactResponse
            {
                Id = c.Id,
                OrganizationId = c.OrganizationId,
                IsEnterprise = c.IsEnterprise,
                IsOut = c.IsOut,
                Firstname = c.Firstname,
                Lastname = c.Lastname,
                Email = c.Email,
                MobilePhone = c.MobilePhone,
                LandlinePhone = c.LandlinePhone,
                JobTitle = c.JobTitle,
                BirthDate = c.BirthDate,
                Gender = c.Gender,
                Notes = c.Notes,
                Department = c.Department,
                PreferredFrequencySendingReceipt = c.PreferredFrequencySendingReceipt,
                LastMembershipDate = c.LastMembershipDate,
                MembershipEndDate = c.MembershipEndDate,
                IsFamilyMembership = c.IsFamilyMembership,
                MainContactId = c.MainContactId,
                MainContact = c.MainContact == null
                    ? null
                    : new ContactMainSummary
                    {
                        Id = c.MainContact.Id,
                        Firstname = c.MainContact.Firstname,
                        Lastname = c.MainContact.Lastname,
                        Email = c.MainContact.Email
                    },
                LinkedContacts = c.LinkedContacts
                    .OrderBy(lc => lc.Lastname)
                    .ThenBy(lc => lc.Firstname)
                    .Select(lc => new ContactLinkedSummary
                    {
                        Id = lc.Id,
                        Firstname = lc.Firstname,
                        Lastname = lc.Lastname,
                        Email = lc.Email
                    })
                    .ToList(),
                Address = c.Address == null
                    ? null
                    : new ContactAddress
                    {
                        Street = c.Address.Street,
                        PostalCode = c.Address.PostalCode,
                        City = c.Address.City,
                        Country = c.Address.Country,
                        MobilePhone = c.Address.MobilePhone,
                        LandlinePhone = c.Address.LandlinePhone,
                        Email = c.Address.Email
                    },
                Enterprise = c.Enterprise == null
                    ? null
                    : new ContactEnterprise
                    {
                        Name = c.Enterprise.Name,
                        Siret = c.Enterprise.Siret,
                        SupportKind = c.Enterprise.SupportKind,
                        Street = c.Enterprise.Street,
                        PostalCode = c.Enterprise.PostalCode,
                        City = c.Enterprise.City,
                        Country = c.Enterprise.Country,
                        ContactFirstname = c.Enterprise.ContactFirstname,
                        ContactLastname = c.Enterprise.ContactLastname,
                        ContactEmail = c.Enterprise.ContactEmail,
                        ContactMobilePhone = c.Enterprise.ContactMobilePhone,
                        ContactLandlinePhone = c.Enterprise.ContactLandlinePhone
                    },
                Tags = c.Tags
                    .OrderBy(t => t.Name)
                    .Select(t => new TagResponse
                    {
                        Id = t.Id,
                        OrganizationId = t.OrganizationId,
                        Name = t.Name,
                        Color = t.Color,
                        CreatedAt = t.CreatedAt,
                        UpdatedAt = t.UpdatedAt
                    })
                    .ToList(),
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt,
                TotalDonation = c.Donations.Sum(d => (decimal?)d.Amount) ?? 0m,
                FirstDonationAt = c.Donations.Min(d => (DateTime?)d.Date),
                FirstDonationAmount = c.Donations
                    .OrderBy(d => d.Date)
                    .ThenBy(d => d.CreatedAt)
                    .Select(d => (decimal?)d.Amount)
                    .FirstOrDefault(),
                LastDonation = c.Donations.Max(d => (DateTime?)d.Date),
                LastDonationAmount = c.Donations
                    .OrderByDescending(d => d.Date)
                    .ThenByDescending(d => d.CreatedAt)
                    .Select(d => (decimal?)d.Amount)
                    .FirstOrDefault(),
                AverageDonationAmount = c.Donations.Average(d => (decimal?)d.Amount) ?? 0m,
                DonationCount = c.Donations.Count()
            });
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
