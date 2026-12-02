using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services;

// Generation only. Reuse the same bounded candidates and model order; never infer extra places or repeat inference.
public static class PlannerRecovery
{
    static string Key(AiItineraryDestination visit)=>DalatPlanningIdentity.NameKey(visit.LocationName);
    static HashSet<string> Visits(AiItineraryResponse p)=>p.Days.SelectMany(d=>d.Destinations).Where(d=>d.ActivityType=="visit").Select(Key).ToHashSet();
    static string[] Anchors(AiItineraryResponse p)=>p.Days.SelectMany(day=>day.Destinations
        .Where(d=>d.ActivityType is "meal" or "logistics" && !d.LocationName.StartsWith("Dự phòng di chuyển") && !d.LocationName.StartsWith("Nghỉ / chuẩn bị"))
        .Select(d=>$"{day.DayNumber}|{d.ActivityType}|{d.LocationName}|{d.ExpectedArrivalTime}|{d.DurationMinutes}")).Order().ToArray();
    public static void RestoreAnchors(AiItineraryResponse source,AiItineraryResponse trial)
    {
        foreach (var day in source.Days)
        {
            var trialDay = trial.Days.SingleOrDefault(d => d.DayNumber == day.DayNumber);
            if (trialDay == null) continue;

            var groups = day.Destinations.Where(d => d.ActivityType is "meal" or "logistics" &&
                !d.LocationName.StartsWith("Dự phòng di chuyển") && !d.LocationName.StartsWith("Nghỉ / chuẩn bị"))
                .GroupBy(d => (d.ActivityType, d.LocationName));
            foreach (var group in groups)
            {
                var anchors = group.OrderBy(d => TimeOnly.Parse(d.ExpectedArrivalTime)).ToArray();
                var targets = trialDay.Destinations.Where(d => (d.ActivityType, d.LocationName) == group.Key)
                    .OrderBy(d => TimeOnly.Parse(d.ExpectedArrivalTime)).ToArray();
                // Match repeated waiting slots in time order. Missing anchors fail recovery acceptance.
                if (anchors.Length != targets.Length) continue;

                foreach (var (anchor, target) in anchors.Zip(targets))
                {
                    target.ExpectedArrivalTime = anchor.ExpectedArrivalTime;
                    target.DurationMinutes = anchor.DurationMinutes;
                    target.Notes = anchor.Notes;
                    var begin = TimeOnly.Parse(target.ExpectedArrivalTime).ToTimeSpan().TotalMinutes;
                    var end = begin + target.DurationMinutes;
                    trialDay.Destinations.RemoveAll(d => d != target &&
                        (d.ActivityType == "rest" || d.ActivityType == "logistics" && d.LocationName.StartsWith("Dự phòng di chuyển")) &&
                        TimeOnly.Parse(d.ExpectedArrivalTime).ToTimeSpan().TotalMinutes < end &&
                        TimeOnly.Parse(d.ExpectedArrivalTime).ToTimeSpan().TotalMinutes + d.DurationMinutes > begin);
                }
            }
        }
    }
    public static async Task<AiItineraryResponse> Improve(AiItineraryRequest input,AiItineraryResponse initial,
        Func<IReadOnlyCollection<string>,Task<AiItineraryResponse>> rebuild)
    {
        if(input.Pace=="relaxed" || initial.Estimation?.NeedsAdjustment!=false)return initial;
        var best=initial;var excluded=new HashSet<string>();var trace=initial.SchedulerObservations.ToList();
        var examined=initial;
        for(var attempt=0;attempt<3;attempt++)
        {
            var dropped=examined.SchedulerObservations.Where(o=>o.Step.Code is "dropped_timing" or "dropped_verification").Select(o=>o.Name).ToArray();
            var added=false;foreach(var name in dropped)added|=excluded.Add(name);
            if(!added)break;
            AiItineraryResponse trial;
            try {trial=await rebuild(excluded);}
            catch(ArgumentException){break;} // An invalid trial cannot make an already valid generation fail.
            examined=trial;
            var previous=Visits(best);var next=Visits(trial);
            if(trial.Estimation?.NeedsAdjustment!=false || next.Count<=previous.Count || !previous.IsSubsetOf(next) ||
                trial.Days.Sum(d=>d.Destinations.Count(v=>v.ActivityType=="visit"))!=next.Count ||
                input.Budget is decimal budget && (trial.Estimation.CoreTotal?.Lower??0)>budget && (best.Estimation!.CoreTotal?.Lower??0)<=budget ||
                !Anchors(best).SequenceEqual(Anchors(trial)))continue;
            // Preserve why an earlier attempt failed as well as the actual final selection chain.
            foreach(var observation in trace.Where(o=>o.Step.Code is "dropped_timing" or "dropped_verification"))
                if(!trial.SchedulerObservations.Contains(observation))trial.SchedulerObservations.Insert(0,observation);
            foreach(var visit in trial.Days.SelectMany(d=>d.Destinations).Where(d=>d.ActivityType=="visit" && !previous.Contains(Key(d))))
                trial.SchedulerObservations.Add(new(visit.PlaceId??"",visit.LocationName,new(trial.Days.Single(d=>d.Destinations.Contains(visit)).DayNumber,
                    "recovery","selected_recovery","Bổ sung sau lượt loại điểm; đã kiểm tra lại di chuyển dự trù, giữ các điểm còn phù hợp và mốc cố định.")));
            best=trial;trace=trial.SchedulerObservations.ToList();
        }
        return best;
    }
}
