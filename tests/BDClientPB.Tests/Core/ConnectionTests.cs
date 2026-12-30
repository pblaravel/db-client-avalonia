using System.Text.RegularExpressions;
using Npgsql;
using BDClientPB.Core.Connections;

namespace BDClientPB.Tests.Core;

public sealed class ConnectionTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("bdclientpb-store");

    private string StorePath => Path.Combine(_directory.FullName, "connections.json");

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public void Connection_string_roundtrips_password_and_describe_omits_it()
    {
        var profile = new ConnectionProfile { Host = "db.internal", Port = 5433, Database = "shop", Username = "app", Ssl = SslChoice.Require };
        var parsed = new NpgsqlConnectionStringBuilder(ConnectionStrings.Build(profile, "p@ss;word"));

        Assert.Equal("p@ss;word", parsed.Password);
        Assert.Equal("db.internal", parsed.Host);
        Assert.Equal(5433, parsed.Port);
        Assert.Equal(SslMode.Require, parsed.SslMode);
        Assert.Equal("BDClientPB", parsed.ApplicationName);
        Assert.DoesNotContain("p@ss", ConnectionStrings.Describe(profile));
    }

    [Fact]
    public void Validator_reports_missing_fields()
    {
        var errors = ConnectionProfileValidator.Validate(new ConnectionProfile { Name = " ", Host = "", Port = 0, Database = "", Username = "" });
        Assert.Equal(5, errors.Count);
    }

    [Fact]
    public void Store_keeps_only_the_passwords_the_user_asked_to_remember()
    {
        var store = new ConnectionStore(StorePath);
        store.Save(
        [
            new ConnectionProfile { Name = "Local", Password = "secret", SavePassword = false },
            new ConnectionProfile { Name = "Saved", Password = "keep-me", SavePassword = true },
        ]);

        Assert.DoesNotContain("secret", File.ReadAllText(StorePath));
        Assert.Equal([null, "keep-me"], store.Load().Select(profile => profile.Password));
    }

    [Fact]
    public void Store_reads_files_saved_by_the_first_version()
    {
        File.WriteAllText(StorePath, """
            {
              "version": 1,
              "connections": [
                {
                  "id": "6f1f5c1e-7d5a-4b57-9a53-0d1f3a9f2c11",
                  "name": "Магазин",
                  "host": "db.internal",
                  "port": 5433,
                  "database": "shop",
                  "username": "app",
                  "password": "keep-me",
                  "savePassword": true,
                  "ssl": "verifyFull",
                  "color": "#3D8BFF"
                },
                { "id": "00000000-0000-0000-0000-000000000000", "name": "Старое", "port": 0, "savePassword": false, "ssl": "prefer", "color": "" }
              ]
            }
            """);

        var profiles = new ConnectionStore(StorePath).Load();

        Assert.Equal(("Магазин", "db.internal", 5433, "keep-me", SslChoice.VerifyFull), (profiles[0].Name, profiles[0].Host, profiles[0].Port, profiles[0].Password, profiles[0].Ssl));
        Assert.Equal((5432, ConnectionColors.Default), (profiles[1].Port, profiles[1].Color));
        Assert.NotEqual(Guid.Empty, profiles[1].Id);
    }

    [Fact]
    public void Store_file_is_private_and_leaves_no_temporary_copy()
    {
        var store = new ConnectionStore(StorePath);
        File.WriteAllText(StorePath + ".tmp", "остаток прошлого сбоя");
        store.Save([new ConnectionProfile { Name = "Saved", Password = "keep-me", SavePassword = true }]);

        Assert.Equal([StorePath], Directory.GetFiles(_directory.FullName));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(StorePath));
    }

    [Fact]
    public void Damaged_file_is_copied_before_it_can_be_overwritten()
    {
        File.WriteAllText(StorePath, "{ битый json");
        var store = new ConnectionStore(StorePath);

        var error = Assert.Throws<InvalidDataException>(() => store.Load());
        store.Save([]);

        var backup = Directory.GetFiles(_directory.FullName).Single(path => Regex.IsMatch(path, @"\.damaged-\d{8}-\d{6}$"));
        Assert.Contains(backup, error.Message);
        Assert.Equal("{ битый json", File.ReadAllText(backup));
    }

    [Fact]
    public void Legacy_connection_file_is_copied_once()
    {
        var legacy = Path.Combine(_directory.FullName, "legacy.json");
        var current = Path.Combine(_directory.FullName, "BDClientPB", "connections.json");
        File.WriteAllText(legacy, "первая версия");

        ConnectionStore.MigrateLegacyFile(current, legacy);
        File.WriteAllText(legacy, "вторая версия");
        ConnectionStore.MigrateLegacyFile(current, legacy);

        Assert.Equal("первая версия", File.ReadAllText(current));
    }
}
