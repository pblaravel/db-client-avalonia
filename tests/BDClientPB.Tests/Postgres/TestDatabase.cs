using BDClientPB.Core.Connections;
using BDClientPB.Core.Postgres;

namespace BDClientPB.Tests.Postgres;

public static class TestDatabase
{
    private static readonly Lazy<bool> Available = new(TryConnect);

    public static bool IsAvailable => Available.Value;

    public static ConnectionProfile Profile() => new()
    {
        Name = "integration",
        Host = Setting("HOST", "127.0.0.1"),
        Port = int.Parse(Setting("PORT", "5432")),
        Database = Setting("DB", "bdclientpb_test"),
        Username = Setting("USER", "bdclientpb"),
        Password = Setting("PASSWORD", "bdclientpb"),
        Ssl = SslChoice.Disable,
    };

    private static string Setting(string name, string fallback) =>
        Environment.GetEnvironmentVariable("BDCLIENTPB_TEST_" + name) is { Length: > 0 } value ? value : fallback;

    private static bool TryConnect()
    {
        try
        {
            return Task.Run(async () =>
            {
                var profile = Profile();
                await using var session = await PostgresSession.OpenAsync(profile, profile.Password, CancellationToken.None);
                return true;
            }).GetAwaiter().GetResult();
        }
        catch (Exception exception) when (exception is Npgsql.NpgsqlException or TimeoutException)
        {
            return false;
        }
    }
}

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (!TestDatabase.IsAvailable)
            Skip = "Нет тестовой базы. Адрес задают переменные BDCLIENTPB_TEST_*, см. README.md.";
    }
}
