using Npgsql;

namespace Base.Data;

/// <summary>
/// A guard against a fault of the driver (Npgsql 10 and 11, decision 1153). The read source prepares a statement at its second use. When that very use fails or is cancelled between the
/// preparing and the description of its columns (somebody clicks on, a value the planner cannot take), the driver keeps the statement on the connection as prepared, without its columns. The next
/// one who asks the same on that connection gets "Received unexpected backend message DataRow", an error 500 that comes and goes. So after a failed command the connection forgets what it prepared,
/// before it goes back to the pool: one trip, only after a failure.
/// </summary>
internal static class HalfPrepared
{
    public static void Forget(NpgsqlConnection? conn)
    {
        // closed or broken: the driver throws the connection away itself; a source that prepares nothing (the write source) has nothing to forget
        if (conn is not { FullState: System.Data.ConnectionState.Open } || new NpgsqlConnectionStringBuilder(conn.ConnectionString).MaxAutoPrepare == 0) return;
        try { conn.UnprepareAll(); }        // the driver has no async form; one short trip, only after a failure
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or IOException) { }        // the error that brought us here is the one to tell
    }
}
