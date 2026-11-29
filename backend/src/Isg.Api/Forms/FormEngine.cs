using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Isg.Api.Forms;

public sealed record FormIssue(string? SectionId, string? FieldId, string? ItemId, string Message);

/// <summary>
/// Şema yorumlayıcı: şemanın kendisini, doldurulan veriyi ve bağlı ek formları sunucu tarafında denetler.
/// Arayüz aynı kuralları kullanıcıya gösterir ama asıl karar buradadır; arayüz atlanarak eksik
/// gönderim yapılamaz.
/// </summary>
public static class FormEngine
{
    public const int MaxTextLength = 4000;
    public const int MaxTableRows = 100;

    // ------------------------------------------------------------------ şema denetimi

    /// <summary>Şablon kaydedilirken yapısal hataları bulur (benzersiz kimlikler, bilinen tipler, eksik seçenekler).</summary>
    public static List<string> ValidateSchema(FormSchema schema, ISet<string>? knownTemplateCodes = null)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(schema.Title)) errors.Add("Form başlığı boş olamaz.");
        if (schema.Sections.Count == 0) errors.Add("Formda en az bir bölüm olmalıdır.");

        var sectionIds = new HashSet<string>();
        var fieldIds = new HashSet<string>();
        foreach (var s in schema.Sections)
        {
            if (!ValidId(s.Id) || !sectionIds.Add(s.Id)) errors.Add($"Bölüm kimliği geçersiz veya tekrarlı: '{s.Id}'.");
            if (string.IsNullOrWhiteSpace(s.Title)) errors.Add($"'{s.Id}' bölümünün başlığı boş.");

            foreach (var f in s.Fields)
            {
                var where = $"'{s.Id}/{f.Id}'";
                if (!ValidId(f.Id) || !fieldIds.Add(f.Id)) errors.Add($"Alan kimliği geçersiz veya tekrarlı: {where}.");
                if (!FieldTypes.All.Contains(f.Type)) { errors.Add($"{where} alanının tipi bilinmiyor: '{f.Type}'."); continue; }
                if (f.Type != FieldTypes.Info && string.IsNullOrWhiteSpace(f.Label)) errors.Add($"{where} alanının etiketi boş.");

                switch (f.Type)
                {
                    case FieldTypes.Choice:
                        if (f.Options is not { Count: > 0 }) errors.Add($"{where} seçim alanında seçenek yok.");
                        else CheckOptions(f.Options, where, errors, knownTemplateCodes);
                        break;
                    case FieldTypes.Checklist:
                        if (f.Answers is not { Count: > 0 }) errors.Add($"{where} kontrol listesinde cevap seçenekleri yok.");
                        if (f.Items is not { Count: > 0 }) errors.Add($"{where} kontrol listesinde madde yok.");
                        else
                        {
                            var itemIds = new HashSet<string>();
                            foreach (var it in f.Items)
                            {
                                if (!ValidId(it.Id) || !itemIds.Add(it.Id)) errors.Add($"{where} içinde madde kimliği geçersiz/tekrarlı: '{it.Id}'.");
                                if (it.Options is { Count: > 0 }) CheckOptions(it.Options, $"{where}/{it.Id}", errors, null);
                            }
                        }
                        foreach (var b in f.BlockingAnswers ?? [])
                            if (f.Answers?.All(a => a.Value != b) ?? true) errors.Add($"{where}: engelleyici cevap '{b}' cevap listesinde yok.");
                        break;
                    case FieldTypes.RiskScore:
                        if (f.Factors is not { Count: > 0 }) errors.Add($"{where} risk skorunda faktör yok.");
                        else if (f.Factors.Any(x => x.Max < x.Min)) errors.Add($"{where} risk faktöründe en büyük değer en küçükten küçük.");
                        break;
                    case FieldTypes.Table:
                        if (f.TableColumns is not { Count: > 0 }) errors.Add($"{where} tabloda sütun yok.");
                        break;
                    case FieldTypes.Number:
                        if (f.Min is { } mn && f.Max is { } mx && mx < mn) errors.Add($"{where} en büyük değer en küçükten küçük.");
                        break;
                }
            }
        }

        foreach (var r in schema.Rules)
        {
            if (r.Type != RuleTypes.RequireOptionWhenRisk) { errors.Add($"Bilinmeyen kural tipi: '{r.Type}'."); continue; }
            var risk = schema.AllFields.FirstOrDefault(f => f.Id == r.RiskField && f.Type == FieldTypes.RiskScore);
            var target = schema.AllFields.FirstOrDefault(f => f.Id == r.Field && f.Type == FieldTypes.Choice);
            if (risk is null) errors.Add($"Kural risk alanı bulunamadı: '{r.RiskField}'.");
            if (r.AtLeast is null) errors.Add("Kuralda eşik (atLeast) tanımlı değil.");
            if (target is null || r.AnyOf is not { Count: > 0 } || r.AnyOf.Any(v => target.Options?.All(o => o.Value != v) != false))
                errors.Add($"Kural hedef seçenekleri bulunamadı: '{r.Field}'.");
        }
        return errors;
    }

    private static void CheckOptions(List<OptionDef> options, string where, List<string> errors, ISet<string>? knownTemplateCodes)
    {
        var values = new HashSet<string>();
        foreach (var o in options)
        {
            if (string.IsNullOrWhiteSpace(o.Value) || !values.Add(o.Value)) errors.Add($"{where} içinde seçenek değeri boş/tekrarlı: '{o.Value}'.");
            if (knownTemplateCodes is not null)
                foreach (var code in o.Attach ?? [])
                    if (!knownTemplateCodes.Contains(code)) errors.Add($"{where}/{o.Value}: bağlanan şablon bulunamadı: '{code}'.");
        }
    }

    private static bool ValidId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 64 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    // ------------------------------------------------------------------ veri temizleme

    /// <summary>
    /// Kaydedilmeden önce veriyi şemaya göre süzer: tanımsız alanlar atılır, tipler ve uzunluklar sınırlanır.
    /// Böylece veritabanına yalnızca şemanın tanıdığı yapı yazılır.
    /// </summary>
    public static JsonObject Sanitize(FormSchema schema, JsonElement data)
    {
        var result = new JsonObject();
        if (data.ValueKind != JsonValueKind.Object) return result;

        foreach (var f in schema.AllFields)
        {
            if (FieldTypes.IsDisplayOnly(f.Type) || !data.TryGetProperty(f.Id, out var v) || v.ValueKind == JsonValueKind.Null)
                continue;

            JsonNode? clean = f.Type switch
            {
                FieldTypes.Text or FieldTypes.Textarea => v.ValueKind == JsonValueKind.String ? Trunc(v.GetString(), f.MaxLength ?? MaxTextLength) : null,
                FieldTypes.Date => v.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(v.GetString(), "yyyy-MM-dd", out _) ? v.GetString() : null,
                FieldTypes.Time => v.ValueKind == JsonValueKind.String && TimeOnly.TryParseExact(v.GetString(), "HH:mm", out _) ? v.GetString() : null,
                FieldTypes.Number => v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null,
                FieldTypes.Checkbox => v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null,
                FieldTypes.Choice => SanitizeChoice(f.Options ?? [], v),
                FieldTypes.Checklist => SanitizeChecklist(f, v),
                FieldTypes.RiskScore => SanitizeRisk(f, v),
                FieldTypes.Table => SanitizeTable(f, v),
                _ => null,
            };
            if (clean is not null) result[f.Id] = clean;
        }
        return result;
    }

    private static string? Trunc(string? s, int max) => s is null ? null : s.Length > max ? s[..max] : s;

    private static JsonObject? SanitizeChoice(List<OptionDef> options, JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Object) return null;
        var allowed = options.Select(o => o.Value).ToHashSet();
        var selected = new JsonArray();
        var seen = new HashSet<string>();
        if (v.TryGetProperty("selected", out var sel) && sel.ValueKind == JsonValueKind.Array)
            foreach (var s in sel.EnumerateArray())
                if (s.ValueKind == JsonValueKind.String && allowed.Contains(s.GetString()!) && seen.Add(s.GetString()!))
                    selected.Add(s.GetString());
        // Kilitli seçenekler her zaman seçilidir.
        foreach (var o in options.Where(o => o.Locked && seen.Add(o.Value))) selected.Add(o.Value);

        var obj = new JsonObject { ["selected"] = selected };
        if (v.TryGetProperty("other", out var other) && other.ValueKind == JsonValueKind.String && other.GetString() is { Length: > 0 } text)
            obj["other"] = Trunc(text, 500);
        return obj;
    }

    private static JsonObject? SanitizeChecklist(FieldDef f, JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Object) return null;
        var answers = (f.Answers ?? []).Select(a => a.Value).ToHashSet();
        var result = new JsonObject();
        foreach (var item in f.Items ?? [])
        {
            if (!v.TryGetProperty(item.Id, out var iv) || iv.ValueKind != JsonValueKind.Object) continue;
            var obj = new JsonObject();
            if (iv.TryGetProperty("answer", out var a) && a.ValueKind == JsonValueKind.String && answers.Contains(a.GetString()!))
                obj["answer"] = a.GetString();
            if (item.Options is { Count: > 0 } && iv.TryGetProperty("options", out var o) && o.ValueKind == JsonValueKind.Array)
            {
                var allowed = item.Options.Select(x => x.Value).ToHashSet();
                obj["options"] = new JsonArray(o.EnumerateArray()
                    .Where(x => x.ValueKind == JsonValueKind.String && allowed.Contains(x.GetString()!))
                    .Select(x => x.GetString()).Distinct().Select(x => (JsonNode?)x).ToArray());
            }
            if (iv.TryGetProperty("input", out var inp) && inp.ValueKind == JsonValueKind.String && item.InputLabel is not null)
                obj["input"] = Trunc(inp.GetString(), 300);
            if (iv.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String && n.GetString() is { Length: > 0 })
                obj["note"] = Trunc(n.GetString(), 1000);
            if (obj.Count > 0) result[item.Id] = obj;
        }
        return result;
    }

    private static JsonObject? SanitizeRisk(FieldDef f, JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Object) return null;
        var result = new JsonObject();
        foreach (var factor in f.Factors ?? [])
            if (v.TryGetProperty(factor.Id, out var x) && x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out var n))
                result[factor.Id] = n;
        return result;
    }

    private static JsonArray? SanitizeTable(FieldDef f, JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array) return null;
        var cols = f.TableColumns ?? [];
        var rows = new JsonArray();
        foreach (var row in v.EnumerateArray().Take(Math.Min(f.MaxRows ?? MaxTableRows, MaxTableRows)))
        {
            if (row.ValueKind != JsonValueKind.Object) continue;
            var obj = new JsonObject();
            foreach (var c in cols)
                if (row.TryGetProperty(c.Id, out var cell) && cell.ValueKind == JsonValueKind.String)
                    obj[c.Id] = Trunc(cell.GetString(), 1000);
            rows.Add(obj);
        }
        return rows;
    }

    // ------------------------------------------------------------------ veri doğrulama

    public static List<FormIssue> Validate(FormSchema schema, JsonElement data)
    {
        var issues = new List<FormIssue>();
        foreach (var s in schema.Sections)
        foreach (var f in s.Fields)
        {
            if (FieldTypes.IsDisplayOnly(f.Type)) continue;
            var has = data.ValueKind == JsonValueKind.Object && data.TryGetProperty(f.Id, out var v) && v.ValueKind != JsonValueKind.Null;
            var value = has ? data.GetProperty(f.Id) : default;
            void Add(string msg, string? item = null) => issues.Add(new FormIssue(s.Id, f.Id, item, msg));

            switch (f.Type)
            {
                case FieldTypes.Text or FieldTypes.Textarea or FieldTypes.Date or FieldTypes.Time:
                    if (f.Required && (!has || string.IsNullOrWhiteSpace(value.GetString()))) Add($"{f.Label}: zorunlu alan.");
                    break;

                case FieldTypes.Number:
                    if (!has) { if (f.Required) Add($"{f.Label}: zorunlu alan."); break; }
                    var num = value.GetDouble();
                    if (f.Min is { } min && num < min || f.Max is { } max && num > max)
                        Add($"{f.Label}: {Fmt(f.Min)}–{Fmt(f.Max)} arasında olmalı.");
                    break;

                case FieldTypes.Checkbox:
                    if (f.Required && (!has || !value.GetBoolean())) Add($"{f.Label}: onaylanmalı.");
                    break;

                case FieldTypes.Choice:
                {
                    // Kilitli seçenekler (örn. "Risk Kontrol Listesi tüm işlerde") veri kaydedilmemiş olsa da seçili sayılır.
                    var selected = SelectedValues(value);
                    selected.UnionWith(f.Options?.Where(o => o.Locked).Select(o => o.Value) ?? []);
                    if (f.Required && selected.Count == 0) Add($"{f.Label}: en az bir seçim yapılmalı.");
                    var otherOpt = f.Options?.FirstOrDefault(o => o.Other && selected.Contains(o.Value));
                    if (otherOpt is not null && (!has || !value.TryGetProperty("other", out var ot) || string.IsNullOrWhiteSpace(ot.GetString())))
                        Add($"{f.Label}: “{otherOpt.Label}” seçildi, açıklamasını yazın.");
                    break;
                }

                case FieldTypes.Checklist:
                    foreach (var item in f.Items ?? [])
                    {
                        var label = item.Code is null ? Short(item.Label) : $"{item.Code}) {Short(item.Label)}";
                        JsonElement iv = default;
                        var answered = has && value.TryGetProperty(item.Id, out iv) && iv.TryGetProperty("answer", out _);
                        var answer = answered ? iv.GetProperty("answer").GetString() : null;
                        if (f.Required && answer is null) { Add($"{label}: cevaplanmadı.", item.Id); continue; }
                        if (answer is not null && (f.BlockingAnswers?.Contains(answer) ?? false))
                        {
                            var ansLabel = f.Answers?.FirstOrDefault(a => a.Value == answer)?.Label ?? answer;
                            Add($"{label}: “{ansLabel}” işaretli. Bu madde giderilmeden form gönderilemez.", item.Id);
                        }
                        var positive = answer is not null && answer == f.Answers?.FirstOrDefault()?.Value;
                        if (positive && item.OptionsRequired
                            && (!iv.TryGetProperty("options", out var opts) || opts.GetArrayLength() == 0))
                            Add($"{label}: temin edilenleri işaretleyin.", item.Id);
                        if (positive && item.InputLabel is not null
                            && (!iv.TryGetProperty("input", out var inp) || string.IsNullOrWhiteSpace(inp.GetString())))
                            Add($"{label}: {item.InputLabel} yazılmalı.", item.Id);
                    }
                    break;

                case FieldTypes.RiskScore:
                    foreach (var factor in f.Factors ?? [])
                    {
                        if (!has || !value.TryGetProperty(factor.Id, out var fv)) { if (f.Required) Add($"{f.Label}: “{factor.Label}” girilmeli."); continue; }
                        var n = fv.GetInt32();
                        if (n < factor.Min || n > factor.Max) Add($"{factor.Label}: {factor.Min}–{factor.Max} arasında olmalı.");
                    }
                    break;

                case FieldTypes.Table:
                {
                    var rows = has ? value.EnumerateArray().ToList() : [];
                    var filled = rows.Where(r => r.EnumerateObject().Any(p => !string.IsNullOrWhiteSpace(p.Value.GetString()))).ToList();
                    var minRows = f.MinRows ?? (f.Required ? 1 : 0);
                    if (filled.Count < minRows) Add($"{f.Label}: en az {minRows} satır doldurulmalı.");
                    for (var i = 0; i < filled.Count; i++)
                        foreach (var c in (f.TableColumns ?? []).Where(c => c.Required))
                            if (!filled[i].TryGetProperty(c.Id, out var cell) || string.IsNullOrWhiteSpace(cell.GetString()))
                                Add($"{f.Label}: {i + 1}. satırda “{c.Label}” boş.");
                    break;
                }
            }
        }

        foreach (var r in schema.Rules.Where(r => r.Type == RuleTypes.RequireOptionWhenRisk))
        {
            var score = RiskScore(schema, data, r.RiskField!);
            if (score is null || score < r.AtLeast) continue;
            var selected = data.ValueKind == JsonValueKind.Object && data.TryGetProperty(r.Field!, out var fv) ? SelectedValues(fv) : [];
            if (!r.AnyOf!.Any(selected.Contains))
            {
                var section = schema.Sections.First(s => s.Fields.Any(f => f.Id == r.Field));
                issues.Add(new FormIssue(section.Id, r.Field, null, r.Message.Replace("{score}", score.Value.ToString(CultureInfo.InvariantCulture))));
            }
        }
        return issues;
    }

    private static string Fmt(double? d) => d?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
    private static string Short(string s) => s.Length <= 70 ? s : s[..67].TrimEnd() + "…";

    public static HashSet<string> SelectedValues(JsonElement choiceValue) =>
        choiceValue.ValueKind == JsonValueKind.Object && choiceValue.TryGetProperty("selected", out var sel) && sel.ValueKind == JsonValueKind.Array
            ? sel.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToHashSet()
            : [];

    // ------------------------------------------------------------------ hesaplamalar

    /// <summary>Risk skoru: faktörlerin toplamı. Eksik faktör varsa null.</summary>
    public static int? RiskScore(FormSchema schema, JsonElement data, string fieldId)
    {
        var f = schema.AllFields.FirstOrDefault(x => x.Id == fieldId && x.Type == FieldTypes.RiskScore);
        if (f is null || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(fieldId, out var v) || v.ValueKind != JsonValueKind.Object)
            return null;
        var total = 0;
        foreach (var factor in f.Factors ?? [])
        {
            if (!v.TryGetProperty(factor.Id, out var x) || !x.TryGetInt32(out var n)) return null;
            total += n;
        }
        return total;
    }

    public static BandDef? RiskBand(FieldDef f, int score) => f.Bands?.OrderBy(b => b.Max).FirstOrDefault(b => score <= b.Max);

    /// <summary>
    /// Ana formdaki seçimlere göre karta bağlanması gereken ek form şablonları, şemadaki sırayla.
    /// Kilitli seçenekler ve "Diğer" açıklamaları bu hesaba katılır.
    /// </summary>
    public static List<(string TemplateCode, string SourceLabel)> RequiredAttachments(FormSchema schema, JsonElement data)
    {
        var result = new List<(string, string)>();
        var seen = new HashSet<string>();
        foreach (var f in schema.AllFields.Where(f => f.Type == FieldTypes.Choice))
        {
            var selected = data.ValueKind == JsonValueKind.Object && data.TryGetProperty(f.Id, out var v) ? SelectedValues(v) : [];
            foreach (var o in f.Options ?? [])
            {
                if (!(selected.Contains(o.Value) || o.Locked)) continue;
                foreach (var code in o.Attach ?? [])
                    if (seen.Add(code)) result.Add((code, o.Label));
            }
        }
        return result;
    }

    /// <summary>Seçilmiş ama dijital karşılığı olmayan seçenekler (kâğıt formla yürütülür uyarısı için).</summary>
    public static List<string> SelectedWithoutForm(FormSchema schema, JsonElement data, string fieldId)
    {
        var f = schema.AllFields.FirstOrDefault(x => x.Id == fieldId);
        if (f?.Options is null || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty(fieldId, out var v)) return [];
        var selected = SelectedValues(v);
        return f.Options.Where(o => selected.Contains(o.Value) && o.Attach is not { Count: > 0 }).Select(o => o.Label).ToList();
    }
}
