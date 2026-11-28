using Isg.Api.Auth;
using Isg.Api.Common;
using Isg.Api.Data;
using Isg.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Features;

public static class CompanyEndpoints
{
    public static void MapCompanyEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/companies").RequireAuthorization();

        g.MapGet("/", List).RequireAuthorization(Policies.FactoryStaff);
        g.MapPost("/", Create).RequireAuthorization(Policies.Admin);
        g.MapPut("/{id:guid}", Update).RequireAuthorization(Policies.Admin);
        g.MapGet("/{id:guid}/staff", Staff);

        // Firma yetkilisinin kendi firmasının personeli
        app.MapGet("/api/my-company/staff", (HttpContext http, IsgDbContext db) =>
                http.User.CompanyId() is { } cid ? Staff(cid, http, db) : Task.FromResult(Err.NotFound("Bağlı olduğunuz bir firma yok.")))
            .RequireAuthorization();
    }

    private static async Task<IResult> List(IsgDbContext db, bool? includeInactive)
    {
        var q = db.Companies.AsNoTracking();
        if (includeInactive != true) q = q.Where(c => c.IsActive);
        return Results.Ok(await q.OrderBy(c => c.Name)
            .Select(c => new CompanyDto(c.Id, c.Name, c.TaxNumber, c.ContactName, c.ContactPhone, c.IsActive,
                c.Staff.Count(s => s.Status == UserStatus.Active), c.CreatedAt))
            .ToListAsync());
    }

    private static async Task<IResult> Create(SaveCompanyRequest req, HttpContext http, IsgDbContext db, AuditLog audit, TimeProvider clock)
    {
        var name = Text.Clean(req.Name);
        if (name is null || name.Length < 2) return Err.Bad("Firma adı girin.");
        if (await NameTaken(db, name, null)) return Err.Conflict("Bu adla kayıtlı bir firma var.", "name_taken");

        var company = new Company
        {
            Name = name,
            TaxNumber = Text.Clean(req.TaxNumber),
            ContactName = Text.Clean(req.ContactName),
            ContactPhone = Text.Clean(req.ContactPhone),
            IsActive = req.IsActive ?? true,
            CreatedAt = clock.GetUtcNow(),
        };
        db.Companies.Add(company);
        audit.Add(http.User.UserId(), "company.created", "company", company.Id, new { name });
        await db.SaveChangesAsync();
        return Results.Created($"/api/companies/{company.Id}",
            new CompanyDto(company.Id, company.Name, company.TaxNumber, company.ContactName, company.ContactPhone, company.IsActive, 0, company.CreatedAt));
    }

    private static async Task<IResult> Update(Guid id, SaveCompanyRequest req, HttpContext http, IsgDbContext db, AuditLog audit)
    {
        var company = await db.Companies.FindAsync(id);
        if (company is null) return Err.NotFound();

        var name = Text.Clean(req.Name);
        if (name is null || name.Length < 2) return Err.Bad("Firma adı girin.");
        if (await NameTaken(db, name, id)) return Err.Conflict("Bu adla kayıtlı bir firma var.", "name_taken");

        var wasActive = company.IsActive;
        company.Name = name;
        company.TaxNumber = Text.Clean(req.TaxNumber);
        company.ContactName = Text.Clean(req.ContactName);
        company.ContactPhone = Text.Clean(req.ContactPhone);
        company.IsActive = req.IsActive ?? company.IsActive;
        audit.Add(http.User.UserId(), "company.updated", "company", company.Id, new { name, isActive = company.IsActive, wasActive });
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    /// <summary>Firma personeli: fabrika personeli tüm firmaları, firma yetkilisi yalnızca kendi firmasını görür.</summary>
    private static async Task<IResult> Staff(Guid id, HttpContext http, IsgDbContext db)
    {
        var canSee = http.User.IsFactoryStaff()
                     || (http.User.Has(Role.CompanyRep) && http.User.CompanyId() == id);
        if (!canSee) return Err.Forbidden();
        if (!await db.Companies.AnyAsync(c => c.Id == id)) return Err.NotFound();

        var staff = await db.Users.AsNoTracking().Include(u => u.Roles)
            .Where(u => u.CompanyId == id)
            .OrderBy(u => u.FullName)
            .ToListAsync();
        return Results.Ok(staff.Select(u =>
            new StaffDto(u.Id, u.FullName, u.Email, u.Phone, u.Status, u.Roles.Select(r => r.Role).OrderBy(r => r).ToList())));
    }

    private static Task<bool> NameTaken(IsgDbContext db, string name, Guid? exceptId) =>
        db.Companies.AnyAsync(c => c.Id != exceptId && c.Name.ToLower() == name.ToLower());
}
