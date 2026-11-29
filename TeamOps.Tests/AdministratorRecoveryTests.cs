using Dapper;
using Microsoft.Data.Sqlite;
using TeamOps.AdminRecovery;
using TeamOps.Data.Security;
using Xunit;

namespace TeamOps.Tests;

public sealed class AdministratorRecoveryTests
{
    [Fact]
    public void ResetPreservesPermissionsAndCreatesARestorableBackup()
    {
        using var db = new DatabaseTestContext();
        var id = new FirstRunProvisioningService(db.Factory).ProvisionDirector("admin", "Admin", "OldPassword123");
        using var conn = db.Factory.CreateOpenConnection();
        conn.Execute("UPDATE Users SET FailedLoginAttempts=5, LockedUntil='2099-01-01' WHERE Id=@id;", new { id });
        var before = conn.QuerySingle("SELECT ProfileId, ReferenceNodeId FROM Users WHERE Id=@id;", new { id });
        var recovery = new SingleAdministratorRecovery(db.DatabasePath);
        var target = recovery.Inspect();
        var backupPath = recovery.Reset(target, "NewPassword456");
        var after = conn.QuerySingle("SELECT * FROM Users WHERE Id=@id;", new { id });
        Assert.True(BCrypt.Net.BCrypt.Verify("NewPassword456", (string)after.PasswordHash));
        Assert.False(BCrypt.Net.BCrypt.Verify("OldPassword123", (string)after.PasswordHash));
        Assert.Equal(before.ProfileId, after.ProfileId);
        Assert.Equal(before.ReferenceNodeId, after.ReferenceNodeId);
        Assert.Equal(target.SessionVersion + 1, (long)after.SessionVersion);
        Assert.Equal(0L, (long)after.FailedLoginAttempts);
        Assert.Null(after.LockedUntil);
        Assert.Equal(1, conn.ExecuteScalar<int>("SELECT COUNT(*) FROM AuthenticationAudit WHERE EventType='PasswordReset';"));
        using var backup = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = backupPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        backup.Open();
        Assert.True(BCrypt.Net.BCrypt.Verify("OldPassword123", backup.ExecuteScalar<string>("SELECT PasswordHash FROM Users;")));
    }

    [Fact]
    public void InvalidPasswordAndStaleTargetCannotChangeTheAccount()
    {
        using var db = new DatabaseTestContext();
        new FirstRunProvisioningService(db.Factory).ProvisionDirector("admin", "Admin", "OldPassword123");
        var recovery = new SingleAdministratorRecovery(db.DatabasePath);
        var target = recovery.Inspect();
        Assert.Throws<ArgumentException>(() => recovery.Reset(target, "weak"));
        using var conn = db.Factory.CreateOpenConnection();
        conn.Execute("UPDATE Users SET SessionVersion=SessionVersion+1;");
        Assert.Throws<InvalidOperationException>(() => recovery.Reset(target, "NewPassword456"));
        Assert.True(BCrypt.Net.BCrypt.Verify("OldPassword123", conn.ExecuteScalar<string>("SELECT PasswordHash FROM Users;")));
    }

    [Fact]
    public void MissingDatabaseIsNotCreatedAndNonAdministratorsAreNotPromoted()
    {
        using var db = new DatabaseTestContext();
        var missing = Path.Combine(Path.GetDirectoryName(db.DatabasePath)!, "missing.db");
        Assert.Throws<FileNotFoundException>(() => new SingleAdministratorRecovery(missing));
        Assert.False(File.Exists(missing));
        new FirstRunProvisioningService(db.Factory).ProvisionDirector("admin", "Admin", "OldPassword123");
        using var conn = db.Factory.CreateOpenConnection();
        conn.Execute("UPDATE Users SET ProfileId=(SELECT Id FROM AccessProfiles WHERE Code='OP');");
        Assert.Throws<InvalidOperationException>(() => new SingleAdministratorRecovery(db.DatabasePath).Inspect());
    }

    [Fact]
    public void MultipleAdministratorsMustUseTheExistingAdministrationFlow()
    {
        using var db = new DatabaseTestContext();
        new FirstRunProvisioningService(db.Factory).ProvisionDirector("admin", "Admin", "OldPassword123");
        using var conn = db.Factory.CreateOpenConnection();
        conn.Execute(@"INSERT INTO Users (Login,Name,PasswordHash,ProfileId,ReferenceNodeId,IsActive)
            SELECT 'other', 'Other', PasswordHash, ProfileId, ReferenceNodeId, 1 FROM Users;");
        Assert.Throws<InvalidOperationException>(() => new SingleAdministratorRecovery(db.DatabasePath).Inspect());
    }

    [Fact]
    public void OtherOperationalAccountsArePreserved()
    {
        using var db = new DatabaseTestContext();
        new FirstRunProvisioningService(db.Factory).ProvisionDirector("admin", "Admin", "OldPassword123");
        using var conn = db.Factory.CreateOpenConnection();
        conn.Execute(@"INSERT INTO Users (Login,Name,PasswordHash,ProfileId,ReferenceNodeId,IsActive)
            SELECT 'operator', 'Operator', PasswordHash, (SELECT Id FROM AccessProfiles WHERE Code='OP'), ReferenceNodeId, 1 FROM Users;");
        var recovery = new SingleAdministratorRecovery(db.DatabasePath);
        recovery.Reset(recovery.Inspect(), "NewPassword456");
        Assert.True(BCrypt.Net.BCrypt.Verify("OldPassword123", conn.ExecuteScalar<string>("SELECT PasswordHash FROM Users WHERE Login='operator';")));
    }
}
