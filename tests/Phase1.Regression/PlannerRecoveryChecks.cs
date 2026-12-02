using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Services;

internal static class PlannerRecoveryChecks
{
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);}
    static AiItineraryResponse Plan(bool extra=false,string lunch="12:00",string survivor="A",string? dropped="B")
    {
        var plan=new AiItineraryResponse{Estimation=new(){NeedsAdjustment=false},Days=[new(){DayNumber=1,Destinations=[
            new(){PlaceId="catalog:1",LocationName=survivor,ActivityType="visit",ExpectedArrivalTime="09:00",DurationMinutes=60},
            new(){LocationName="Ăn trưa",ActivityType="meal",ExpectedArrivalTime=lunch,DurationMinutes=60}]}]};
        if(extra)plan.Days[0].Destinations.Insert(1,new(){PlaceId="catalog:3",LocationName="C",ActivityType="visit",ExpectedArrivalTime="10:30",DurationMinutes=60});
        if(dropped!=null)plan.SchedulerObservations.Add(new("catalog:2",dropped,new(1,"estimate","dropped_timing","Synthetic insufficient travel time")));
        return plan;
    }
    public static async Task Run()
    {
        var request=new AiItineraryRequest{Destination="Đà Lạt",NumberOfDays=1};var initial=Plan();var calls=0;
        var improved=await PlannerRecovery.Improve(request,initial,excluded=>{calls++;Check(excluded.Contains("B"),"retry excludes actual failed place without changing source status");return Task.FromResult(Plan(extra:true,dropped:null));});
        Check(calls==1 && improved.Days[0].Destinations.Count==3 && improved.SchedulerObservations.Any(o=>o.Step.Code=="selected_recovery") && improved.SchedulerObservations.Any(o=>o.Step.Code=="dropped_timing"),"recovery adds a point and retains actual rejection provenance");
        var wrongMeal=await PlannerRecovery.Improve(request,Plan(),_=>Task.FromResult(Plan(extra:true,lunch:"12:30",dropped:null)));
        Check(wrongMeal.Days[0].Destinations.Count==2,"a larger plan cannot move a fixed meal to win recovery");
        const string waiting = "Chờ nhận phòng / nghỉ gần nơi ở";
        var originalWaits = Plan();
        var trialWaits = Plan(extra:true,dropped:null);
        originalWaits.Days[0].Destinations.AddRange([
            new(){LocationName=waiting,ActivityType="logistics",ExpectedArrivalTime="11:00",DurationMinutes=60,Notes="Before lunch"},
            new(){LocationName=waiting,ActivityType="logistics",ExpectedArrivalTime="13:00",DurationMinutes=30,Notes="After lunch"}]);
        trialWaits.Days[0].Destinations.AddRange([
            new(){LocationName=waiting,ActivityType="logistics",ExpectedArrivalTime="13:15",DurationMinutes=15},
            new(){LocationName=waiting,ActivityType="logistics",ExpectedArrivalTime="11:15",DurationMinutes=45}]);
        PlannerRecovery.RestoreAnchors(originalWaits,trialWaits);
        var restored = trialWaits.Days[0].Destinations.Where(d=>d.LocationName==waiting).OrderBy(d=>d.ExpectedArrivalTime).ToArray();
        Check(restored.Select(d=>(d.ExpectedArrivalTime,d.DurationMinutes,d.Notes)).SequenceEqual(
            originalWaits.Days[0].Destinations.Where(d=>d.LocationName==waiting).Select(d=>(d.ExpectedArrivalTime,d.DurationMinutes,d.Notes))),
            "recovery preserves both same-name waiting slots and their separate times, durations and notes");
        var lost=await PlannerRecovery.Improve(request,initial,_=>Task.FromResult(Plan(extra:true,survivor:"OTHER",dropped:null)));
        Check(ReferenceEquals(lost,initial),"recovery cannot replace a surviving visit merely to increase count");
        var duplicate=Plan(extra:true,dropped:null);duplicate.Days[0].Destinations[1].LocationName="A";
        Check(ReferenceEquals(await PlannerRecovery.Improve(request,initial,_=>Task.FromResult(duplicate)),initial),"duplicate names do not count as extra activities");
        var unknown=Plan(extra:true,dropped:null);unknown.Estimation!.NeedsAdjustment=true;
        Check(ReferenceEquals(await PlannerRecovery.Improve(request,initial,_=>Task.FromResult(unknown)),initial),"unresolved estimate conflicts cannot win recovery");
        Check(ReferenceEquals(await PlannerRecovery.Improve(request,initial,_=>throw new ArgumentException("Invalid trial")),initial),"invalid retry retains the already valid original schedule");
        var overBudget=Plan(extra:true,dropped:null);overBudget.Estimation!.CoreTotal=new(200,300);initial.Estimation!.CoreTotal=new(50,80);request.Budget=100;
        Check(ReferenceEquals(await PlannerRecovery.Improve(request,initial,_=>Task.FromResult(overBudget)),initial),"recovery cannot introduce a new known budget overrun just to add a point");request.Budget=null;
        calls=0;await PlannerRecovery.Improve(request,initial,_=>{calls++;return Task.FromResult(Plan(dropped:"FAILED"+calls));});
        Check(calls==3,"recovery work is bounded to three trials");
        request.Pace="relaxed";calls=0;await PlannerRecovery.Improve(request,initial,_=>{calls++;return Task.FromResult(Plan());});Check(calls==0,"relaxed pace preserves intentional free time");
        request.Pace="balanced";await PlannerRecovery.Improve(request,Plan(dropped:null),_=>{calls++;return Task.FromResult(Plan());});Check(calls==0,"no recovery without an actual failed scheduling observation");
        var filtered=CuratedDalatPlanner.Plan(new(){Destination="Đà Lạt",NumberOfDays=3,ArrivalTime="06:00",DepartureTime="21:00"},estimateExcludedNames:["Thác Datanla"]);
        Check(!filtered.Days.SelectMany(d=>d.Destinations).Any(d=>d.LocationName=="Thác Datanla") && filtered.SchedulerObservations.Any(o=>o.Step.Code=="excluded_estimate") && !filtered.SchedulerObservations.Any(o=>o.Name=="Thác Datanla" && o.Step.Code=="held_operation"),"failed estimates stay separate from source operation cautions");
    }
}
