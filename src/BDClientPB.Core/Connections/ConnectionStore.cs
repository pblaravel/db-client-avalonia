using System.Text.Json;
using System.Text.Json.Serialization;

namespace BDClientPB.Core.Connections;

public sealed class ConnectionFile
{
    public int Version { get; set; } = 1;
    public List<ConnectionProfile> Connections { get; set; } = [];
}

public sealed class ConnectionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _path;

    public ConnectionStore(string? path = null)
    {
        _path = path ?? DefaultPath();
    }

    public static string DefaultPath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var current = Path.Combine(root, "BDClientPB", "connections.json");
        MigrateLegacyFile(current, Path.Combine(root, "PgStudio", "connections.json"));
        return current;
    }

    internal static void MigrateLegacyFile(string current, string legacy)
    {
        if (File.Exists(current) || !File.Exists(legacy))
            return;

        var directory = Path.GetDirectoryName(current);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.Copy(legacy, current);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(current, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    public string PathToFile => _path;

    public IReadOnlyList<ConnectionProfile> Load()
    {
        if (!File.Exists(_path))
            return [];

        var json = File.ReadAllText(_path);
        var file = JsonSerializer.Deserialize<ConnectionFile>(json, JsonOptions) ?? new ConnectionFile();
        foreach (var profile in file.Connections)
        {
            if (profile.Id == Guid.Empty)
                profile.Id = Guid.NewGuid();
            if (!profile.SavePassword)
                profile.Password = null;
            if (string.IsNullOrWhiteSpace(profile.Color))
                profile.Color = "#7C6AF2";
            if (profile.Port == 0)
                profile.Port = 5432;
        }

        return file.Connections;
    }

    public void Save(IEnumerable<ConnectionProfile> profiles)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var file = new ConnectionFile
        {
            Version = 1,
            Connections = profiles.Select(profile => profile.CopyForStorage()).ToList(),
        };
        var json = JsonSerializer.Serialize(file, JsonOptions);
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, _path, overwrite: true);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}
