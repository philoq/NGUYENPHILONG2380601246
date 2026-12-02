using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgUpdateValue(Guid FactId,Guid EvidenceId,Guid DocumentVersionId,string DocumentHash,string? Language,string ValueJson,string Locator);
public sealed record KgFieldDelta(string Field,string Status,KgUpdateValue[] Before,KgUpdateValue[] After);
public static class KgSemanticDiff
{
    public const string Version="kg6-semantic-diff-v1";
    private static string Text(string value)=>Regex.Replace(value.Normalize(NormalizationForm.FormC).Trim(),@"\s+"," ").ToLowerInvariant();
    public static string Canonical(string field,string? language,string json)
    {
        using var doc=JsonDocument.Parse(json);var v=doc.RootElement;
        string Serialize(JsonElement e)=>e.ValueKind switch{
            JsonValueKind.Object=>"{"+string.Join(",",e.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal).Select(p=>JsonSerializer.Serialize(p.Name)+":"+Serialize(p.Value)))+"}",
            JsonValueKind.Array=>"["+string.Join(",",e.EnumerateArray().Select(Serialize))+"]",
            JsonValueKind.Number=>e.TryGetDecimal(out var n)?n.ToString("G29",CultureInfo.InvariantCulture):e.GetDouble().ToString("R",CultureInfo.InvariantCulture),
            _=>e.GetRawText()};
        var value=field is "name" or "alias" or "address"?Text(v.GetProperty("text").GetString()!):Serialize(v);
        // Equivalence only inside an already identified source item; never used to link or merge entities.
        if(field is "name" or "alias" && PlaceNameSearch.DinhOrdinal(value) is int ordinal)
            value=Regex.Replace(value,@"\bdinh[\s-]*(?:so\s+)?(?:[0-9]{1,4}|[ivxlcdm]+)(?=$|[\s,;:.()\-])","dinh "+ordinal,RegexOptions.CultureInvariant);
        return (language??"und").ToLowerInvariant()+":"+value;
    }
    public static KgFieldDelta[] Compare(IReadOnlyList<(string Field,KgUpdateValue Value)> before,IReadOnlyList<(string Field,KgUpdateValue Value)> after)
    {
        return new[]{"name","alias","address","coordinate","instance_of"}.Select(field=>{
            var left=before.Where(f=>f.Field==field).Select(f=>f.Value).OrderBy(v=>v.FactId).ToArray();
            var right=after.Where(f=>f.Field==field).Select(f=>f.Value).OrderBy(v=>v.FactId).ToArray();
            HashSet<string> Keys(KgUpdateValue[] values)=>values.Select(v=>Canonical(field,v.Language,v.ValueJson)).ToHashSet(StringComparer.Ordinal);
            var a=Keys(left);var b=Keys(right);
            var status=field=="coordinate" && b.Count>1?"conflicted":a.SetEquals(b)?"unchanged":b.Count==0?"missing_in_latest_revision":a.Count==0?"added":"changed";
            return new KgFieldDelta(field,status,left,right);
        }).ToArray();
    }
}
