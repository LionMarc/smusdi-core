using Npgsql;
using Reqnroll;
using Smusdi.Testing;

namespace Smusdi.PostgreSQL.Testing;

/// <summary>
/// Reqnroll hooks that create and delete a temporary PostgreSQL database for scenarios
/// tagged with <c>postgresql</c>.
/// </summary>
/// <param name="reqnrollOutputHelper">The Reqnroll output helper used to report database operations.</param>
/// <param name="smusdiServiceTestingSteps">The test service steps used to pass the temporary connection string to the application.</param>
[Binding]
public sealed class DatabaseCreator(IReqnrollOutputHelper reqnrollOutputHelper, SmusdiServiceTestingSteps smusdiServiceTestingSteps)
{
    /// <summary>
    /// Order used for the <see cref="BeforeScenarioAttribute"/> so database creation happens early.
    /// </summary>
    public const int DatabaseCreatorHookOrder = HookAttribute.DefaultOrder - 1000;

    /// <summary>
    /// Target tag for scenarios that require a PostgreSQL temporary database.
    /// </summary>
    public const string TargetTag = "postgresql";

    private readonly string databaseName = $"smusdi_{Guid.NewGuid()}";
    private readonly IReqnrollOutputHelper reqnrollOutputHelper = reqnrollOutputHelper;
    private readonly SmusdiServiceTestingSteps smusdiServiceTestingSteps = smusdiServiceTestingSteps;

    private string? connectionString;

    /// <summary>
    /// Before scenario hook that creates a new PostgreSQL database and sets the connection string
    /// in the test arguments so the application under test uses the temporary database.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    [BeforeScenario(TargetTag, Order = DatabaseCreatorHookOrder)]
    public async Task DatabaseCreation()
    {
        var host = Environment.GetEnvironmentVariable(EnvironmentVariableNames.Host) ?? "localhost";
        var port = Environment.GetEnvironmentVariable(EnvironmentVariableNames.Port) ?? "5432";
        var user = Environment.GetEnvironmentVariable(EnvironmentVariableNames.User) ?? "postgres";
        var password = Environment.GetEnvironmentVariable(EnvironmentVariableNames.Password) ?? "postgrespw";
        var db = "postgres";

        this.connectionString = $"server={host};Port={port};Database={db};UserId={user};Password={password};Trust Server Certificate=true;";
        NpgsqlConnection.ClearAllPools();
        using var connection = new NpgsqlConnection(this.connectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        this.reqnrollOutputHelper.WriteLine($"[DatabaseCreator] Creating database {this.databaseName}...");
#pragma warning disable S2077 // SQL queries should not be dynamically formatted
        command.CommandText = $"CREATE DATABASE \"{this.databaseName}\"";
#pragma warning restore S2077 // SQL queries should not be dynamically formatted
        await command.ExecuteNonQueryAsync();
        await connection.CloseAsync();
        this.reqnrollOutputHelper.WriteLine($"[DatabaseCreator] Database {this.databaseName} created.");

        var targetConnectionString = $"server={host};Port={port};Database={this.databaseName};UserId={user};Password={password};Trust Server Certificate=true;";
        this.smusdiServiceTestingSteps.Args.Add($"--{Constants.ConnectionStringSettingsPath}={targetConnectionString}");
    }

    /// <summary>
    /// After scenario hook that drops the temporary PostgreSQL database created for the scenario.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    [AfterScenario(TargetTag)]
    public async Task DeleteDatabase()
    {
        this.reqnrollOutputHelper.WriteLine($"[DatabaseCreator] Deleting database {this.databaseName}...");
        NpgsqlConnection.ClearAllPools();
        using var connection = new NpgsqlConnection(this.connectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
#pragma warning disable S2077 // SQL queries should not be dynamically formatted
        command.CommandText = $"DROP DATABASE \"{this.databaseName}\"";
#pragma warning restore S2077 // SQL queries should not be dynamically formatted
        await command.ExecuteNonQueryAsync();
        await connection.CloseAsync();
        this.reqnrollOutputHelper.WriteLine($"[DatabaseCreator] Database {this.databaseName} deleted.");
    }
}
