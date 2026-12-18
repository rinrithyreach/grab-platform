#:package Microsoft.Data.SqlClient@6.1.7
// Same patched version as the API (SqlClient 6.1.7 would otherwise bring a vulnerable 9.0.11).
#:package System.Security.Cryptography.Pkcs@10.0.13
// Drops the throwaway database a browser-test run created: `dotnet run e2e/drop-database.cs -- "<connection string>"`.
// It refuses any database not named like GrabPlatformE2E_<32 hex digits>, so it cannot drop a real one.
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: dotnet run e2e/drop-database.cs -- \"<connection string>\"");
    return 2;
}
var builder = new SqlConnectionStringBuilder(args[0]);
var name = builder.InitialCatalog;
if (!Regex.IsMatch(name, "^GrabPlatformE2E_[0-9a-f]{32}$"))
{
    Console.Error.WriteLine($"Refusing to drop '{name}': only browser-test databases can be dropped.");
    return 1;
}
builder.InitialCatalog = "master";
await using var connection = new SqlConnection(builder.ConnectionString);
await connection.OpenAsync();
await using var command = connection.CreateCommand();
// The name was checked above, so it is safe inside the brackets.
command.CommandText = $"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END";
await command.ExecuteNonQueryAsync();
Console.WriteLine($"Dropped {name}.");
return 0;
