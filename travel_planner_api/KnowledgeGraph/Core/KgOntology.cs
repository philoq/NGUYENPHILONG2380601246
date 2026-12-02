using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgOntology
{
    public static KgOntology Default { get; } = Load();
    public static KgOntology Operations { get; } = Load("TravelPlannerAPI.KnowledgeGraph.ontology.v1_1.json");
    public static KgOntology Pricing { get; } = Load("TravelPlannerAPI.KnowledgeGraph.ontology.v1_2.json");
    public static KgOntology ForVersion(string version) => version switch
    {
        "1.0.0" => Default, "1.1.0" => Operations, "1.2.0" => Pricing,
        _ => throw new ArgumentException("Phiên bản hợp đồng KG chưa được hỗ trợ.")
    };
    public string Version { get; }
    public string ContentHash { get; }
    public JsonElement Contract { get; }
    public IReadOnlyDictionary<string, JsonElement> Nodes { get; }
    public IReadOnlyDictionary<string, JsonElement> Relations { get; }
    public IReadOnlyDictionary<string, JsonElement> Scalars { get; }
    public HashSet<string> ImplementedTypes { get; }
    public HashSet<string> ImplementedRelations { get; }

    private KgOntology(string json)
    {
        Contract = JsonDocument.Parse(json).RootElement.Clone();
        Version = Contract.GetProperty("schemaVersion").GetString()!; ContentHash = Hash(json);
        Nodes = Contract.GetProperty("nodes").EnumerateArray().ToDictionary(n => n.GetProperty("type").GetString()!);
        Relations = Contract.GetProperty("relations").EnumerateArray().ToDictionary(n => n.GetProperty("type").GetString()!);
        var core = Contract.GetProperty("coreProfile");
        ImplementedTypes = Strings(core.GetProperty("businessTypes")).ToHashSet(StringComparer.Ordinal);
        ImplementedRelations = Strings(core.GetProperty("relationshipPredicates")).ToHashSet(StringComparer.Ordinal);
        Scalars = core.GetProperty("scalarPredicates").EnumerateArray().ToDictionary(n => n.GetProperty("code").GetString()!);
        foreach (var relation in Relations.Values)
        {
            if (Strings(relation.GetProperty("from")).Concat(Strings(relation.GetProperty("to"))).Any(t => !Nodes.ContainsKey(t)))
                throw new InvalidOperationException("Ontology có quan hệ trỏ tới loại không tồn tại.");
            var count = relation.GetProperty("cardinality");
            foreach (var direction in new[] { "in", "out" })
                if (count.GetProperty(direction + "Min").GetInt32() < 0 || count.GetProperty(direction + "Max").ValueKind != JsonValueKind.Null &&
                    count.GetProperty(direction + "Max").GetInt32() < count.GetProperty(direction + "Min").GetInt32())
                    throw new InvalidOperationException("Ontology có cardinality không hợp lệ.");
        }
        if (ImplementedTypes.Any(t => !Nodes.ContainsKey(t)) || ImplementedRelations.Any(r => !Relations.ContainsKey(r)))
            throw new InvalidOperationException("Core profile không khớp registry.");
    }
    private static KgOntology Load(string resource = "TravelPlannerAPI.KnowledgeGraph.ontology.json")
    {
        using var stream = typeof(KgOntology).Assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream); return new(reader.ReadToEnd());
    }
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    internal static string HashJson(object value) => Hash(System.Text.Json.JsonSerializer.Serialize(value));
    public static IEnumerable<string> Strings(JsonElement value) => value.EnumerateArray().Select(x => x.GetString()!);
    public static string Context(params (string Key, string Value)[] values) => JsonSerializer.Serialize(
        new SortedDictionary<string, string>(values.ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal));

    public void ValidateEntity(KgEntity entity)
    {
        if (entity.Id == Guid.Empty || entity.ContractVersion != Version || !ImplementedTypes.Contains(entity.TypeCode) ||
            entity.Visibility is not ("public" or "control") || entity.Lifecycle is not ("active" or "retired" or "merged"))
            throw new ArgumentException("Thực thể chưa được triển khai hoặc không đúng hợp đồng KG-1.");
    }
    public void ValidateAssertion(KgAssertion assertion, KgEntity subject, KgEntity? target)
    {
        // An additive 1.1 assertion may refer to existing 1.0 identities without rewriting their IDs/version.
        ForVersion(subject.ContractVersion).ValidateEntity(subject);
        if (target != null) ForVersion(target.ContractVersion).ValidateEntity(target);
        bool Compatible(KgEntity e) => e.ContractVersion == Version || Version == "1.1.0" && e.ContractVersion == "1.0.0" ||
            Version=="1.2.0" && e.ContractVersion is "1.0.0" or "1.1.0";
        if (!Compatible(subject) || target != null && !Compatible(target))
            throw new ArgumentException("Không được diễn giải quan hệ cũ bằng thực thể thuộc hợp đồng mới.");
        if (assertion.ContractVersion != Version || assertion.SubjectId != subject.Id || assertion.ObjectId != target?.Id ||
            assertion.ReviewState is not ("extracted" or "validated" or "quarantined" or "retracted") ||
            assertion.EvidenceStatus is not ("supported" or "conflicting" or "insufficient") ||
            assertion.KnowledgeClass is not ("sourced" or "derived" or "planning_assumption" or "user_report") ||
            assertion.ValidFrom.HasValue && assertion.ValidTo.HasValue && assertion.ValidTo <= assertion.ValidFrom ||
            assertion.RecordedTo < assertion.RecordedAt)
            throw new ArgumentException("Khẳng định sai danh tính, trạng thái hoặc khoảng thời gian; KG-1 chưa cho công bố fact.");
        var isEntity = ImplementedRelations.Contains(assertion.PredicateCode);
        if (!isEntity && !Scalars.ContainsKey(assertion.PredicateCode)) throw new ArgumentException("Predicate chưa hỗ trợ ghi dữ liệu trong KG-1.");
        var definition = isEntity ? Relations[assertion.PredicateCode] : Scalars[assertion.PredicateCode];
        if (!Strings(definition.GetProperty("from")).Contains(subject.TypeCode)) throw new ArgumentException("Sai loại chủ thể của quan hệ.");
        if (isEntity)
        {
            if (target == null || !Strings(definition.GetProperty("to")).Contains(target.TypeCode) || assertion.ScalarType != null ||
                assertion.ScalarText != null || assertion.ScalarInteger != null || assertion.UnitCode != null)
                throw new ArgumentException("Sai loại đích hoặc vi phạm object/scalar XOR.");
        }
        else
        {
            var kind = definition.GetProperty("valueKind").GetString();
            if (target != null || assertion.ObjectId != null || assertion.ScalarType != kind ||
                kind == "text" && (string.IsNullOrWhiteSpace(assertion.ScalarText) || assertion.ScalarText.Length > 1000 || assertion.ScalarInteger != null) ||
                kind == "integer" && (assertion.ScalarText != null || assertion.ScalarInteger == null || assertion.ScalarInteger < definition.GetProperty("minimum").GetInt64() || assertion.ScalarInteger > definition.GetProperty("maximum").GetInt64()) ||
                assertion.UnitCode != definition.GetProperty("unitCode").GetString())
                throw new ArgumentException("Giá trị, kiểu hoặc đơn vị scalar không đúng hợp đồng.");
            if (assertion.PredicateCode != "LEGACY_KIND" && assertion.KnowledgeClass != "planning_assumption")
                throw new ArgumentException("Khu vực lập lịch và thời lượng cũ phải giữ là giả định.");
        }
        using var context = JsonDocument.Parse(assertion.ContextJson);
        if (context.RootElement.ValueKind != JsonValueKind.Object || Strings(definition.GetProperty("contextKeys")).Any(k =>
                !context.RootElement.TryGetProperty(k, out var value) || value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString())) ||
            assertion.ContextHash != Hash(assertion.ContextJson)) throw new ArgumentException("Thiếu ngữ cảnh bắt buộc hoặc context hash không khớp.");
    }
}
