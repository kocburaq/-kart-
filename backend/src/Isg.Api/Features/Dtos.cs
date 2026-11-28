using Isg.Api.Domain;

namespace Isg.Api.Features;

public record CompanyRef(Guid Id, string Name);

public record MeDto(
    Guid Id,
    string Email,
    string FullName,
    string? Phone,
    IReadOnlyList<Role> Roles,
    CompanyRef? Company,
    bool MustChangePassword)
{
    public static MeDto From(User u) => new(
        u.Id, u.Email, u.FullName, u.Phone,
        u.Roles.Select(r => r.Role).OrderBy(r => r).ToList(),
        u.Company is null ? null : new CompanyRef(u.Company.Id, u.Company.Name),
        u.MustChangePassword);
}

public record UserListItem(
    Guid Id,
    string Email,
    string FullName,
    string? Phone,
    UserStatus Status,
    string? StatusReason,
    IReadOnlyList<Role> Roles,
    CompanyRef? Company,
    Role? RequestedRole,
    CompanyRef? RequestedCompany,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastLoginAt);

public record CompanyDto(
    Guid Id,
    string Name,
    string? TaxNumber,
    string? ContactName,
    string? ContactPhone,
    bool IsActive,
    int StaffCount,
    DateTimeOffset CreatedAt);

public record StaffDto(Guid Id, string FullName, string Email, string? Phone, UserStatus Status, IReadOnlyList<Role> Roles);

// İstek gövdeleri
public record RegisterRequest(string? Email, string? FullName, string? Phone, string? Password, Role? RequestedRole, Guid? CompanyId);
public record LoginRequest(string? Email, string? Password);
public record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
public record UpdateProfileRequest(string? FullName, string? Phone);

public record ApproveUserRequest(List<Role>? Roles, Guid? CompanyId);
public record SetRolesRequest(List<Role>? Roles, Guid? CompanyId);
public record ReasonRequest(string? Reason);
public record CreateUserRequest(string? Email, string? FullName, string? Phone, List<Role>? Roles, Guid? CompanyId);
public record TemporaryPasswordResponse(Guid UserId, string TemporaryPassword);

public record SaveCompanyRequest(string? Name, string? TaxNumber, string? ContactName, string? ContactPhone, bool? IsActive);
