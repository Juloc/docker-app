namespace Base.Accounts;

// What the push logic takes and gives (layer Data; decision 403).

/// <summary>A device of the person for the list of the account: never the endpoint, never a key.</summary>
public sealed record PushDevice(Guid Id, string Label, DateTimeOffset CreatedAt, DateTimeOffset? LastOk);

/// <summary>What the sender needs of a stored subscription.</summary>
public sealed record PushSubscription(Guid Id, Guid UserId, string Endpoint, byte[] P256dh, byte[] Auth);

/// <summary>The public key of the app's VAPID pair, base64url, as the browser's <c>applicationServerKey</c> wants it.</summary>
public sealed record PushKey(string Key);

/// <summary>What the script of the page posts when the browser made a subscription: the endpoint and the two keys as the browser's <c>toJSON()</c> gives them (base64url), and a label for the list.</summary>
public sealed record PushSubscribeInput(string? Endpoint, string? P256dh, string? Auth, string? Label);

/// <summary>The device that was stored; <see cref="Created"/> is false when the same endpoint of the same person was only updated.</summary>
public sealed record PushSubscribed(Guid Id, bool Created);

public enum PushSubscribeResult { Created, Updated, Taken, TooMany }
