using Dapper;
using Microsoft.Data.Sqlite;
using TeamOps.Data.Security;

namespace TeamOps.AdminRecovery;

public sealed record RecoveryTarget(long Id, string Login, long SessionVersion);

// Offline maintenance only. This executable is not referenced or called by the login application.
// Requires filesystem write access to an existing DB and never creates users or changes permissions.
public sealed class SingleAdministratorRecovery
{
    public SingleAdministratorRecovery(string databasePath)
    {
        DatabasePath = Path.GetFullPath(databasePath);
        if (!File.Exists(DatabasePath)) throw new FileNotFoundException("Banco existente nao encontrado.", DatabasePath);
    }

    public string DatabasePath { get; }

    public RecoveryTarget Inspect()
    {
        using var connection = Open(SqliteOpenMode.ReadOnly);
        return Inspect(connection);
    }

    public string Reset(RecoveryTarget expected, string password)
    {
        PasswordPolicy.DemandStrong(password);
        var hash = BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12);
        using var connection = Open(SqliteOpenMode.ReadWrite);
        if (Inspect(connection) != expected)
            throw new InvalidOperationException("A conta foi alterada. Execute novamente a recuperacao.");

        var backupPath = DatabasePath + $".before-password-reset-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.bak";
        using (var backup = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = backupPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false
        }.ToString()))
        {
            backup.Open();
            connection.BackupDatabase(backup);
        }

        using var transaction = connection.BeginTransaction();
        if (Inspect(connection, transaction) != expected)
            throw new InvalidOperationException("A conta foi alterada durante a recuperacao. Execute novamente.");
        if (connection.Execute(@"
            UPDATE Users SET PasswordHash=@hash, PasswordChangedAt=CURRENT_TIMESTAMP,
                FailedLoginAttempts=0, LockedUntil=NULL, SessionVersion=SessionVersion+1
            WHERE Id=@Id AND SessionVersion=@SessionVersion;",
            new { hash, expected.Id, expected.SessionVersion }, transaction) != 1)
            throw new InvalidOperationException("A conta nao pode ser atualizada.");
        connection.Execute(@"
            INSERT INTO AuthenticationAudit (UserId, Login, EventType, Workstation, Details)
            VALUES (@Id, @Login, 'PasswordReset', @workstation, 'Offline recovery of sole administrator');
            INSERT INTO SecurityAudit (ActorUserId, EventType, TargetType, TargetId, Details)
            VALUES (NULL, 'PasswordResetOffline', 'User', @targetId, 'Offline recovery of sole administrator');",
            new { expected.Id, expected.Login, workstation = Environment.MachineName,
                targetId = expected.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) }, transaction);
        transaction.Commit();
        return backupPath;
    }

    private SqliteConnection Open(SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath, Mode = mode, Pooling = false, ForeignKeys = true, DefaultTimeout = 10
        }.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    private static RecoveryTarget Inspect(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        var hasIndividualAccess = connection.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM pragma_table_info('Users') WHERE name='AdminAccessEnabled';", transaction: transaction) > 0;
        var permissionCheck = @"EXISTS (
                SELECT 1 FROM ModulePermissions m WHERE m.ProfileId=p.Id
                AND m.ModuleCode='accesscontrol' AND m.ActionCode='administer' AND m.IsAllowed=1)";
        if (hasIndividualAccess)
            permissionCheck = $"p.HierarchyRank>=3 AND (p.HierarchyRank=6 OR COALESCE(u.AdminAccessEnabled, {permissionCheck})=1)";
        var administrators = connection.Query<RecoveryTarget>($@"
            SELECT u.Id, u.Login, u.SessionVersion FROM Users u
            JOIN AccessProfiles p ON p.Id=u.ProfileId AND p.IsActive=1
            JOIN OrganizationNodes n ON n.Id=u.ReferenceNodeId AND n.IsActive=1
            WHERE u.IsActive=1 AND ({permissionCheck});",
            transaction: transaction).ToArray();
        if (administrators.Length != 1)
            throw new InvalidOperationException($"Foram encontrados {administrators.Length} administradores ativos. Esta ferramenta exige exatamente um administrador com configuracao valida. Nenhuma permissao sera alterada.");
        return administrators[0];
    }
}
