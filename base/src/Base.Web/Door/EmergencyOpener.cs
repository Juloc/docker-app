using Base.Accounts;
using Microsoft.Extensions.Logging;

namespace Base.Web.Door;

/// <summary>
/// Opens the emergency access at the start (decision 384, AUTH-16). A person with access to the server creates an empty file <c>emergency</c> in the data folder (<c>BASE_DATA</c>) and restarts the app. The start deletes the file
/// FIRST (so it opens once per file: a file that cannot be deleted opens nothing, because it would open at every start), then makes a one-time code, writes it to the log as a warning (the only place it stands, like the setup code, AUTH-09)
/// and opens <c>/emergency</c> for <see cref="EmergencyAccess.Window"/>. The trust is the same as for the first setup: access to the server is the proof, and nothing stands that could be used later. It never throws.
/// </summary>
public sealed class EmergencyOpener(string dataDir, EmergencyAccess access, AuditStore audit, ILogger<EmergencyOpener> log)
{
    /// <summary>The name of the file in the data folder.</summary>
    public const string FileName = "emergency";

    public async Task RunAsync()
    {
        try
        {
            var path = Path.Combine(dataDir, FileName);
            if (!File.Exists(path)) return;
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log.LogError("The file {File} in the data folder cannot be deleted, so the emergency access stays closed (it would open at every start). Make the folder writable or delete the file, then restart.", FileName);
                return;
            }
            var code = access.Open();
            log.LogWarning("EMERGENCY ACCESS: the file {File} was found in the data folder. For {Minutes} minutes the page /emergency makes a new administrator; enter this emergency code there: {Code}", FileName, (int)EmergencyAccess.Window.TotalMinutes, code);
            try { await audit.AddAsync("emergency", "emergency.opened"); }
            catch (Exception e) { log.LogError(e, "The security history could not be written"); }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log.LogError("The emergency access could not be opened ({Kind}).", e.GetType().Name);
        }
    }
}
