namespace BDClientPB.Core.Connections;

public enum SslChoice
{
    Disable,
    Allow,
    Prefer,
    Require,
    VerifyCA,
    VerifyFull,
}

public sealed class ConnectionProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5432;
    public string Database { get; set; } = "postgres";
    public string Username { get; set; } = "postgres";
    public string? Password { get; set; }
    public bool SavePassword { get; set; }
    public SslChoice Ssl { get; set; } = SslChoice.Prefer;
    public string Color { get; set; } = ConnectionColors.Default;

    public ConnectionProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        Host = Host,
        Port = Port,
        Database = Database,
        Username = Username,
        Password = Password,
        SavePassword = SavePassword,
        Ssl = Ssl,
        Color = Color,
    };

    public ConnectionProfile CopyForStorage()
    {
        var copy = Clone();
        if (!copy.SavePassword)
            copy.Password = null;
        return copy;
    }

    public bool SameServer(ConnectionProfile other) =>
        string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase)
        && Port == other.Port
        && string.Equals(Database, other.Database, StringComparison.Ordinal)
        && string.Equals(Username, other.Username, StringComparison.Ordinal)
        && Ssl == other.Ssl
        && string.Equals(Password ?? "", other.Password ?? "", StringComparison.Ordinal);
}

public static class ConnectionColors
{
    public const string Default = "#7C6AF2";

    public static IReadOnlyList<string> Palette { get; } =
    [
        Default,
        "#3D8BFF",
        "#2FBF9B",
        "#E0A045",
        "#E85D6C",
        "#C46BD6",
        "#5BC0EB",
        "#8BD450",
    ];

    public static string ForIndex(int index) => Palette[index % Palette.Count];
}

public static class ConnectionProfileValidator
{
    public static IReadOnlyList<string> Validate(ConnectionProfile profile)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(profile.Name))
            errors.Add("Укажите имя подключения.");
        if (string.IsNullOrWhiteSpace(profile.Host))
            errors.Add("Укажите хост.");
        if (profile.Port is < 1 or > 65535)
            errors.Add("Порт должен быть от 1 до 65535.");
        if (string.IsNullOrWhiteSpace(profile.Database))
            errors.Add("Укажите имя базы.");
        if (string.IsNullOrWhiteSpace(profile.Username))
            errors.Add("Укажите пользователя.");
        return errors;
    }
}
