using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace TravelPlannerAPI.Hubs;

// Tracks active local connections so removing a member also revokes live subscriptions.
public sealed class TripConnectionRegistry
{
    private readonly ConcurrentDictionary<(string Hub, string Connection, string Trip), int> _subscriptions = new();
    private readonly IHubContext<ItineraryHub> _itineraryHub;
    private readonly IHubContext<LocationHub> _locationHub;

    public TripConnectionRegistry(IHubContext<ItineraryHub> itineraryHub, IHubContext<LocationHub> locationHub)
    {
        _itineraryHub = itineraryHub;
        _locationHub = locationHub;
    }

    public void Join(string hub, string connection, string trip, int userId) =>
        _subscriptions[(hub, connection, trip)] = userId;

    public void Leave(string hub, string connection, string trip) =>
        _subscriptions.TryRemove((hub, connection, trip), out _);

    public void Disconnect(string hub, string connection)
    {
        foreach (var key in _subscriptions.Keys.Where(k => k.Hub == hub && k.Connection == connection))
            _subscriptions.TryRemove(key, out _);
    }

    public async Task RevokeAsync(int itineraryId, int userId)
    {
        var trip = itineraryId.ToString();
        foreach (var entry in _subscriptions.Where(s => s.Key.Trip == trip && s.Value == userId).ToArray())
        {
            var groups = entry.Key.Hub == nameof(ItineraryHub) ? _itineraryHub.Groups : _locationHub.Groups;
            await groups.RemoveFromGroupAsync(entry.Key.Connection, trip);
            _subscriptions.TryRemove(entry.Key, out _);
        }
    }
}
