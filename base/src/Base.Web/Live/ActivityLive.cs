using System.Text.Json;
using Base.Service;
using Base.Web.Notifications;

namespace Base.Web;

/// <summary>
/// Tells the open pages when what the app runs changes (decision 775): the event <c>activity</c> on the person's own topic, the one stream of the bell, so no new connection and no polling. Its data is the whole list that person sees,
/// <c>[{"l":"Update Calendar","p":40}]</c> (<c>p</c> is the whole percent, left out when not known); an empty list means the ring goes. <c>b-notify</c> draws the ring and the lines in the person menu from it.
/// </summary>
public static class ActivityLive
{
    public const string EventName = "activity";

    /// <summary>Connects a list to the channel: every change is published to the people it concerns who have a page open.</summary>
    public static ActivityList Wire(ActivityList list, LiveHub live)
    {
        list.Changed += scope =>
        {
            if (scope.Person is { } one) { Tell(list, live, one); return; }
            foreach (var topic in live.TopicsStartingWith(Notifier.Topic(Guid.Empty)[..^32]))
                if (Guid.TryParseExact(topic[^32..], "N", out var person)) Tell(list, live, person);
        };
        return list;
    }

    private static void Tell(ActivityList list, LiveHub live, Guid person) => live.Publish(Notifier.Topic(person), EventName, Data(list.For(person)));

    public static string Data(IReadOnlyList<ActivityView> list)
    {
        var rows = new List<Dictionary<string, object>>(list.Count);
        foreach (var a in list)
        {
            var row = new Dictionary<string, object> { ["l"] = a.Label };
            if (a.Percent is { } p) row["p"] = p;
            rows.Add(row);
        }
        return JsonSerializer.Serialize(rows);
    }
}
