using Dapper;
using Microsoft.Data.Sqlite;
using TeamOps.UI.Services;
using Xunit;

namespace TeamOps.Tests;

public sealed class AdminEquipmentTests
{
    [Fact]
    public void EquipmentUpdateWithoutIdReproducesReportedSqliteError()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        db.Execute("CREATE TABLE Equipments (Id INTEGER PRIMARY KEY, NamePt TEXT, NameJp TEXT);");
        db.Execute("INSERT INTO Equipments VALUES (41, 'G-ECII', '設備');");
        const string sql = "UPDATE Equipments SET NamePt = @namePt, NameJp = @nameJp WHERE Id = @id;";
        var parameters = new DynamicParameters();
        parameters.Add("@namePt", "G-ECII");
        parameters.Add("@nameJp", "装置");
        using var transaction = db.BeginTransaction();
        var error = Assert.Throws<InvalidOperationException>(() => db.Execute(sql, parameters, transaction));
        Assert.Equal("Must add values for the following parameters: @namePt, @nameJp, @id", error.Message);
    }

    [Fact]
    public void EquipmentUpdatePersistsOnlyTheSelectedRecord()
    {
        using var db = new DatabaseTestContext();
        int selectedId;
        int otherId;
        using (var connection = db.Factory.CreateOpenConnection())
        {
            selectedId = connection.ExecuteScalar<int>(
                "INSERT INTO Equipments (NamePt, NameJp) VALUES ('G-ECII', '変更前'); SELECT last_insert_rowid();");
            otherId = connection.ExecuteScalar<int>(
                "INSERT INTO Equipments (NamePt, NameJp) VALUES ('Outro', '設備'); SELECT last_insert_rowid();");
            var parameters = new DynamicParameters(new { namePt = "G-ECII revisado", nameJp = "変更後" });
            const string sql = "UPDATE Equipments SET NamePt = @namePt, NameJp = @nameJp WHERE Id = @id;";
            using var transaction = connection.BeginTransaction();
            Assert.Equal(1, AdminUpdateCommand.Execute(connection, transaction, sql, parameters, selectedId));
            Assert.Equal(0, AdminUpdateCommand.Execute(connection, transaction, sql, parameters, int.MaxValue));
            transaction.Commit();
        }

        using var verify = db.Factory.CreateOpenConnection();
        Assert.Equal(("G-ECII revisado", "変更後"), verify.QuerySingle<(string, string)>(
            "SELECT NamePt, NameJp FROM Equipments WHERE Id=@selectedId;", new { selectedId }));
        Assert.Equal(("Outro", "設備"), verify.QuerySingle<(string, string)>(
            "SELECT NamePt, NameJp FROM Equipments WHERE Id=@otherId;", new { otherId }));
        Assert.Equal(1, verify.ExecuteScalar<int>("SELECT COUNT(*) FROM Equipments WHERE NamePt LIKE 'G-ECII%';"));
    }
}
