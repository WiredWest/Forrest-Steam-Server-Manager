using System.Text.Json;
using ForrestSteamManager.Core;
using ForrestSteamManager.Core.Models;
using Microsoft.Data.Sqlite;

namespace ForrestSteamManager.Storage;

public sealed class ServerRepository
{
    static ServerRepository()
    {
        SQLitePCL.Batteries_V2.Init();
    }

    private readonly string _connectionString;

    public ServerRepository(string databasePath)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        };
        _connectionString = builder.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS server_instances (
                id TEXT PRIMARY KEY,
                display_name TEXT NOT NULL,
                game_profile_id TEXT NOT NULL,
                steam_app_id_override INTEGER NULL,
                install_directory TEXT NOT NULL,
                executable_path TEXT NOT NULL,
                launch_arguments TEXT NOT NULL,
                stop_command TEXT NOT NULL,
                auto_start INTEGER NOT NULL,
                restart_on_crash INTEGER NOT NULL,
                ports_json TEXT NOT NULL,
                configuration_files_json TEXT NOT NULL DEFAULT '[]',
                map_directories_json TEXT NOT NULL DEFAULT '[]',
                save_directories_json TEXT NOT NULL DEFAULT '[]',
                imported_from_scan INTEGER NOT NULL DEFAULT 0,
                detection_source TEXT NOT NULL DEFAULT '',
                detection_confidence INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);

        await EnsureColumnAsync(connection, "configuration_files_json", "TEXT NOT NULL DEFAULT '[]'", cancellationToken);
        await EnsureColumnAsync(connection, "map_directories_json", "TEXT NOT NULL DEFAULT '[]'", cancellationToken);
        await EnsureColumnAsync(connection, "save_directories_json", "TEXT NOT NULL DEFAULT '[]'", cancellationToken);
        await EnsureColumnAsync(connection, "imported_from_scan", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await EnsureColumnAsync(connection, "detection_source", "TEXT NOT NULL DEFAULT ''", cancellationToken);
        await EnsureColumnAsync(connection, "detection_confidence", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
    }

    public async Task<IReadOnlyList<ServerInstance>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<ServerInstance>();
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM server_instances ORDER BY display_name COLLATE NOCASE;";

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(ReadServer(reader));
        }

        return results;
    }

    public async Task<ServerInstance?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM server_instances WHERE id = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadServer(reader) : null;
    }

    public async Task UpsertAsync(ServerInstance instance, CancellationToken cancellationToken = default)
    {
        instance.UpdatedAt = DateTimeOffset.UtcNow;

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO server_instances (
                id, display_name, game_profile_id, steam_app_id_override,
                install_directory, executable_path, launch_arguments, stop_command,
                auto_start, restart_on_crash, ports_json,
                configuration_files_json, map_directories_json, save_directories_json,
                imported_from_scan, detection_source, detection_confidence,
                created_at, updated_at
            ) VALUES (
                $id, $display_name, $game_profile_id, $steam_app_id_override,
                $install_directory, $executable_path, $launch_arguments, $stop_command,
                $auto_start, $restart_on_crash, $ports_json,
                $configuration_files_json, $map_directories_json, $save_directories_json,
                $imported_from_scan, $detection_source, $detection_confidence,
                $created_at, $updated_at
            )
            ON CONFLICT(id) DO UPDATE SET
                display_name = excluded.display_name,
                game_profile_id = excluded.game_profile_id,
                steam_app_id_override = excluded.steam_app_id_override,
                install_directory = excluded.install_directory,
                executable_path = excluded.executable_path,
                launch_arguments = excluded.launch_arguments,
                stop_command = excluded.stop_command,
                auto_start = excluded.auto_start,
                restart_on_crash = excluded.restart_on_crash,
                ports_json = excluded.ports_json,
                configuration_files_json = excluded.configuration_files_json,
                map_directories_json = excluded.map_directories_json,
                save_directories_json = excluded.save_directories_json,
                imported_from_scan = excluded.imported_from_scan,
                detection_source = excluded.detection_source,
                detection_confidence = excluded.detection_confidence,
                updated_at = excluded.updated_at;
            """;

        command.Parameters.AddWithValue("$id", instance.Id.ToString("D"));
        command.Parameters.AddWithValue("$display_name", instance.DisplayName);
        command.Parameters.AddWithValue("$game_profile_id", instance.GameProfileId);
        command.Parameters.AddWithValue("$steam_app_id_override", (object?)instance.SteamAppIdOverride ?? DBNull.Value);
        command.Parameters.AddWithValue("$install_directory", instance.InstallDirectory);
        command.Parameters.AddWithValue("$executable_path", instance.ExecutablePath);
        command.Parameters.AddWithValue("$launch_arguments", instance.LaunchArguments);
        command.Parameters.AddWithValue("$stop_command", instance.StopCommand);
        command.Parameters.AddWithValue("$auto_start", instance.AutoStart ? 1 : 0);
        command.Parameters.AddWithValue("$restart_on_crash", instance.RestartOnCrash ? 1 : 0);
        command.Parameters.AddWithValue("$ports_json", JsonSerializer.Serialize(instance.Ports, JsonDefaults.Options));
        command.Parameters.AddWithValue("$configuration_files_json", JsonSerializer.Serialize(instance.ConfigurationFiles, JsonDefaults.Options));
        command.Parameters.AddWithValue("$map_directories_json", JsonSerializer.Serialize(instance.MapDirectories, JsonDefaults.Options));
        command.Parameters.AddWithValue("$save_directories_json", JsonSerializer.Serialize(instance.SaveDirectories, JsonDefaults.Options));
        command.Parameters.AddWithValue("$imported_from_scan", instance.ImportedFromScan ? 1 : 0);
        command.Parameters.AddWithValue("$detection_source", instance.DetectionSource ?? string.Empty);
        command.Parameters.AddWithValue("$detection_confidence", instance.DetectionConfidence);
        command.Parameters.AddWithValue("$created_at", instance.CreatedAt.ToString("O"));
        command.Parameters.AddWithValue("$updated_at", instance.UpdatedAt.ToString("O"));

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM server_instances WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureColumnAsync(
        SqliteConnection connection,
        string columnName,
        string definition,
        CancellationToken cancellationToken)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var query = connection.CreateCommand();
        query.CommandText = "PRAGMA table_info(server_instances);";
        await using (var reader = await query.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                columns.Add(reader.GetString(reader.GetOrdinal("name")));
            }
        }

        if (columns.Contains(columnName))
        {
            return;
        }

        var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE server_instances ADD COLUMN {columnName} {definition};";
        await alter.ExecuteNonQueryAsync(cancellationToken);
    }

    private static ServerInstance ReadServer(SqliteDataReader reader)
    {
        return new ServerInstance
        {
            Id = Guid.Parse(reader.GetString(reader.GetOrdinal("id"))),
            DisplayName = reader.GetString(reader.GetOrdinal("display_name")),
            GameProfileId = reader.GetString(reader.GetOrdinal("game_profile_id")),
            SteamAppIdOverride = reader.IsDBNull(reader.GetOrdinal("steam_app_id_override"))
                ? null
                : reader.GetInt32(reader.GetOrdinal("steam_app_id_override")),
            InstallDirectory = reader.GetString(reader.GetOrdinal("install_directory")),
            ExecutablePath = reader.GetString(reader.GetOrdinal("executable_path")),
            LaunchArguments = reader.GetString(reader.GetOrdinal("launch_arguments")),
            StopCommand = reader.GetString(reader.GetOrdinal("stop_command")),
            AutoStart = reader.GetInt32(reader.GetOrdinal("auto_start")) == 1,
            RestartOnCrash = reader.GetInt32(reader.GetOrdinal("restart_on_crash")) == 1,
            Ports = DeserializeDictionary(ReadOptionalString(reader, "ports_json", "{}")),
            ConfigurationFiles = DeserializeList(ReadOptionalString(reader, "configuration_files_json", "[]")),
            MapDirectories = DeserializeList(ReadOptionalString(reader, "map_directories_json", "[]")),
            SaveDirectories = DeserializeList(ReadOptionalString(reader, "save_directories_json", "[]")),
            ImportedFromScan = ReadOptionalInt(reader, "imported_from_scan") == 1,
            DetectionSource = ReadOptionalString(reader, "detection_source", string.Empty),
            DetectionConfidence = ReadOptionalInt(reader, "detection_confidence"),
            CreatedAt = DateTimeOffset.Parse(reader.GetString(reader.GetOrdinal("created_at"))),
            UpdatedAt = DateTimeOffset.Parse(reader.GetString(reader.GetOrdinal("updated_at")))
        };
    }

    private static string ReadOptionalString(SqliteDataReader reader, string column, string fallback)
    {
        var ordinal = TryGetOrdinal(reader, column);
        return ordinal < 0 || reader.IsDBNull(ordinal) ? fallback : reader.GetString(ordinal);
    }

    private static int ReadOptionalInt(SqliteDataReader reader, string column)
    {
        var ordinal = TryGetOrdinal(reader, column);
        return ordinal < 0 || reader.IsDBNull(ordinal) ? 0 : reader.GetInt32(ordinal);
    }

    private static int TryGetOrdinal(SqliteDataReader reader, string column)
    {
        for (var index = 0; index < reader.FieldCount; index++)
        {
            if (string.Equals(reader.GetName(index), column, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    private static Dictionary<string, int> DeserializeDictionary(string json)
    {
        return JsonSerializer.Deserialize<Dictionary<string, int>>(json, JsonDefaults.Options)
            ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }

    private static List<string> DeserializeList(string json)
    {
        return JsonSerializer.Deserialize<List<string>>(json, JsonDefaults.Options) ?? [];
    }
}
