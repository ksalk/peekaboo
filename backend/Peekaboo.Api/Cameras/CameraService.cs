using System.Globalization;
using Microsoft.Data.Sqlite;
using Peekaboo.Api.Data;

namespace Peekaboo.Api.Cameras;

public sealed class CameraService(AppDatabase database)
{
    private const string Columns =
        "c.id, c.nvr_id, n.name, c.name, c.main_stream_id, c.sub_stream_id, c.created_at, c.updated_at";

    public IReadOnlyList<CameraDto> List()
    {
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {Columns}
            FROM cameras c
            JOIN nvrs n ON n.id = c.nvr_id
            ORDER BY n.name COLLATE NOCASE, c.name COLLATE NOCASE
            """;

        var cameras = new List<CameraDto>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cameras.Add(ReadCamera(reader));
        }

        return cameras;
    }

    public IReadOnlyList<CameraDto> ListForNvr(string nvrId)
    {
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {Columns}
            FROM cameras c
            JOIN nvrs n ON n.id = c.nvr_id
            WHERE c.nvr_id = $nvrId
            ORDER BY c.name COLLATE NOCASE
            """;
        command.Parameters.AddWithValue("$nvrId", nvrId);

        var cameras = new List<CameraDto>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cameras.Add(ReadCamera(reader));
        }

        return cameras;
    }

    public CameraDto? Get(string id)
    {
        using var connection = database.Open();
        return Get(connection, id);
    }

    public CameraDto? Create(string nvrId, string name, string mainStreamId, string subStreamId)
    {
        var id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;

        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();

        if (!NvrExists(connection, transaction, nvrId))
        {
            transaction.Rollback();
            return null;
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO cameras (id, nvr_id, name, main_stream_id, sub_stream_id, created_at, updated_at)
                VALUES ($id, $nvrId, $name, $mainStreamId, $subStreamId, $createdAt, $updatedAt)
                """;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$nvrId", nvrId);
            command.Parameters.AddWithValue("$name", name);
            command.Parameters.AddWithValue("$mainStreamId", mainStreamId);
            command.Parameters.AddWithValue("$subStreamId", subStreamId);
            command.Parameters.AddWithValue("$createdAt", Timestamp(now));
            command.Parameters.AddWithValue("$updatedAt", Timestamp(now));
            command.ExecuteNonQuery();
        }

        var camera = Get(connection, id, transaction);
        transaction.Commit();
        return camera;
    }

    public IReadOnlyList<CameraDto>? CreateMany(
        string nvrId,
        IReadOnlyList<NewCamera> requests)
    {
        if (requests.Count == 0)
        {
            return [];
        }

        var now = DateTimeOffset.UtcNow;

        using var connection = database.Open();
        using var transaction = connection.BeginTransaction();

        if (!NvrExists(connection, transaction, nvrId))
        {
            transaction.Rollback();
            return null;
        }

        var streamIds = new HashSet<string>(StringComparer.Ordinal);
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                "SELECT main_stream_id, sub_stream_id FROM cameras WHERE nvr_id = $nvrId";
            command.Parameters.AddWithValue("$nvrId", nvrId);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                streamIds.Add(reader.GetString(0));
                streamIds.Add(reader.GetString(1));
            }
        }

        var created = new List<CameraDto>();

        foreach (var request in requests)
        {
            if (streamIds.Contains(request.MainStreamId) ||
                streamIds.Contains(request.SubStreamId))
            {
                continue;
            }

            var id = Guid.NewGuid().ToString("N");
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    INSERT INTO cameras (
                        id, nvr_id, name, main_stream_id, sub_stream_id, created_at, updated_at)
                    VALUES (
                        $id, $nvrId, $name, $mainStreamId, $subStreamId, $createdAt, $updatedAt)
                    """;
                command.Parameters.AddWithValue("$id", id);
                command.Parameters.AddWithValue("$nvrId", nvrId);
                command.Parameters.AddWithValue("$name", request.Name);
                command.Parameters.AddWithValue("$mainStreamId", request.MainStreamId);
                command.Parameters.AddWithValue("$subStreamId", request.SubStreamId);
                command.Parameters.AddWithValue("$createdAt", Timestamp(now));
                command.Parameters.AddWithValue("$updatedAt", Timestamp(now));
                command.ExecuteNonQuery();
            }

            streamIds.Add(request.MainStreamId);
            streamIds.Add(request.SubStreamId);

            if (Get(connection, id, transaction) is { } camera)
            {
                created.Add(camera);
            }
        }

        transaction.Commit();
        return created;
    }

    public CameraDto? Update(
        string nvrId,
        string cameraId,
        string name,
        string mainStreamId,
        string subStreamId)
    {
        var now = DateTimeOffset.UtcNow;

        using var connection = database.Open();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                UPDATE cameras
                SET name = $name,
                    main_stream_id = $mainStreamId,
                    sub_stream_id = $subStreamId,
                    updated_at = $updatedAt
                WHERE id = $id AND nvr_id = $nvrId
                """;
            command.Parameters.AddWithValue("$id", cameraId);
            command.Parameters.AddWithValue("$nvrId", nvrId);
            command.Parameters.AddWithValue("$name", name);
            command.Parameters.AddWithValue("$mainStreamId", mainStreamId);
            command.Parameters.AddWithValue("$subStreamId", subStreamId);
            command.Parameters.AddWithValue("$updatedAt", Timestamp(now));

            if (command.ExecuteNonQuery() == 0)
            {
                return null;
            }
        }

        return Get(connection, cameraId);
    }

    public bool Delete(string nvrId, string cameraId)
    {
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM cameras WHERE id = $id AND nvr_id = $nvrId";
        command.Parameters.AddWithValue("$id", cameraId);
        command.Parameters.AddWithValue("$nvrId", nvrId);
        return command.ExecuteNonQuery() > 0;
    }

    public IReadOnlyList<string> ListCameraIdsForNvr(string nvrId)
    {
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM cameras WHERE nvr_id = $nvrId";
        command.Parameters.AddWithValue("$nvrId", nvrId);

        var ids = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    public CameraPlaybackSource? GetPlaybackSource(string cameraId)
    {
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.id, c.name, n.id, n.transport, n.base_url, n.sdk_port,
                   c.main_stream_id, n.time_zone
            FROM cameras c
            JOIN nvrs n ON n.id = c.nvr_id
            WHERE c.id = $id
            """;
        command.Parameters.AddWithValue("$id", cameraId);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var baseUrl = reader.GetString(4);
        return new CameraPlaybackSource(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            new Uri(baseUrl, UriKind.Absolute).Host.Trim('[', ']'),
            reader.GetInt32(5),
            baseUrl,
            reader.GetString(6),
            reader.GetString(7));
    }

    public CameraStreamTarget? GetStreamTarget(string cameraId, CameraStream stream)
    {
        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.id, c.name, n.id, n.transport, n.base_url, n.sdk_port,
                   c.main_stream_id, c.sub_stream_id
            FROM cameras c
            JOIN nvrs n ON n.id = c.nvr_id
            WHERE c.id = $id
            """;
        command.Parameters.AddWithValue("$id", cameraId);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var baseUrl = reader.GetString(4);
        var streamId = stream == CameraStream.Main
            ? reader.GetString(6)
            : reader.GetString(7);

        return new CameraStreamTarget(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            new Uri(baseUrl, UriKind.Absolute).Host.Trim('[', ']'),
            reader.GetInt32(5),
            streamId,
            stream,
            IsapiStreamUrl.Build(baseUrl, streamId));
    }

    private static CameraDto? Get(
        SqliteConnection connection,
        string id,
        SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {Columns}
            FROM cameras c
            JOIN nvrs n ON n.id = c.nvr_id
            WHERE c.id = $id
            """;
        command.Parameters.AddWithValue("$id", id);

        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadCamera(reader) : null;
    }

    private static bool NvrExists(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string nvrId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM nvrs WHERE id = $id";
        command.Parameters.AddWithValue("$id", nvrId);
        return command.ExecuteScalar() is not null;
    }

    private static CameraDto ReadCamera(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            ParseTimestamp(reader.GetString(6)),
            ParseTimestamp(reader.GetString(7)));

    private static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.None);

    private static string Timestamp(DateTimeOffset value) =>
        value.ToString("O", CultureInfo.InvariantCulture);
}
