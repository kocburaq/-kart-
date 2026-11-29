using System.Text.Json;
using System.Text.Json.Nodes;
using Isg.Api.Forms;

namespace Isg.Api.Tests;

/// <summary>Veritabanı gerektirmeyen form motoru testleri.</summary>
public class FormEngineTests
{
    private static readonly List<BuiltInTemplate> BuiltIns = BuiltInTemplate.LoadAll();
    private static FormSchema Schema(string code) => BuiltIns.Single(t => t.Code == code).Schema;
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement;
    private static JsonElement J(JsonNode node) => JsonDocument.Parse(node.ToJsonString()).RootElement;

    [Fact]
    public void All_built_in_templates_are_valid_and_cross_references_resolve()
    {
        Assert.Equal(["ana-is-izni", "yuksekte-calisma", "sicak-islem", "kapali-alan", "kurtarma-plani", "jsa"], BuiltIns.Select(t => t.Code));
        var codes = BuiltIns.Select(t => t.Code).ToHashSet();
        foreach (var t in BuiltIns)
            Assert.True(FormEngine.ValidateSchema(t.Schema, codes) is [], $"{t.Code}: {string.Join(" | ", FormEngine.ValidateSchema(t.Schema, codes))}");
    }

    [Fact]
    public void Main_form_matches_paper_form_counts()
    {
        var s = Schema("ana-is-izni");
        int Options(string id) => s.AllFields.Single(f => f.Id == id).Options!.Count;
        Assert.Equal(14, Options("isTehlikeleri"));
        Assert.Equal(18, Options("ortamTehlikeleri"));
        Assert.Equal(23, Options("onlemler"));
        Assert.Equal(23, Options("kkd"));
        Assert.Equal(18, Options("ekIzinler"));
        Assert.Equal("ABCDEFGHIJKLMN", string.Concat(s.AllFields.Single(f => f.Id == "riskKontrol").Items!.Select(i => i.Code)));
    }

    [Theory]
    [InlineData("yuksekte-calisma", 27)]
    [InlineData("sicak-islem", 14)]
    [InlineData("kapali-alan", 14)]
    public void Supplement_checklists_match_paper_item_counts(string code, int items) =>
        Assert.Equal(items, Schema(code).AllFields.Single(f => f.Type == FieldTypes.Checklist).Items!.Count);

    [Fact]
    public void Sanitize_drops_unknown_fields_and_invalid_options_and_forces_locked_options()
    {
        var s = Schema("ana-is-izni");
        var clean = FormEngine.Sanitize(s, J("""
            {
              "uniteYerEkipman": "Hat 2 dolum",
              "hacker": "<script>",
              "kontrolYontemi": { "selected": ["jsa", "uydurma"] },
              "riskSkoru": { "kazaSonucu": 3, "x": 9 },
              "riskKontrol": { "A": { "answer": "evet" }, "B": { "answer": "belki" }, "Z": { "answer": "evet" } }
            }
            """));

        Assert.False(clean.ContainsKey("hacker"));
        Assert.Equal(["jsa", "risk-kontrol-listesi"], clean["kontrolYontemi"]!["selected"]!.AsArray().Select(x => (string)x!));
        Assert.Equal("""{"kazaSonucu":3}""", clean["riskSkoru"]!.ToJsonString());
        Assert.Equal("""{"A":{"answer":"evet"}}""", clean["riskKontrol"]!.ToJsonString());
    }

    [Fact]
    public void Locked_option_counts_as_selected_even_before_first_save()
    {
        var s = Schema("ana-is-izni");
        var data = FormFiller.Fill(s);
        data.Remove("kontrolYontemi");
        Assert.DoesNotContain(FormEngine.Validate(s, J(FormEngine.Sanitize(s, J(data)))), i => i.FieldId == "kontrolYontemi");
    }

    [Fact]
    public void Blocking_answer_prevents_submission()
    {
        var s = Schema("sicak-islem");
        var data = FormFiller.Fill(s);
        data["kontrol"]!["m06"]!["answer"] = "uygun-degil";
        var issues = FormEngine.Validate(s, J(FormEngine.Sanitize(s, J(data))));
        var issue = Assert.Single(issues);
        Assert.Equal("m06", issue.ItemId);
        Assert.Contains("Uygun değil", issue.Message);
    }

    [Fact]
    public void Positive_answer_requires_sub_options_and_input_where_defined()
    {
        var s = Schema("kapali-alan");
        var data = FormFiller.Fill(s);
        data["kontrol"]!["m05"]!.AsObject().Remove("options");
        data["kontrol"]!["m07"]!.AsObject().Remove("input");
        var issues = FormEngine.Validate(s, J(FormEngine.Sanitize(s, J(data))));
        Assert.Equal(["m05", "m07"], issues.Select(i => i.ItemId));

        // "Gereksiz" işaretlenen maddede alt seçenek istenmez.
        data["kontrol"]!["m05"]!["answer"] = "gereksiz";
        data["kontrol"]!["m07"]!["answer"] = "gereksiz";
        Assert.Empty(FormEngine.Validate(s, J(FormEngine.Sanitize(s, J(data)))));
    }

    [Fact]
    public void Other_option_needs_description()
    {
        var s = Schema("ana-is-izni");
        var data = FormFiller.Fill(s);
        data["kkd"] = new JsonObject { ["selected"] = new JsonArray("baret", "diger") };
        Assert.Contains(FormEngine.Validate(s, J(FormEngine.Sanitize(s, J(data)))), i => i.FieldId == "kkd");

        data["kkd"]!["other"] = "Erime önleyici önlük";
        Assert.DoesNotContain(FormEngine.Validate(s, J(FormEngine.Sanitize(s, J(data)))), i => i.FieldId == "kkd");
    }

    [Theory]
    [InlineData(2, 1, 1, null, true)]       // 4: düşük risk, JSA gerekmez
    [InlineData(3, 1, 1, null, false)]      // 5: orta risk, JSA/SOP yok
    [InlineData(3, 1, 1, "jsa", true)]
    [InlineData(6, 2, 2, "sop", true)]      // 10: yazılı prosedür JSA yerine geçer
    public void Medium_or_high_risk_requires_jsa_or_sop(int kaza, int siklik, int karmasiklik, string? method, bool ok)
    {
        var s = Schema("ana-is-izni");
        var data = FormFiller.Fill(s);
        data["riskSkoru"] = new JsonObject { ["kazaSonucu"] = kaza, ["siklik"] = siklik, ["karmasiklik"] = karmasiklik };
        data["kontrolYontemi"] = new JsonObject { ["selected"] = method is null ? new JsonArray() : new JsonArray(method) };
        var issues = FormEngine.Validate(s, J(FormEngine.Sanitize(s, J(data))));
        Assert.Equal(ok, !issues.Any(i => i.FieldId == "kontrolYontemi"));
    }

    [Fact]
    public void Risk_factor_out_of_range_is_reported()
    {
        var s = Schema("ana-is-izni");
        var data = FormFiller.Fill(s);
        data["riskSkoru"] = new JsonObject { ["kazaSonucu"] = 9, ["siklik"] = 0, ["karmasiklik"] = 0 };
        Assert.Contains(FormEngine.Validate(s, J(FormEngine.Sanitize(s, J(data)))), i => i.Message.Contains("0–6"));
    }

    [Fact]
    public void Confined_space_attaches_permit_and_rescue_plan_once()
    {
        var s = Schema("ana-is-izni");
        var data = J("""{ "ekIzinler": { "selected": ["kurtarma-plani", "sinirlandirilmis-alan", "sicak-islem", "kaldirma-plani"] }, "kontrolYontemi": { "selected": ["jsa"] } }""");
        var codes = FormEngine.RequiredAttachments(s, data).Select(a => a.TemplateCode);
        Assert.Equal(["jsa", "sicak-islem", "kurtarma-plani", "kapali-alan"], codes);
        Assert.Equal(["Kaldırma Planı"], FormEngine.SelectedWithoutForm(s, data, "ekIzinler"));
    }

    [Fact]
    public void Table_requires_filled_rows_with_required_columns()
    {
        var s = Schema("jsa");
        var data = FormFiller.Fill(s);
        data["adimlar"] = new JsonArray(new JsonObject { ["adim"] = "Kaynak", ["tehlike"] = "Yangın", ["onlemler"] = "" , ["sorumlu"] = "Usta" });
        var issues = FormEngine.Validate(s, J(FormEngine.Sanitize(s, J(data))));
        Assert.Contains(issues, i => i.Message.Contains("Önlemler"));

        data["adimlar"] = new JsonArray();
        Assert.Contains(FormEngine.Validate(s, J(FormEngine.Sanitize(s, J(data)))), i => i.Message.Contains("en az 1 satır"));
    }

    [Fact]
    public void Schema_validation_catches_structural_mistakes()
    {
        var bad = new FormSchema
        {
            Title = "Deneme",
            Sections =
            [
                new SectionDef
                {
                    Id = "a", Title = "A", Fields =
                    [
                        new FieldDef { Id = "x", Type = "text", Label = "X" },
                        new FieldDef { Id = "x", Type = "text", Label = "Tekrar" },
                        new FieldDef { Id = "y", Type = "bilinmeyen", Label = "Y" },
                        new FieldDef { Id = "z", Type = "choice", Label = "Z", Options = [new OptionDef { Value = "o", Label = "O", Attach = ["yok-boyle-sablon"] }] },
                    ],
                },
            ],
        };
        var errors = FormEngine.ValidateSchema(bad, new HashSet<string> { "jsa" });
        Assert.Equal(3, errors.Count);
    }
}

/// <summary>Bir şemayı doğrulamadan geçecek şekilde dolduran test yardımcısı.</summary>
public static class FormFiller
{
    public static JsonObject Fill(FormSchema schema)
    {
        var data = new JsonObject();
        foreach (var f in schema.AllFields)
        {
            switch (f.Type)
            {
                case FieldTypes.Text or FieldTypes.Textarea:
                    data[f.Id] = "Test değeri"; break;
                case FieldTypes.Number:
                    data[f.Id] = f.Min ?? 0; break;
                case FieldTypes.Choice:
                    var first = f.Options!.First(o => !o.Other && o.Attach is null);
                    data[f.Id] = new JsonObject { ["selected"] = new JsonArray(first.Value) }; break;
                case FieldTypes.Checklist:
                    var list = new JsonObject();
                    foreach (var item in f.Items!)
                    {
                        var entry = new JsonObject { ["answer"] = f.Answers![0].Value };
                        if (item.Options is { Count: > 0 }) entry["options"] = new JsonArray(item.Options[0].Value);
                        if (item.InputLabel is not null) entry["input"] = "Ad Soyad";
                        list[item.Id] = entry;
                    }
                    data[f.Id] = list; break;
                case FieldTypes.RiskScore:
                    data[f.Id] = new JsonObject(f.Factors!.Select(x => KeyValuePair.Create(x.Id, (JsonNode?)x.Min))); break;
                case FieldTypes.Table:
                    data[f.Id] = new JsonArray(new JsonObject(f.TableColumns!.Select(c => KeyValuePair.Create(c.Id, (JsonNode?)"x")))); break;
            }
        }
        return data;
    }
}
