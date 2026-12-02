using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace TravelPlannerAPI.KnowledgeGraph;

public static class KgPricingPilot
{
    public static async Task<KgPricingIntakeResult> Run(KgPricingIntake intake,bool commit,CancellationToken ct,string? expectedHash=null)
    {
        using var stream=typeof(KgPricingPilot).Assembly.GetManifestResourceStream("TravelPlannerAPI.KnowledgeGraph.pricing-pilot.json")!;
        var request=(await JsonSerializer.DeserializeAsync<KgPricingIntakeRequest>(stream,new JsonSerializerOptions(JsonSerializerDefaults.Web),ct))!;
        var preview=await intake.Import(request with { Commit=false,PreviewHash=null },ct);
        if(commit && expectedHash!=null && expectedHash!=preview.PreviewHash) throw new DbUpdateConcurrencyException("Danh tính hoặc nội dung đã đổi; xem trước lại dữ liệu nguồn.");
        return commit?await intake.Import(request with { Commit=true,PreviewHash=preview.PreviewHash },ct):preview;
    }
}
