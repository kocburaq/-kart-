using System.Reflection;
using System.Text.Json;
using Isg.Api.Data;
using Isg.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Isg.Api.Forms;

/// <summary>Uygulamayla gelen hazır şablon tanımı (Forms/Templates/*.json).</summary>
public sealed class BuiltInTemplate
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string ShortCode { get; set; }
    public TemplateKind Kind { get; set; }
    public string? SourceNote { get; set; }
    public required FormSchema Schema { get; set; }

    private static readonly JsonSerializerOptions Json = new(FormSchema.Json)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    /// <summary>Gömülü kaynaklardan dosya adı sırasıyla okunur.</summary>
    public static List<BuiltInTemplate> LoadAll()
    {
        var asm = Assembly.GetExecutingAssembly();
        return asm.GetManifestResourceNames()
            .Where(n => n.Contains(".Forms.Templates.") && n.EndsWith(".json"))
            .Order(StringComparer.Ordinal)
            .Select(n =>
            {
                using var s = asm.GetManifestResourceStream(n)!;
                return JsonSerializer.Deserialize<BuiltInTemplate>(s, Json)
                       ?? throw new InvalidOperationException($"Şablon okunamadı: {n}");
            })
            .ToList();
    }
}

public static class TemplateSeeder
{
    /// <summary>
    /// Veritabanında olmayan hazır şablonları 1. sürüm olarak yayınlar. Var olan şablonlara dokunmaz;
    /// sonraki sürümleri admin yönetir.
    /// </summary>
    public static async Task SeedAsync(IsgDbContext db, TimeProvider clock, ILogger logger)
    {
        var builtIns = BuiltInTemplate.LoadAll();
        var codes = builtIns.Select(t => t.Code).ToHashSet();
        var existing = await db.FormTemplates.Select(t => t.Code).ToListAsync();
        codes.UnionWith(existing);

        var now = clock.GetUtcNow();
        var order = 0;
        foreach (var t in builtIns)
        {
            order++;
            if (existing.Contains(t.Code)) continue;

            var errors = FormEngine.ValidateSchema(t.Schema, codes);
            if (errors.Count > 0)
                throw new InvalidOperationException($"Hazır şablon '{t.Code}' geçersiz: {string.Join(" ", errors)}");

            var template = new FormTemplate
            {
                Code = t.Code, Name = t.Name, ShortCode = t.ShortCode, Kind = t.Kind, SourceNote = t.SourceNote,
                SortOrder = order * 10, CreatedAt = now,
            };
            template.Versions.Add(new FormTemplateVersion
            {
                Version = 1, Status = TemplateVersionStatus.Published, Schema = t.Schema.ToJson(),
                ChangeNote = "İlk sürüm (kâğıt formdan aktarıldı)", CreatedAt = now, PublishedAt = now,
            });
            db.FormTemplates.Add(template);
            db.AuditEntries.Add(new AuditEntry
            {
                At = now, Action = "template.seeded", EntityType = "template", EntityId = template.Id.ToString(),
                Details = JsonSerializer.Serialize(new { t.Code, version = 1 }),
            });
            logger.LogInformation("Hazır şablon yüklendi: {Code}", t.Code);
        }
        await db.SaveChangesAsync();
    }
}
