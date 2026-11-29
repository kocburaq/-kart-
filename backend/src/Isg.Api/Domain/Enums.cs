namespace Isg.Api.Domain;

/// <summary>
/// Sistemdeki roller. Operasyonel onay rolleri ile sistem yönetimi birbirinden ayrıdır:
/// Admin tek başına resmî onaycı değildir, Müdür yalnızca görüntüler.
/// </summary>
public enum Role
{
    /// <summary>Sistem admini: kullanıcı, rol, firma, alan ve şablon yönetimi.</summary>
    Admin,

    /// <summary>Firma yetkilisi (yüklenici): taslak açar, ekibini seçer. Fabrika onayı veremez.</summary>
    CompanyRep,

    /// <summary>Firma çalışanı: izni okur, beyan ve imza verir.</summary>
    Worker,

    /// <summary>Mühendis: firma taslağını inceler, gerekçeli iade/ret.</summary>
    Engineer,

    /// <summary>Alan sorumlusu: alan güvenliği, başlangıç/durdurma/uzatma/kapanış.</summary>
    AreaOwner,

    /// <summary>Vardiya mühendisi: sıralı başlangıç onayı ve aynı gün uzatma.</summary>
    ShiftEngineer,

    /// <summary>İşi yapacak yetkili: fabrikadaki yetkili mühendis; son başlangıç onayı ve kapanış.</summary>
    PermitAuthority,

    /// <summary>İSG uzmanı: belge doğrulama, ilave onay, durdurma, denetim, acil durum.</summary>
    HseSpecialist,

    /// <summary>Müdür: tüm izin ve geçmişi görür; salt görüntüleme.</summary>
    Manager,

    /// <summary>
    /// Üst onay yetkilisi (müdür / fabrika direktörü): yalnızca kâğıt formların istediği özel onaylar
    /// (JSA risk 9–10, 15 dk'dan uzun kurtarma, temiz hava tüplü kapalı alan). Müdür rolü salt görüntüleme olduğundan ayrı rol.
    /// </summary>
    SeniorApprover,
}

public enum UserStatus
{
    /// <summary>Kayıt oldu, admin onayı bekliyor. Giriş yapamaz.</summary>
    Pending,
    Active,
    Rejected,
    Suspended,
}

public static class RoleRules
{
    /// <summary>Bir firmaya bağlı olması zorunlu roller (yüklenici tarafı).</summary>
    public static readonly IReadOnlySet<Role> CompanyBound = new HashSet<Role> { Role.CompanyRep, Role.Worker };

    /// <summary>Kayıt ekranında talep edilebilecek roller. Admin rolü yalnızca başka bir admin tarafından verilir.</summary>
    public static readonly IReadOnlySet<Role> Requestable = Enum.GetValues<Role>().Where(r => r != Role.Admin).ToHashSet();

    /// <summary>
    /// Rol kümesinin geçerli olup olmadığını denetler. Yüklenici rolleri (firma yetkilisi, çalışan) ile
    /// fabrika rolleri aynı hesapta birleşemez: firma çalışanı fabrika onaycısı yerine geçemez.
    /// </summary>
    public static string? Validate(IReadOnlyCollection<Role> roles, Guid? companyId)
    {
        if (roles.Count == 0)
            return "En az bir rol seçilmelidir.";

        var hasCompanyRole = roles.Any(CompanyBound.Contains);
        var hasFactoryRole = roles.Any(r => !CompanyBound.Contains(r));

        if (hasCompanyRole && hasFactoryRole)
            return "Firma rolleri (firma yetkilisi, çalışan) fabrika rolleriyle aynı hesapta birleştirilemez.";
        if (hasCompanyRole && companyId is null)
            return "Firma yetkilisi ve çalışan rolleri için firma seçilmelidir.";
        if (!hasCompanyRole && companyId is not null)
            return "Fabrika personeli bir yüklenici firmaya bağlanamaz.";
        return null;
    }
}
