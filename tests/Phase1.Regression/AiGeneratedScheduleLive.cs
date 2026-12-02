using System.Text.Json;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Services;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;

internal static class AiGeneratedScheduleLive
{
    public static async Task Run(int days=1,bool catalog=false)
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddInMemoryCollection(new Dictionary<string,string?> {
            ["AI:Provider"]="Ollama",["Ollama:BaseUrl"]="http://127.0.0.1:11434",["Ollama:Model"]="qwen2.5:7b",
            ["Ollama:TimeoutSeconds"]="180"}).Build();
        using var http=new HttpClient{Timeout=TimeSpan.FromMinutes(4)};var model=new GeminiService(http,config);
        Directory.CreateDirectory("tmp/generated-schedule-live");
        try {
            var input=new AiItineraryRequest{Destination="Nha Trang",NumberOfDays=days,NumberOfPeople=1,StartDate=new DateOnly(2026,11,24)};
            await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
            var result=catalog?await new AiItineraryService(db,model).GenerateItineraryAsync(input):await model.GenerateItineraryAsync(input);
            await File.WriteAllTextAsync($"tmp/generated-schedule-live/result-{days}d-{(catalog?"catalog":"model")}.json",JsonSerializer.Serialize(result));
            Console.WriteLine(JsonSerializer.Serialize(new{Days=days,Activities=result!.Days.Sum(d=>d.Destinations.Count),MissingDuration=result.Days.SelectMany(d=>d.Destinations).Count(d=>d.DurationMinutes==null),result.RequiresPlaceReview,Matched=result.PlaceValidation?.Matched,Outside=result.UnscheduledSuggestions.Count,Items=result.Days.SelectMany(d=>d.Destinations.Select(p=>new{d.DayNumber,p.LocationName,p.PlaceId,p.DurationMinutes}))}));
        } catch(Exception ex){Console.WriteLine(ex.GetType().Name+": "+ex.Message);}
        await File.WriteAllTextAsync("tmp/generated-schedule-live/validation.json",JsonSerializer.Serialize(model.GenerationValidationErrors));
        foreach(var error in model.GenerationValidationErrors)Console.WriteLine("Validation: "+error);
    }
}
