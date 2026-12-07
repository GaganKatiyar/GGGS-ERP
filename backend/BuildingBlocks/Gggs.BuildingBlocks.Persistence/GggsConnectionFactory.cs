using System.Data;
using Microsoft.Data.SqlClient;

namespace Gggs.BuildingBlocks.Persistence;

/// <summary>Hands out open database connections for the read path (Dapper).</summary>
public interface IGggsConnectionFactory
{
    Task<IDbConnection> CreateOpenConnectionAsync(CancellationToken cancellationToken = default);
}

public sealed class SqlConnectionFactory(string connectionString) : IGggsConnectionFactory
{
    public async Task<IDbConnection> CreateOpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqlConnection(connectionString);

        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}
