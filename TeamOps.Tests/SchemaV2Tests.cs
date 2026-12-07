using TeamOps.Data.Repositories;
using Xunit;

namespace TeamOps.Tests;

public sealed class SchemaV2Tests
{
    [Fact]
    public void EmptyDatabase_IsCreatedAndMigrationsAreIdempotent()
    {
        using var context = new DatabaseTestContext();

        new TeamOps.Data.Db.DbInitializer(context.Settings).EnsureCreated();

        using var conn = context.Factory.CreateOpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT group_concat(Version, ',') FROM (SELECT Version FROM SchemaMigrations ORDER BY Version);";
        Assert.Equal("1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18", cmd.ExecuteScalar()?.ToString());

        cmd.CommandText = "PRAGMA foreign_key_check;";
        using var violations = cmd.ExecuteReader();
        Assert.False(violations.Read());
    }

    [Fact]
    public void Tasks_RequireAnActiveSector()
    {
        using var context = new DatabaseTestContext();
        using var conn = context.Factory.CreateOpenConnection();
        using var cmd = conn.CreateCommand();

        cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Tasks') WHERE name = 'SectorId';";
        Assert.Equal(1L, cmd.ExecuteScalar());

        cmd.CommandText = @"
            INSERT INTO Tasks
                (Description, DueDate, ShiftId, Status, CreatedByCodigoFJ, SectorId)
            VALUES
                ('Sem setor', date('now'), 1, 'pending', 'UNKNOWN', NULL);";
        var error = Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => cmd.ExecuteNonQuery());
        Assert.Contains("Task requer um setor ativo", error.Message);
    }

    [Fact]
    public void InitialOrganization_HasUnitsSectorsAndProfiles()
    {
        using var context = new DatabaseTestContext();
        var repository = new OrganizationRepository(context.Factory);

        var root = repository.GetByCode("5500");
        var unit = repository.GetByCode("5552");
        var descendants = repository.GetDescendants(unit!.Id);

        Assert.NotNull(root);
        Assert.Equal(root!.Id, unit.ParentId);
        Assert.Equal(new[] { "APL", "DAD", "G-BARERU", "IAS" },
            descendants.Where(x => x.NodeType == TeamOps.Core.Common.OrganizationNodeType.Sector)
                .Select(x => x.Code).OrderBy(x => x).ToArray());

        using var conn = context.Factory.CreateOpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM AccessProfiles;";
        Assert.Equal(6L, cmd.ExecuteScalar());
    }

    [Fact]
    public void Gl_CanManageOperatorsWithoutOrganizationAdministration()
    {
        using var context = new DatabaseTestContext();
        using var conn = context.Factory.CreateOpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT EXISTS(
                SELECT 1 FROM ModulePermissions permission
                JOIN AccessProfiles profile ON profile.Id = permission.ProfileId
                WHERE profile.Code = 'GL' AND permission.ModuleCode = @module
                  AND permission.ActionCode = @action AND permission.IsAllowed = 1
            );";
        cmd.Parameters.Add("@module", Microsoft.Data.Sqlite.SqliteType.Text);
        cmd.Parameters.Add("@action", Microsoft.Data.Sqlite.SqliteType.Text);

        cmd.Parameters["@module"].Value = "operators";
        cmd.Parameters["@action"].Value = "view";
        Assert.Equal(1L, cmd.ExecuteScalar());
        cmd.Parameters["@action"].Value = "create";
        Assert.Equal(1L, cmd.ExecuteScalar());
        cmd.Parameters["@action"].Value = "edit";
        Assert.Equal(1L, cmd.ExecuteScalar());
        cmd.Parameters["@action"].Value = "delete";
        Assert.Equal(0L, cmd.ExecuteScalar());

        cmd.Parameters["@module"].Value = "organization";
        cmd.Parameters["@action"].Value = "view";
        Assert.Equal(0L, cmd.ExecuteScalar());
    }

    [Fact]
    public void UnitsAndSectors_CanBeCreatedWithoutCodeChanges()
    {
        using var context = new DatabaseTestContext();
        var repository = new OrganizationRepository(context.Factory);
        var root = repository.GetByCode("5500")!;

        var unitId = repository.AddUnit("5553", "Unidade 5553", "5553", root.Id);
        var sector = repository.AddSector("SETOR-A", "Setor A", "A", unitId);

        Assert.True(sector.Id > 0);
        Assert.Equal(unitId, repository.GetByCode("SETOR-A")!.ParentId);
        Assert.Contains(new SectorRepository(context.Factory).GetAll(), x => x.Code == "SETOR-A");
    }

    [Fact]
    public void OrganizationTree_RejectsCyclesAndSectorParents()
    {
        using var context = new DatabaseTestContext();
        var repository = new OrganizationRepository(context.Factory);
        var root = repository.GetByCode("5500")!;
        var unit = repository.GetByCode("5552")!;
        var dad = repository.GetByCode("DAD")!;

        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => repository.MoveUnit(root.Id, unit.Id));
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => repository.AddUnit("INVALID", "Invalid", "", dad.Id));
    }

    [Fact]
    public void OrganizationTree_EnforcesOneRootAndRequiresParentForSectors()
    {
        using var context = new DatabaseTestContext();
        using var conn = context.Factory.CreateOpenConnection();
        using var cmd = conn.CreateCommand();

        cmd.CommandText = @"
            INSERT INTO OrganizationNodes (ParentId, NodeType, Code, NamePt, NameJp)
            VALUES (NULL, 'Unit', 'SECOND-ROOT', 'Second root', '');";
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => cmd.ExecuteNonQuery());

        cmd.CommandText = @"
            INSERT INTO OrganizationNodes (ParentId, NodeType, Code, NamePt, NameJp)
            VALUES (NULL, 'Sector', 'ORPHAN', 'Orphan', '');";
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => cmd.ExecuteNonQuery());
    }
}
