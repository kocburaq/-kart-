using Isg.Api.Common;
using Isg.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Data;

public class SeedOptions
{
    /// <summary>Hiç aktif admin yoksa bu e-posta ile ilk admin oluşturulur.</summary>
    public string? AdminEmail { get; set; }
    public string? AdminPassword { get; set; }
    public string AdminFullName { get; set; } = "Sistem Admini";

    /// <summary>Geliştirme için örnek (kurgusal) firmalar ekler.</summary>
    public bool DemoCompanies { get; set; }
}

public static class DbSeeder
{
    public static async Task SeedAsync(IServiceProvider services, SeedOptions options, ILogger logger)
    {
        var db = services.GetRequiredService<IsgDbContext>();
        var hasher = services.GetRequiredService<IPasswordHasher<User>>();
        var clock = services.GetRequiredService<TimeProvider>();
        var now = clock.GetUtcNow();

        var hasAdmin = await db.Users.AnyAsync(u => u.Status == UserStatus.Active && u.Roles.Any(r => r.Role == Role.Admin));
        if (!hasAdmin)
        {
            if (string.IsNullOrWhiteSpace(options.AdminEmail) || string.IsNullOrEmpty(options.AdminPassword))
            {
                logger.LogWarning("Aktif admin yok ve Seed:AdminEmail / Seed:AdminPassword tanımlı değil; ilk admin oluşturulmadı.");
            }
            else if (Passwords.Validate(options.AdminPassword) is { } pwError)
            {
                logger.LogError("Seed:AdminPassword geçersiz: {Error}", pwError);
            }
            else
            {
                var email = Text.NormalizeEmail(options.AdminEmail);
                var existing = await db.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.Email == email);
                var admin = existing ?? new User { Email = email, FullName = options.AdminFullName, CreatedAt = now };
                admin.Status = UserStatus.Active;
                admin.MustChangePassword = true;
                admin.CompanyId = null;
                admin.PasswordHash = hasher.HashPassword(admin, options.AdminPassword);
                admin.RotateSecurityStamp();
                if (!admin.HasRole(Role.Admin)) admin.Roles.Add(new UserRole { UserId = admin.Id, Role = Role.Admin });
                if (existing is null) db.Users.Add(admin);

                db.AuditEntries.Add(new AuditEntry
                {
                    At = now, Action = "system.admin_seeded", EntityType = "user", EntityId = admin.Id.ToString(),
                });
                await db.SaveChangesAsync();
                logger.LogInformation("İlk admin oluşturuldu: {Email} (ilk girişte şifre değişimi zorunlu)", email);
            }
        }

        if (options.DemoCompanies && !await db.Companies.AnyAsync())
        {
            db.Companies.AddRange(
                new Company { Name = "Örnek Mekanik Montaj Ltd.", ContactName = "Firma Yetkilisi", CreatedAt = now },
                new Company { Name = "Örnek Elektrik Taahhüt A.Ş.", ContactName = "Firma Yetkilisi", CreatedAt = now },
                new Company { Name = "Örnek Endüstriyel Temizlik", ContactName = "Firma Yetkilisi", CreatedAt = now });
            await db.SaveChangesAsync();
            logger.LogInformation("Örnek firmalar eklendi.");
        }
    }
}
