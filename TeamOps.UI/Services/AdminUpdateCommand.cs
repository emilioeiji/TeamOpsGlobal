using System.Data;
using Dapper;

namespace TeamOps.UI.Services;

internal static class AdminUpdateCommand
{
    public static int Execute(IDbConnection connection, IDbTransaction transaction, string sql,
        DynamicParameters parameters, int id)
    {
        parameters.Add("id", id);
        return connection.Execute(sql, parameters, transaction);
    }
}
