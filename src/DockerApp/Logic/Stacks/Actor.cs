using Base.Service;

namespace DockerApp.Stacks;

/// <summary>Who does something, as the history says it (V1-BUILD "Tables"): a person, or an AI with the chat or client it came from. The update window and Docker itself are made by their own code.</summary>
public sealed record Actor(string Kind, string Id, string? Chat)
{
    public static Actor Of(Caller caller) => caller.Via == Via.Browser ? new("person", caller.Name, null) : new("ai", caller.Name, caller.Client);
}
