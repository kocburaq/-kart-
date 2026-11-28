using Isg.Api.Auth;
using Isg.Api.Common;
using Isg.Api.Data;
using Isg.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Features;

public static class AdminUserEndpoints
{
    public static void MapAdminUserEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin/users").RequireAuthorization(Policies.Admin);

        g.MapGet("/", List);
        g.MapPost("/", Create);
        g.MapPost("/{id:guid}/approve", Approve);
        g.MapPost("/{id:guid}/reject", Reject);
        g.MapPost("/{id:guid}/suspend", Suspend);
        g.MapPost("/{id:guid}/reactivate", Reactivate);
        g.MapPut("/{id:guid}/roles", SetRoles);
        g.MapPost("/{id:guid}/reset-password", ResetPassword);

        app.MapGet("/api/admin/audit", ListAudit).RequireAuthorization(Policies.Admin);
    }

    private static async Task<IResult> List(IsgDbContext db, UserStatus? status, string? q)
    {
        var query = db.Users.AsNoTracking().Include(u => u.Roles).Include(u => u.Company).AsQueryable();
        if (status is { } s) query = query.Where(u => u.Status == s);
        if (Text.Clean(q) is { } term)
        {
            var like = $"%{term.ToLowerInvariant()}%";
            query = query.Where(u => EF.Functions.ILike(u.FullName, like) || EF.Functions.ILike(u.Email, like));
        }

        var users = await query.OrderBy(u => u.Status).ThenByDescending(u => u.CreatedAt).Take(500).ToListAsync();
        var requestedIds = users.Where(u => u.RequestedCompanyId != null).Select(u => u.RequestedCompanyId!.Value).Distinct().ToList();
        var requested = await db.Companies.AsNoTracking().Where(c => requestedIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => new CompanyRef(c.Id, c.Name));

        return Results.Ok(users.Select(u => new UserListItem(
            u.Id, u.Email, u.FullName, u.Phone, u.Status, u.StatusReason,
            u.Roles.Select(r => r.Role).OrderBy(r => r).ToList(),
            u.Company is null ? null : new CompanyRef(u.Company.Id, u.Company.Name),
            u.RequestedRole,
            u.RequestedCompanyId is { } rc && requested.TryGetValue(rc, out var rcRef) ? rcRef : null,
            u.CreatedAt, u.LastLoginAt)));
    }

    /// <summary>Admin doğrudan hesap açar; geçici şifre bir kez gösterilir ve ilk girişte değiştirilmelidir.</summary>
    private static async Task<IResult> Create(
        CreateUserRequest req, HttpContext http, IsgDbContext db, IPasswordHasher<User> hasher, AuditLog audit, TimeProvider clock)
    {
        if (!Text.LooksLikeEmail(req.Email)) return Err.Bad("Geçerli bir e-posta adresi girin.");
        var fullName = Text.Clean(req.FullName);
        if (fullName is null || fullName.Length < 3) return Err.Bad("Ad soyad girin.");
        var roles = (req.Roles ?? []).Distinct().ToList();
        if (await ValidateRoles(db, roles, req.CompanyId) is { } roleError) return roleError;

        var email = Text.NormalizeEmail(req.Email!);
        if (await db.Users.AnyAsync(u => u.Email == email))
            return Err.Conflict("Bu e-posta adresiyle bir hesap zaten var.", "email_taken");

        var now = clock.GetUtcNow();
        var actor = http.User.UserId();
        var temp = Passwords.GenerateTemporary();
        var user = new User
        {
            Email = email,
            FullName = fullName,
            Phone = Text.Clean(req.Phone),
            Status = UserStatus.Active,
            MustChangePassword = true,
            CompanyId = req.CompanyId,
            CreatedAt = now,
            ApprovedAt = now,
            ApprovedById = actor,
            Roles = roles.Select(r => new UserRole { Role = r }).ToList(),
        };
        user.PasswordHash = hasher.HashPassword(user, temp);
        db.Users.Add(user);
        audit.Add(actor, "user.created_by_admin", "user", user.Id, new { roles, companyId = req.CompanyId });
        await db.SaveChangesAsync();

        return Results.Ok(new TemporaryPasswordResponse(user.Id, temp));
    }

    private static async Task<IResult> Approve(
        Guid id, ApproveUserRequest req, HttpContext http, IsgDbContext db, AuditLog audit, TimeProvider clock)
    {
        var user = await db.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return Err.NotFound();
        if (user.Status != UserStatus.Pending) return Err.Conflict("Yalnızca onay bekleyen hesaplar onaylanabilir.", "not_pending");

        var roles = (req.Roles ?? []).Distinct().ToList();
        if (await ValidateRoles(db, roles, req.CompanyId) is { } roleError) return roleError;

        var actor = http.User.UserId();
        user.Status = UserStatus.Active;
        user.StatusReason = null;
        user.CompanyId = req.CompanyId;
        user.Roles.Clear();
        user.Roles.AddRange(roles.Select(r => new UserRole { UserId = user.Id, Role = r }));
        user.ApprovedAt = clock.GetUtcNow();
        user.ApprovedById = actor;
        user.RotateSecurityStamp();
        audit.Add(actor, "user.approved", "user", user.Id, new { roles, companyId = req.CompanyId, user.RequestedRole });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> Reject(Guid id, ReasonRequest req, HttpContext http, IsgDbContext db, AuditLog audit)
    {
        var reason = Text.Clean(req.Reason);
        if (reason is null) return Err.Bad("Ret gerekçesi zorunludur.");

        var user = await db.Users.FindAsync(id);
        if (user is null) return Err.NotFound();
        if (user.Status != UserStatus.Pending) return Err.Conflict("Yalnızca onay bekleyen hesaplar reddedilebilir.", "not_pending");

        user.Status = UserStatus.Rejected;
        user.StatusReason = reason;
        user.RotateSecurityStamp();
        audit.Add(http.User.UserId(), "user.rejected", "user", user.Id, new { reason });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> Suspend(Guid id, ReasonRequest req, HttpContext http, IsgDbContext db, AuditLog audit)
    {
        var reason = Text.Clean(req.Reason);
        if (reason is null) return Err.Bad("Askıya alma gerekçesi zorunludur.");

        var actor = http.User.UserId();
        if (id == actor) return Err.Conflict("Kendi hesabınızı askıya alamazsınız.", "self_action");

        var user = await db.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return Err.NotFound();
        if (user.Status != UserStatus.Active) return Err.Conflict("Yalnızca aktif hesaplar askıya alınabilir.", "not_active");
        if (user.HasRole(Role.Admin) && !await HasOtherActiveAdmin(db, user.Id))
            return Err.Conflict("Son aktif admin askıya alınamaz.", "last_admin");

        user.Status = UserStatus.Suspended;
        user.StatusReason = reason;
        user.RotateSecurityStamp(); // açık oturumlar hemen kapanır
        audit.Add(actor, "user.suspended", "user", user.Id, new { reason });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> Reactivate(Guid id, HttpContext http, IsgDbContext db, AuditLog audit)
    {
        var user = await db.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return Err.NotFound();
        if (user.Status != UserStatus.Suspended) return Err.Conflict("Yalnızca askıdaki hesaplar yeniden etkinleştirilebilir.", "not_suspended");
        if (user.Roles.Count == 0) return Err.Conflict("Hesabın rolü yok; önce rol atayın.", "no_roles");

        user.Status = UserStatus.Active;
        user.StatusReason = null;
        user.RotateSecurityStamp();
        audit.Add(http.User.UserId(), "user.reactivated", "user", user.Id);
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> SetRoles(Guid id, SetRolesRequest req, HttpContext http, IsgDbContext db, AuditLog audit)
    {
        var user = await db.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.Id == id);
        if (user is null) return Err.NotFound();
        if (user.Status is UserStatus.Pending or UserStatus.Rejected)
            return Err.Conflict("Onay bekleyen veya reddedilen hesabın rolleri buradan değiştirilemez.", "not_active");

        var roles = (req.Roles ?? []).Distinct().ToList();
        if (await ValidateRoles(db, roles, req.CompanyId) is { } roleError) return roleError;

        var actor = http.User.UserId();
        var losesAdmin = user.HasRole(Role.Admin) && !roles.Contains(Role.Admin);
        if (losesAdmin && user.Status == UserStatus.Active && !await HasOtherActiveAdmin(db, user.Id))
            return Err.Conflict("Son aktif adminin admin yetkisi kaldırılamaz.", "last_admin");

        var before = user.Roles.Select(r => r.Role).OrderBy(r => r).ToList();
        user.Roles.Clear();
        user.Roles.AddRange(roles.Select(r => new UserRole { UserId = user.Id, Role = r }));
        var companyBefore = user.CompanyId;
        user.CompanyId = req.CompanyId;
        user.RotateSecurityStamp(); // yeni yetkiler yeniden girişte geçerli olur
        audit.Add(actor, "user.roles_changed", "user", user.Id,
            new { before, after = roles.OrderBy(r => r), companyBefore, companyAfter = req.CompanyId });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<IResult> ResetPassword(
        Guid id, HttpContext http, IsgDbContext db, IPasswordHasher<User> hasher, AuditLog audit)
    {
        var user = await db.Users.FindAsync(id);
        if (user is null) return Err.NotFound();

        var temp = Passwords.GenerateTemporary();
        user.PasswordHash = hasher.HashPassword(user, temp);
        user.MustChangePassword = true;
        user.FailedLoginCount = 0;
        user.LockoutUntil = null;
        user.RotateSecurityStamp();
        audit.Add(http.User.UserId(), "user.password_reset", "user", user.Id);
        await db.SaveChangesAsync();
        return Results.Ok(new TemporaryPasswordResponse(user.Id, temp));
    }

    private static async Task<IResult> ListAudit(IsgDbContext db, string? entityType, string? entityId, int? take)
    {
        var q = db.AuditEntries.AsNoTracking().AsQueryable();
        if (Text.Clean(entityType) is { } t) q = q.Where(a => a.EntityType == t);
        if (Text.Clean(entityId) is { } e) q = q.Where(a => a.EntityId == e);
        var rows = await q.OrderByDescending(a => a.Id).Take(Math.Clamp(take ?? 100, 1, 500)).ToListAsync();

        var actorIds = rows.Where(r => r.ActorId != null).Select(r => r.ActorId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => actorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);

        return Results.Ok(rows.Select(r => new
        {
            r.Id, r.At, r.Action, r.EntityType, r.EntityId, r.Details, r.ActorId,
            ActorName = r.ActorId is { } a && names.TryGetValue(a, out var n) ? n : null,
        }));
    }

    private static async Task<IResult?> ValidateRoles(IsgDbContext db, List<Role> roles, Guid? companyId)
    {
        if (roles.Any(r => !Enum.IsDefined(r))) return Err.Bad("Geçersiz rol.");
        if (RoleRules.Validate(roles, companyId) is { } error) return Err.Bad(error, "invalid_roles");
        if (companyId is { } cid && !await db.Companies.AnyAsync(c => c.Id == cid && c.IsActive))
            return Err.Bad("Seçilen firma bulunamadı veya pasif.", "invalid_company");
        return null;
    }

    private static Task<bool> HasOtherActiveAdmin(IsgDbContext db, Guid exceptUserId) =>
        db.Users.AnyAsync(u => u.Id != exceptUserId && u.Status == UserStatus.Active && u.Roles.Any(r => r.Role == Role.Admin));
}
