using Isg.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Data;

public class IsgDbContext(DbContextOptions<IsgDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<FormTemplate> FormTemplates => Set<FormTemplate>();
    public DbSet<FormTemplateVersion> FormTemplateVersions => Set<FormTemplateVersion>();
    public DbSet<Permit> Permits => Set<Permit>();
    public DbSet<PermitForm> PermitForms => Set<PermitForm>();
    public DbSet<PermitMember> PermitMembers => Set<PermitMember>();
    public DbSet<PermitApproval> PermitApprovals => Set<PermitApproval>();
    public DbSet<PermitEvent> PermitEvents => Set<PermitEvent>();
    public DbSet<PermitFile> PermitFiles => Set<PermitFile>();
    public DbSet<EmergencyAlarm> Alarms => Set<EmergencyAlarm>();

    public const string PermitSerialSequence = "permit_serial";

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasSequence<long>(PermitSerialSequence);

        b.Entity<FormTemplate>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(64);
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.ShortCode).HasMaxLength(10);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SourceNote).HasMaxLength(2000);
            e.HasMany(x => x.Versions).WithOne(v => v.Template).HasForeignKey(v => v.TemplateId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<FormTemplateVersion>(e =>
        {
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Schema).HasColumnType("jsonb");
            e.Property(x => x.ChangeNote).HasMaxLength(1000);
            e.HasIndex(x => new { x.TemplateId, x.Version }).IsUnique();
            // Şablon başına en fazla bir yayında ve bir taslak sürüm.
            e.HasIndex(x => new { x.TemplateId, x.Status }).IsUnique().HasFilter("status IN ('Published', 'Draft')");
        });

        b.Entity<Permit>(e =>
        {
            e.Property(x => x.SerialNo).HasMaxLength(20);
            e.HasIndex(x => x.SerialNo).IsUnique();
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Revision).IsConcurrencyToken();
            e.Property(x => x.StateVersion).IsConcurrencyToken();
            e.Property(x => x.ReturnReason).HasMaxLength(1000);
            e.Property(x => x.RejectReason).HasMaxLength(1000);
            e.Property(x => x.StopReason).HasMaxLength(1000);
            e.Property(x => x.RestartCorrection).HasMaxLength(1000);
            e.Property(x => x.PendingExtensionReason).HasMaxLength(1000);
            e.Property(x => x.StoppedRole).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.RestartFirstRole).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.CloseFirstRole).HasConversion<string>().HasMaxLength(30);
            e.HasMany(x => x.Approvals).WithOne().HasForeignKey(a => a.PermitId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Events).WithOne().HasForeignKey(a => a.PermitId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.Status);
            e.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Forms).WithOne().HasForeignKey(f => f.PermitId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Members).WithOne().HasForeignKey(m => m.PermitId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasIndex(x => x.WorkDate);
        });

        b.Entity<PermitForm>(e =>
        {
            e.Property(x => x.Data).HasColumnType("jsonb");
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Source).HasMaxLength(200);
            e.HasOne(x => x.TemplateVersion).WithMany().HasForeignKey(x => x.TemplateVersionId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PermitMember>(e =>
        {
            e.HasKey(x => new { x.PermitId, x.UserId });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PermitApproval>(e =>
        {
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Comment).HasMaxLength(1000);
            e.Property(x => x.Data).HasColumnType("jsonb");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            // Aynı turda bir kişi aynı onayı iki kez veremez.
            e.HasIndex(x => new { x.PermitId, x.Cycle, x.Kind, x.UserId }).IsUnique();
        });

        b.Entity<PermitEvent>(e =>
        {
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.Data).HasColumnType("jsonb");
            e.HasIndex(x => new { x.PermitId, x.At });
        });

        b.Entity<PermitFile>(e =>
        {
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ContentType).HasMaxLength(50);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.HasIndex(x => new { x.PermitId, x.Sha256 });
        });

        b.Entity<EmergencyAlarm>(e =>
        {
            e.ToTable("emergency_alarms");
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.EndNote).HasMaxLength(1000);
            // Aynı anda en fazla bir açık alarm.
            e.HasIndex(x => x.EndedAt).IsUnique().HasFilter("ended_at IS NULL");
        });

        b.Entity<Company>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.TaxNumber).HasMaxLength(20);
            e.Property(x => x.ContactName).HasMaxLength(200);
            e.Property(x => x.ContactPhone).HasMaxLength(30);
        });

        b.Entity<User>(e =>
        {
            e.Property(x => x.Email).HasMaxLength(254);
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.FullName).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.SecurityStamp).HasMaxLength(64);
            e.Property(x => x.StatusReason).HasMaxLength(1000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RequestedRole).HasConversion<string>().HasMaxLength(30);
            e.HasOne(x => x.Company).WithMany(c => c.Staff).HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Roles).WithOne().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.Status);
        });

        b.Entity<UserRole>(e =>
        {
            e.HasKey(x => new { x.UserId, x.Role });
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(30);
        });

        b.Entity<AuditEntry>(e =>
        {
            e.ToTable("audit_log");
            e.Property(x => x.Action).HasMaxLength(100);
            e.Property(x => x.EntityType).HasMaxLength(50);
            e.Property(x => x.EntityId).HasMaxLength(100);
            e.Property(x => x.Details).HasColumnType("jsonb");
            e.HasIndex(x => new { x.EntityType, x.EntityId });
            e.HasIndex(x => x.At);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardAudit();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        GuardAudit();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    private void GuardAudit()
    {
        if (ChangeTracker.Entries<AuditEntry>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("İşlem kaydı (audit) değiştirilemez veya silinemez.");

        // Verilmiş onaylar, kart olayları ve yüklenen imza/fotoğraflar sonradan değiştirilemez.
        if (ChangeTracker.Entries<PermitApproval>().Any(e => e.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<PermitEvent>().Any(e => e.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries<PermitFile>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Onay, olay ve kanıt kayıtları değiştirilemez veya silinemez.");

        // Yayınlanmış şablonun içeriği değişemez; yalnızca durumu (Published -> Retired) değişebilir.
        foreach (var e in ChangeTracker.Entries<FormTemplateVersion>())
        {
            var wasLocked = e.State is EntityState.Modified or EntityState.Deleted
                            && e.OriginalValues.GetValue<TemplateVersionStatus>(nameof(FormTemplateVersion.Status)) != TemplateVersionStatus.Draft;
            if (wasLocked && (e.State == EntityState.Deleted || e.Property(x => x.Schema).IsModified))
                throw new InvalidOperationException("Yayınlanmış şablon sürümü değiştirilemez veya silinemez.");
        }
    }
}
