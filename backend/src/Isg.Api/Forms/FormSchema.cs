using System.Text.Json;
using System.Text.Json.Serialization;

namespace Isg.Api.Forms;

/// <summary>
/// Kâğıt iş izni formlarının veri olarak tanımı. Formlar kod değiştirmeden eklenip sürümlenebilir;
/// ileride yapay zekâ ile fotoğraftan üretilecek taslaklar da bu yapıyı kullanır.
/// </summary>
public sealed class FormSchema
{
    public required string Title { get; set; }
    public string? Subtitle { get; set; }
    public string? DocumentNo { get; set; }

    /// <summary>Formun üstündeki açıklama metni.</summary>
    public string? Intro { get; set; }

    public List<SectionDef> Sections { get; set; } = [];

    /// <summary>Alanlar arası kurallar (örn. risk skoru yüksekse JSA zorunlu).</summary>
    public List<RuleDef> Rules { get; set; } = [];

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        WriteIndented = false,
    };

    public static FormSchema Parse(string json) =>
        JsonSerializer.Deserialize<FormSchema>(json, Json) ?? throw new JsonException("Şema boş.");

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public IEnumerable<FieldDef> AllFields => Sections.SelectMany(s => s.Fields);
}

public sealed class SectionDef
{
    public required string Id { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public List<FieldDef> Fields { get; set; } = [];
}

public static class FieldTypes
{
    public const string Text = "text";
    public const string Textarea = "textarea";
    public const string Number = "number";
    public const string Date = "date";
    public const string Time = "time";
    public const string Checkbox = "checkbox";
    public const string Choice = "choice";
    public const string Checklist = "checklist";
    public const string RiskScore = "riskScore";
    public const string Table = "table";
    public const string Signature = "signature";
    public const string Info = "info";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        Text, Textarea, Number, Date, Time, Checkbox, Choice, Checklist, RiskScore, Table, Signature, Info,
    };

    /// <summary>Veri tutmayan, yalnızca gösterim amaçlı alanlar.</summary>
    public static bool IsDisplayOnly(string type) => type is Signature or Info;
}

public sealed class FieldDef
{
    public required string Id { get; set; }
    public required string Type { get; set; }
    public string? Label { get; set; }
    public string? Help { get; set; }
    public bool Required { get; set; }

    // text / textarea
    public int? MaxLength { get; set; }
    public string? Placeholder { get; set; }

    // number
    public double? Min { get; set; }
    public double? Max { get; set; }

    // choice
    public bool Multiple { get; set; }
    public List<OptionDef>? Options { get; set; }

    /// <summary>Seçeneklerin kaç sütunda gösterileceği (yalnızca görünüm).</summary>
    public int? ColumnCount { get; set; }

    // checklist
    public List<OptionDef>? Answers { get; set; }
    public List<ChecklistItem>? Items { get; set; }

    /// <summary>Bu cevaplardan biri seçiliyse form gönderilemez (örn. "Uygun değil").</summary>
    public List<string>? BlockingAnswers { get; set; }

    // riskScore
    public List<FactorDef>? Factors { get; set; }
    public List<BandDef>? Bands { get; set; }

    // table
    public List<ColumnDef>? TableColumns { get; set; }
    public int? MinRows { get; set; }
    public int? MaxRows { get; set; }

    // signature
    /// <summary>İmzalayacak rol (Role enum adı) ya da serbest etiket.</summary>
    public string? SignerRole { get; set; }
    public string? Statement { get; set; }

    /// <summary>İmza alanının hangi aşamada atılacağı: start (başlangıç), close (kapanış), extend (uzatma), team (ekip beyanı).</summary>
    public string? Stage { get; set; }

    // info
    public string? Text { get; set; }
}

public sealed class OptionDef
{
    public required string Value { get; set; }
    public required string Label { get; set; }

    /// <summary>"Diğer" gibi seçildiğinde açıklama yazılması gereken seçenek.</summary>
    public bool Other { get; set; }

    /// <summary>Her zaman seçili ve kaldırılamaz (örn. "Risk Kontrol Listesi tüm işlerde doldurulur").</summary>
    public bool Locked { get; set; }

    /// <summary>Seçildiğinde karta bağlanacak ek form şablonlarının kodları.</summary>
    public List<string>? Attach { get; set; }

    public string? Detail { get; set; }
    public string? Tone { get; set; }
}

public sealed class ChecklistItem
{
    public required string Id { get; set; }
    public string? Code { get; set; }
    public required string Label { get; set; }
    public string? Detail { get; set; }

    /// <summary>Maddenin içinde işaretlenecek alt seçenekler (örn. temin edilen KKD'ler).</summary>
    public List<OptionDef>? Options { get; set; }

    /// <summary>Madde "uygun" ise en az bir alt seçenek işaretlenmeli.</summary>
    public bool OptionsRequired { get; set; }

    /// <summary>Maddeye bağlı serbest metin (örn. gözcünün adı soyadı).</summary>
    public string? InputLabel { get; set; }
}

public sealed class FactorDef
{
    public required string Id { get; set; }
    public required string Label { get; set; }
    public int Min { get; set; }
    public int Max { get; set; }
    public string? Help { get; set; }
}

public sealed class BandDef
{
    /// <summary>Bu banda giren en yüksek skor (dahil).</summary>
    public int Max { get; set; }
    public required string Label { get; set; }
    public string? Tone { get; set; }
}

public sealed class ColumnDef
{
    public required string Id { get; set; }
    public required string Label { get; set; }
    public string Type { get; set; } = FieldTypes.Text;
    public bool Required { get; set; }
}

public static class RuleTypes
{
    /// <summary>Risk skoru eşiğe ulaştığında bir seçim alanında belirtilen seçeneklerden en az biri zorunlu olur.</summary>
    public const string RequireOptionWhenRisk = "requireOptionWhenRisk";
}

public sealed class RuleDef
{
    public required string Type { get; set; }
    public string? RiskField { get; set; }
    public int? AtLeast { get; set; }
    public string? Field { get; set; }

    /// <summary>Bu seçeneklerden en az biri seçili olmalı (örn. JSA veya yazılı prosedür).</summary>
    public List<string>? AnyOf { get; set; }

    /// <summary>"{score}" yer tutucusu hesaplanan skorla değiştirilir.</summary>
    public required string Message { get; set; }
}
