using Npgsql;

namespace BDClientPB.Core.Connections;

public static class ConnectionStrings
{
    public static string Build(ConnectionProfile profile, string? password)
    {
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = profile.Host.Trim(),
            Port = profile.Port,
            Database = profile.Database.Trim(),
            Username = profile.Username.Trim(),
            SslMode = ToNpgsql(profile.Ssl),
            Timeout = 15,
            CommandTimeout = 30,
            Pooling = true,
            ApplicationName = "BDClientPB",
            IncludeErrorDetail = true,
        };
        if (!string.IsNullOrEmpty(password))
            builder.Password = password;
        return builder.ConnectionString;
    }

    public static string Describe(ConnectionProfile profile) =>
        $"{profile.Username.Trim()}@{profile.Host.Trim()}:{profile.Port}/{profile.Database.Trim()}";

    public static SslMode ToNpgsql(SslChoice choice) => choice switch
    {
        SslChoice.Disable => SslMode.Disable,
        SslChoice.Allow => SslMode.Allow,
        SslChoice.Require => SslMode.Require,
        SslChoice.VerifyCA => SslMode.VerifyCA,
        SslChoice.VerifyFull => SslMode.VerifyFull,
        _ => SslMode.Prefer,
    };
}
