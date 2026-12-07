namespace Base.Accounts;

/// <summary>
/// The registration mode of the installation, kept in memory (like the address of passkeys: read at the start, told when it is saved) so every page that asks costs nothing (decision 401). An app without <see cref="RegistrationOptions"/> is always in mode 1 and the setting does not exist.
/// </summary>
public sealed class RegistrationPolicy(RegistrationOptions? options = null)
{
    public const string SettingKey = "people.registration";

    private volatile int _mode;

    /// <summary>The options of the app (null: the app does not take people in by itself).</summary>
    public RegistrationOptions? Options => options;

    public bool Enabled => options is not null;

    /// <summary>The mode now: mode 1 until a value is stored, and always while the app has no options.</summary>
    public RegistrationMode Mode => Enabled ? (RegistrationMode)_mode : RegistrationMode.Invite;

    /// <summary>Members may invite (mode 2 and up).</summary>
    public bool MembersInvite => Mode >= RegistrationMode.Members;

    /// <summary>A stranger may ask for an account (mode 3 and up); in mode 3 an administrator approves it.</summary>
    public bool OpensRegistration => Mode >= RegistrationMode.Approval;

    /// <summary>Takes the stored value (the JSON of the setting: <c>"open"</c>); none or one that is no mode gives mode 1.</summary>
    public void Apply(string? json)
    {
        string? word = null;
        try { word = json is null ? null : System.Text.Json.JsonSerializer.Deserialize<string>(json); }
        catch (System.Text.Json.JsonException) { /* a value that is no word is no mode */ }
        _mode = (int)(RegistrationWords.Parse(word) ?? RegistrationMode.Invite);
    }
}
