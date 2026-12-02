using System.Text.Json;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Services;

internal static class SharedPlaceSelectionChecks
{
    public static void Run()
    {
        int checks=0;void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;}
        ModelCatalogChoice Place(string id,string name,double? lat,double? lon,string kind="attraction",bool identity=false,bool operation=false,bool approved=true,bool active=true,bool riskAvailable=true,string city="nhatrang",int? minutes=null)=>
            new(id,name,"Địa chỉ "+id,new string('x',100),kind,new(city,kind,name,"Địa chỉ "+id,lat,lon,minutes,approved,active,identity,operation,riskAvailable));
        var a=Place("catalog:1","Bắc A",12.27,109.20);var b=Place("catalog:2","Bắc B",12.275,109.20);
        var c=Place("catalog:3","Nam C",12.24,109.20);var d=Place("catalog:4","Nam D",12.245,109.20);
        var held=Place("catalog:5","Điểm đang đóng",12.271,109.20,operation:true);
        var ambiguous=Place("catalog:6","Chi nhánh mâu thuẫn",12.271,109.20,identity:true);
        var missing=Place("catalog:7","Thiếu tọa độ",null,null);
        var cafe=Place("catalog:8","Cà phê",null,null,"cafe");
        var pool=new[]{a,b,c,d,held,ambiguous,missing,cafe};
        Check(PlannerPlaceSelection.HoldReason(held,"nhatrang")=="held_operation","operation hold not enforced");
        Check(PlannerPlaceSelection.HoldReason(ambiguous,"nhatrang")=="held_identity","identity hold not enforced");
        Check(PlannerPlaceSelection.HoldReason(missing,"nhatrang")=="missing_coordinates","unknown attraction located by guess");
        Check(PlannerPlaceSelection.HoldReason(cafe,"nhatrang")==null,"unlocated cafe incorrectly given a geographic hold");
        Check(PlannerPlaceSelection.HoldReason(Place("pending","Pending",12.2,109.2,approved:false),"nhatrang")=="not_approved","pending selected");
        Check(PlannerPlaceSelection.HoldReason(Place("inactive","Inactive",12.2,109.2,active:false),"nhatrang")=="not_approved","inactive selected");
        Check(PlannerPlaceSelection.HoldReason(Place("unknown","Unknown risk",12.2,109.2,riskAvailable:false),"nhatrang")=="risk_unavailable","risk outage silently accepted");
        Check(PlannerPlaceSelection.HoldReason(a,"danang")=="identity_mismatch","cross-city candidate selected");
        Check(PlannerPlaceSelection.HoldReason(Place("dinh2","Dinh II",12.2,109.2),"nhatrang","Dinh 1")=="ordinal_mismatch","ordinal intent ignored");
        var groups=PlannerPlaceSelection.Groups([a,b,c,d,missing,cafe],2.5);
        Check(groups[a.PlaceId]==groups[b.PlaceId] && groups[c.PlaceId]==groups[d.PlaceId] && groups[a.PlaceId]!=groups[c.PlaceId],"nearby pairs not grouped separately");
        Check(!groups.ContainsKey(missing.PlaceId)&&!groups.ContainsKey(cafe.PlaceId),"missing coordinates assigned to a group");
        var chain=new[]{Place("x","X",12.00,109.2),Place("y","Y",12.015,109.2),Place("z","Z",12.03,109.2)};
        Check(PlannerPlaceSelection.Groups(chain,2).Values.Distinct().Count()==2,"single-link chain formed an oversized cluster");
        var preferred=new string?[]{a.PlaceId,c.PlaceId,b.PlaceId,d.PlaceId};
        Check(PlannerPlaceSelection.Rank([c,b,d],null,preferred,a.Planning,groups,a.PlaceId).First().PlaceId==b.PlaceId,"model order overrode nearby group");
        Check(PlannerPlaceSelection.Rank([a,b,c,d],"Nam D",preferred,null,groups).First().PlaceId==d.PlaceId,"explicit preference ignored");
        Check(JsonSerializer.Serialize(held).Contains("Planning")==false && !JsonSerializer.Serialize(held).Contains("OperationRisk"),"internal risk metadata sent to model");
        AiItineraryResponse Plan()=>new(){Title="Fixture",Days=[new(){DayNumber=1,Destinations=preferred.Select((id,i)=>{var p=pool.Single(p=>p.PlaceId==id);return new AiItineraryDestination{PlaceId=id,LocationName=p.Name,Address=p.Address,ExpectedArrivalTime=$"{8+i*2:00}:00",ActivityType="visit",DurationMinutes=60};}).ToList()},new(){DayNumber=2}]};
        var input=new AiItineraryRequest{Destination="Nha Trang",NumberOfDays=2};
        var plan=Plan();NhaTrangBalancedSchedule.Apply(input,plan,pool);
        var first=plan.Days[0].Destinations.Where(p=>p.ActivityType=="visit" && p.PlaceId!=cafe.PlaceId).Select(p=>p.PlaceId).ToArray();
        var second=plan.Days[1].Destinations.Where(p=>p.ActivityType=="visit" && p.PlaceId!=cafe.PlaceId).Select(p=>p.PlaceId).ToArray();
        Check(first.SequenceEqual(new[]{a.PlaceId,b.PlaceId}) && second.SequenceEqual(new[]{c.PlaceId,d.PlaceId}),"schedule still alternates north/south");
        Check(!plan.Days.SelectMany(day=>day.Destinations).Any(p=>new[]{held.PlaceId,ambiguous.PlaceId,missing.PlaceId}.Contains(p.PlaceId)),"held/unlocated attraction in final schedule");
        Check(first.Concat(second).Distinct().Count()==4,"repeated attraction after grouping");
        ItineraryTimePolicy.ValidateWindow(input,plan);checks++;
        var shuffled=Plan();NhaTrangBalancedSchedule.Apply(input,shuffled,pool.Reverse().ToArray());
        Check(string.Join("|",shuffled.Days.SelectMany(day=>day.Destinations).Select(p=>p.PlaceId))==string.Join("|",plan.Days.SelectMany(day=>day.Destinations).Select(p=>p.PlaceId)),"input order makes output unstable");
        var geometryDistance=PlannerPlaceSelection.Distance(a.Planning,b.Planning)!;
        var baselineDistance=PlannerPlaceSelection.Distance(a.Planning,c.Planning)!;
        Check(geometryDistance<baselineDistance/2,"chosen pair does not improve straight-line travel");
        var hotelAnchor=PlannerPlaceSelection.Rank([a,b,c,d],null,preferred,d.Planning,groups).First();
        Check(hotelAnchor.PlaceId==d.PlaceId,"canonical hotel anchor ignored");
        var heldOnly=Plan();NhaTrangBalancedSchedule.Apply(input,heldOnly,[a with{Planning=a.Planning! with{OperationRisk=true}},b with{Planning=b.Planning! with{OperationRisk=true}},c with{Planning=c.Planning! with{OperationRisk=true}},d with{Planning=d.Planning! with{OperationRisk=true}}]);
        Check(heldOnly.Days.SelectMany(day=>day.Destinations).All(p=>p.PlaceId==null),"insufficient pool fallback restored held places");
        var manifest=JsonSerializer.Deserialize<NhaTrangCatalogMaintenance.Manifest>(File.ReadAllText("docs/data/nha-trang-reviewed-20261124.json"),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        var real=manifest.Items.Where(i=>i.Approve).Select((item,i)=>{var p=item.Draft;return new ModelCatalogChoice("catalog:"+(i+100),p.Name,p.Address,ApprovedActivityContent.Resolve(p.SeedKey,p.Name,p.Address,p.SourceUrl),p.Kind,new("nhatrang",p.Kind,p.Name,p.Address,p.Latitude,p.Longitude));}).ToArray();
        var realAttractions=real.Where(p=>p.Kind=="attraction").ToArray();
        var alternating=new[]{realAttractions[0],realAttractions[2],realAttractions[1],realAttractions[3]};
        var realPlan=new AiItineraryResponse{Title="Nha Trang fixture",Days=[new(){DayNumber=1,Destinations=alternating.Select((p,i)=>new AiItineraryDestination{PlaceId=p.PlaceId,LocationName=p.Name,Address=p.Address,ExpectedArrivalTime=$"{8+i*2:00}:00",ActivityType="visit",DurationMinutes=60}).ToList()},new(){DayNumber=2}]};
        NhaTrangBalancedSchedule.Apply(input,realPlan,real);
        var selectedPairs=realPlan.Days.Select(day=>day.Destinations.Where(p=>realAttractions.Any(c=>c.PlaceId==p.PlaceId)).Select(p=>real.Single(c=>c.PlaceId==p.PlaceId)).ToArray()).ToArray();
        var beforeKm=PlannerPlaceSelection.Distance(alternating[0].Planning,alternating[1].Planning)!.Value+PlannerPlaceSelection.Distance(alternating[2].Planning,alternating[3].Planning)!.Value;
        var afterKm=selectedPairs.Sum(pair=>PlannerPlaceSelection.Distance(pair[0].Planning,pair[1].Planning)!.Value);
        Check(afterKm<beforeKm && selectedPairs.All(pair=>pair.Length==2),"actual Nha Trang coordinates do not improve alternating fixture");
        Directory.CreateDirectory("tmp");File.WriteAllText("tmp/shared-place-selection-evidence.json",JsonSerializer.Serialize(new{baseline="alternating candidate-order fixture, not an observed road route",beforeStraightKm=beforeKm,afterStraightKm=afterKm,days=selectedPairs.Select((pair,i)=>new{day=i+1,places=pair.Select(p=>new{p.PlaceId,p.Name,p.Planning!.Latitude,p.Planning.Longitude})})},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"Shared place selection: {checks} checks passed; synthetic geometry, no database/network.");
    }
}
