using Dabbler.Security.Abstractions;
using Dabbler.Security.Data;
using Dabbler.Security.Entities;
using Dabbler.Security.Services;
using Microsoft.EntityFrameworkCore;

namespace Dabbler.Tracker.Web.Data;

/// <summary>
/// The library's service for users, which its pages use. The library puts a
/// new user in no organization, where no project's PM could add them.
/// </summary>
public sealed class OrganizationUserService(DabblerSecurityDbContext db, ILogger<UserService> logger)
    : UserService(db, logger), IUserService
{
    private readonly DabblerSecurityDbContext _db = db;

    /// <summary>Creates the user in the organization of the person who creates them.</summary>
    public new async Task<AppUser> CreateAsync(string email, string displayName, int createdByUserId)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        var user = await base.CreateAsync(email.Trim(), displayName.Trim(), createdByUserId);

        var creators = await _db.AppUserOrganizationMemberships
            .Where(m => m.UserId == createdByUserId && m.IsActive && m.DeletedAt == null)
            .OrderByDescending(m => m.IsDefault)
            .FirstOrDefaultAsync();
        if (creators is not null)
        {
            _db.Add(new AppUserOrganizationMembership
            {
                UserId = user.Id,
                OrganizationId = creators.OrganizationId,
                IsDefault = true,
                JoinedBy = createdByUserId
            });
            await _db.SaveChangesAsync();
        }

        await transaction.CommitAsync();
        return user;
    }
}
