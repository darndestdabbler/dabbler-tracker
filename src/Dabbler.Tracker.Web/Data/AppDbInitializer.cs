using Dabbler.Security.Data;
using Dabbler.Security.Entities;
using Dabbler.Security.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Dabbler.Tracker.Web.Data;

/// <summary>
/// Seeds admin@local.test with SystemAdmin role (A12) on first run, and the
/// default organization, with the admin in it, while there is none.
/// Runs at startup via MigrateAsync + seeding before app.Run().
/// </summary>
public static class AppDbInitializer
{
    private const string AdminEmail = "admin@local.test";

    public static async Task InitializeAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;

        // ── Security DB: migrate + seed admin@local.test with SystemAdmin role ──
        var securityDb = sp.GetRequiredService<DabblerSecurityDbContext>();
        await securityDb.Database.MigrateAsync();

        if (!await securityDb.AppUsers.AnyAsync())
        {
            // 1. Seed the SystemAdmin baked-in role
            var systemAdminRole = new AppRole
            {
                Name = "SystemAdmin",
                Description = "Full-access baked-in system administrator role.",
                IsSystemRole = true,
                CreatedAt = DateTime.UtcNow
            };
            securityDb.AppRoles.Add(systemAdminRole);
            await securityDb.SaveChangesAsync();

            // 2. Seed the admin user
            var adminUser = new AppUser
            {
                Email = AdminEmail,
                DisplayName = "Platform Admin",
                IsActive = true,
                IsProvisioned = true,
                CreatedAt = DateTime.UtcNow
            };
            securityDb.AppUsers.Add(adminUser);
            await securityDb.SaveChangesAsync();

            // 3. Grant SystemAdmin role to admin@local.test (OrganizationMembershipId = null = global)
            securityDb.AppUserRoles.Add(new AppUserRole
            {
                UserId = adminUser.Id,
                RoleId = systemAdminRole.Id,
                OrganizationMembershipId = null,
                AssignedAt = DateTime.UtcNow,
                AssignedBy = adminUser.Id
            });
            await securityDb.SaveChangesAsync();
        }

        // A project belongs to an organization, so v1's one organization has to
        // exist before anyone can create a project. This is apart from the
        // block above because databases seeded before it have the admin only.
        if (!await securityDb.AppOrganizations.AnyAsync())
        {
            var options = sp.GetRequiredService<IOptions<DabblerSecurityOptions>>().Value;
            var organization = new AppOrganization
            {
                Key = options.DefaultOrganizationKey,
                Name = options.DefaultOrganizationName,
                IsInternal = true
            };

            var admin = await securityDb.AppUsers.SingleOrDefaultAsync(user => user.Email == AdminEmail);
            if (admin is not null)
            {
                organization.Memberships.Add(new AppUserOrganizationMembership
                {
                    UserId = admin.Id,
                    IsDefault = true,
                    IsActive = true,
                    JoinedAt = DateTime.UtcNow,
                    JoinedBy = admin.Id
                });
            }

            securityDb.AppOrganizations.Add(organization);
            await securityDb.SaveChangesAsync();
        }

        // The security configuration is security-config.json, tracked with its
        // empty starting content; nothing is written to it at startup.
    }
}
