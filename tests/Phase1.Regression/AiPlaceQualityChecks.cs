using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class AiPlaceQualityChecks
{
    public static async Task Run()
    {
        var checks=0;
        void Check(bool ok,string message) { if(!ok)throw new Exception(message);checks++; }
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase("quality-"+Guid.NewGuid())
            .ConfigureWarnings(w=>w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning)).Options);
        db.Users.Add(new User { UserId=1,Username="quality-fixture",Email="quality@example.invalid",PasswordHash="unused" });
        LocationCatalogEntry Entry(int id,string name,string address,string city,string scope="name_address",string status="approved") => new() {
            Id=id,LocationId=id,Location=new Location {LocationId=id,Name=name,Address=address},City=city,CityKey=LocationCatalogService.Key(city),
            NormalizedName=LocationCatalogService.Key(name),VerificationScope=scope,Status=status,IsActive=true,SourceUrl="https://example.invalid/source" };
        db.LocationCatalogEntries.AddRange(Entry(1,"Café Tùng","6 Khu Hòa Bình, Đà Lạt","Đà Lạt"),
            Entry(2,"Bảo tàng Điêu khắc Chăm","2 đường 2 Tháng 9, Đà Nẵng","Đà Nẵng"),
            Entry(3,"Bảo tàng mẫu","Địa chỉ mẫu, Nha Trang","Nha Trang","name_only"),
            Entry(4,"Chùa mẫu","Địa chỉ mẫu, Nha Trang","Nha Trang",status:"pending"));
        await db.SaveChangesAsync();
        AiItineraryResponse Plan(string name,string address="") => new() {Title="Fixture",PlanningInput=new AiItineraryRequest {Destination="Nha Trang",NumberOfDays=1,NumberOfPeople=1},
            Days=[new() {DayNumber=1,Destinations=[new() {LocationName=name,Address=address,ExpectedArrivalTime="08:00",DurationMinutes=60}]}] };
        var quality=new AiPlaceQuality(db);
        var valid=Plan("Café Tùng","6 Khu Hòa Bình, Đà Lạt");
        await quality.Apply("Đà Lạt",valid);
        Check(valid.PlaceValidation?.Matched==1 && valid.Days[0].Destinations[0].PlaceValidation?.CatalogId==1,"approved exact name/address matched");
        var generic=Plan("Nhà hàng địa phương");await quality.Apply("Nha Trang",generic);
        Check(generic.PlaceValidation?.Unverified==1 && generic.PlaceValidation.Conflicts==0,"generic is unverified, not conflict");
        Check(generic.Days[0].Destinations[0].PlaceValidation!.Reasons.Any(r=>r.Contains("chung chung")),"generic reason");
        var malformed=Plan("Bảo tàng_marine life");await quality.Apply("Nha Trang",malformed);
        Check(malformed.Days[0].Destinations[0].PlaceValidation!.Reasons.Any(r=>r.Contains("bất thường")),"malformed name reason");
        var sameName=Plan("Bảo tàng Điêu khắc Chăm");await quality.Apply("Nha Trang",sameName);
        Check(sameName.PlaceValidation?.Conflicts==0 && sameName.PlaceValidation.Unverified==1,"name alone never proves wrong city");
        var conflict=Plan("Bảo tàng Điêu khắc Chăm","2 đường 2 Tháng 9, TP. Đà Nẵng");await quality.Apply("Nha Trang",conflict);
        Check(conflict.PlaceValidation?.Conflicts==1,"explicit other city blocks");
        var street=Plan("Điểm mẫu","12 đường Đà Nẵng, Nha Trang");await quality.Apply("Nha Trang",street);
        Check(street.PlaceValidation?.Conflicts==0,"street containing city name does not block");
        var unknown=Plan("Nhà thờ Đá","Nha Trang, Khánh Hòa");await quality.Apply("Nha Trang",unknown);
        Check(unknown.PlaceValidation?.Conflicts==0,"province is not confused with different city");
        foreach(var (name,address) in new[]{("Bảo tàng mẫu","Địa chỉ mẫu, Nha Trang"),("Chùa mẫu","Địa chỉ mẫu, Nha Trang"),("Café Tùng","Địa chỉ khác, Đà Lạt")}) {
            var p=Plan(name,address);await quality.Apply(name=="Café Tùng"?"Đà Lạt":"Nha Trang",p);
            Check(p.PlaceValidation?.Matched==0,"pending/name-only/different address is not a match");
        }
        var forged=Plan("Không có trong danh mục","Nha Trang");
        forged.Days[0].Destinations[0].LocationId=1;forged.Days[0].Destinations[0].SourceUrl="https://trusted.example";
        forged.Days[0].Destinations[0].PlaceValidation=new("catalog_matched",[],1);
        await quality.Apply("Nha Trang",forged);
        Check(forged.PlaceValidation?.Matched==0 && forged.Days[0].Destinations[0].PlaceValidation?.CatalogId==null,"forged source/ID/status ignored");
        var missing=Plan("Điểm mới");await quality.Apply(null,missing);
        Check(missing.PlaceValidation?.Unverified==1 && missing.PlaceValidation.Conflicts==0,"missing legacy destination remains unverified");
        var meal=Plan("Ăn trưa");await quality.Apply("Nha Trang",meal);
        Check(meal.PlaceValidation?.Unverified==0,"meal placeholder excluded");
        var cemetery=Plan("Nghĩa trang mẫu");await quality.Apply("Nha Trang",cemetery);
        Check(cemetery.PlaceValidation?.Unverified==1,"proper name starting nghi is not logistics");
        // Actual save boundary: client removes/forges labels, server recomputes and writes nothing.
        var service=new AiItineraryService(db,new GeminiService(new HttpClient(),new ConfigurationBuilder().Build()));
        conflict.PlaceValidation=null;conflict.Days[0].Destinations[0].PlaceValidation=new("catalog_matched",[]);
        try { await service.SaveGeneratedItineraryAsync(new AiSaveRequest {GeneratedData=conflict},1);throw new Exception("conflicting save accepted"); }
        catch(ArgumentException ex) { Check(ex.Message.Contains("mâu thuẫn"),"save rejected using server classification"); }
        Check(!await db.Itineraries.AnyAsync() && !await db.ItineraryDays.AnyAsync(),"conflicting save creates no records");
        await service.SaveGeneratedItineraryAsync(new AiSaveRequest {GeneratedData=generic},1);
        Check(await db.Itineraries.CountAsync()==1,"unverified suggestion remains savable");
        Check((await db.ItineraryDestinations.SingleAsync()).Notes!.Contains("Tên chung chung"),"server warning survives saving");
        db.LocationCatalogEntries.Add(Entry(55,"Café Tùng","6 Khu Hòa Bình, Đà Lạt","Đà Lạt"));await db.SaveChangesAsync();
        await quality.Apply("Đà Lạt",valid);
        Check(valid.PlaceValidation?.Matched==0 && valid.PlaceValidation.Unverified==1,"ambiguous catalog does not pick first entry");
        Console.WriteLine($"AI place quality: {checks} assertions passed; no external providers or real SQL used.");
    }
}
