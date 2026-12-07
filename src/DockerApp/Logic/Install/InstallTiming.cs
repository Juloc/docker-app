namespace DockerApp.Install;

/// <summary>How long an install waits for each thing (decision 73). The defaults are for the machine; a test registers its own, short ones (like <c>GuardTiming</c>).</summary>
public sealed record InstallTiming(TimeSpan QuestionWait, TimeSpan AddressPoll, TimeSpan AddressWait)
{
    /// <summary>A question waits half an hour for a person; the address is looked at every three seconds for three minutes (a certificate takes a while).</summary>
    public static readonly InstallTiming Default = new(TimeSpan.FromMinutes(30), TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(3));
}
