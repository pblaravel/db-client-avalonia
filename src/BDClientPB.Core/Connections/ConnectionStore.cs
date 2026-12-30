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

        var file = Read();
        foreach (var profile in file.Connections)
        {
            if (profile.Id == Guid.Empty)
                profile.Id = Guid.NewGuid();
            if (!profile.SavePassword)
                profile.Password = null;
            if (string.IsNullOrWhiteSpace(profile.Color))
                profile.Color = ConnectionColors.Default;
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
        var temporary = _path + ".tmp";
        File.Delete(temporary);
        using (var stream = new FileStream(temporary, PrivateFile()))
            JsonSerializer.Serialize(stream, file, JsonOptions);
        File.Move(temporary, _path, overwrite: true);
    }

    private ConnectionFile Read()
    {
        try
        {
            return JsonSerializer.Deserialize<ConnectionFile>(File.ReadAllText(_path), JsonOptions) ?? new ConnectionFile();
        }
        catch (JsonException exception)
        {
            var backup = $"{_path}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(_path, backup, overwrite: true);
            throw new InvalidDataException($"Файл подключений повреждён. Его копия: {backup}", exception);
        }
    }

    private static FileStreamOptions PrivateFile()
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return options;
    }
}
