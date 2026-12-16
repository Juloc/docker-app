using System.Text.RegularExpressions;
using Base.Core;

namespace DockerApp.Stacks;

/// <summary>The checks of a stack's name and of the kinds, one place (the table says the same, DATA-01).</summary>
public static partial class StackNames
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,62}\z")] private static partial Regex Pattern();

    public static bool IsValid(string? name) => name is not null && Pattern().IsMatch(name);

    public static readonly string[] Kinds = ["family", "foreign", "core"];
    public static readonly string[] Authors = ["person", "ai", "window", "adopt", "schedule"];
}

/// <summary>A stack as the table holds it.</summary>
public sealed record StackRow(Guid Id, string Name, string Kind, DateTimeOffset AdoptedAt, int? CurrentVersion, bool AutoUpdate, string? Address, string? Database, string? Reach = null);

/// <summary>One version of a stack: the Compose file, its settings (the .env text, opened from its seal; never leave the server unmasked), who made it and the image fingerprints.</summary>
public sealed record StackVersion(Guid Id, Guid StackId, int Version, string Compose, string Env, string Note, string AuthorKind, string AuthorId, string? Chat, IReadOnlyDictionary<string, string> Digests, DateTimeOffset CreatedAt);

/// <summary>A new stack. Checks itself: every wrong field at once (FORM-02).</summary>
public sealed record NewStack(string Name, string Kind, string? Address = null, string? Database = null)
{
    public Error? Check()
    {
        var v = new Validator();
        if (!StackNames.IsValid(Name)) v.Fail("name", Validator.NotValid);
        v.OneOf("kind", Kind, StackNames.Kinds);
        if (Address is not null) v.Text("address", Address, 253);
        if (Database is not null) v.Text("database", Database, 63);
        return v.Error;
    }
}

/// <summary>A new version of a stack (its number is the next one). The file is not trimmed or changed; the settings are the .env text.</summary>
public sealed record NewVersion(string Compose, string Env, string Note, string AuthorKind, string AuthorId, string? Chat = null)
{
    public const int MaxCompose = 262144, MaxEnv = 65536;

    public Error? Check()
    {
        var v = new Validator();
        if (string.IsNullOrWhiteSpace(Compose)) v.Fail("compose", Validator.Required);
        else if (Compose.Length > MaxCompose) v.Fail("compose", Validator.TooLong);
        if ((Env ?? "").Length > MaxEnv) v.Fail("env", Validator.TooLong);
        v.OptionalText("note", Note, 500);
        v.OneOf("author", AuthorKind, StackNames.Authors);
        if ((AuthorId ?? "").Length > 64) v.Fail("author_id", Validator.TooLong);
        if (Chat is { Length: > 100 }) v.Fail("chat", Validator.TooLong);
        return v.Error;
    }
}

/// <summary>A line of the history: who (a person, an AI with its chat, the update window, Docker), what, on which stack and target, and how it went.</summary>
public sealed record HistoryEntry(string WhoKind, string WhoId, string? Chat, string Action, string? Stack, string? Target, string Result, Guid? CopyId = null, string? UndoState = null)
{
    public static readonly string[] WhoKinds = ["person", "ai", "window", "docker"];
    public static readonly string[] UndoStates = ["available", "done", "expired"];

    public Error? Check()
    {
        var v = new Validator();
        v.OneOf("who", WhoKind, WhoKinds);
        if ((WhoId ?? "").Length > 64) v.Fail("who_id", Validator.TooLong);
        if (Chat is { Length: > 100 }) v.Fail("chat", Validator.TooLong);
        v.Text("action", Action, 60);
        if (Stack is { Length: > 63 }) v.Fail("stack", Validator.TooLong);
        if (Target is { Length: > 200 }) v.Fail("target", Validator.TooLong);
        if ((Result ?? "").Length > 300) v.Fail("result", Validator.TooLong);
        if (UndoState is not null) v.OneOf("undo", UndoState, UndoStates);
        return v.Error;
    }
}
