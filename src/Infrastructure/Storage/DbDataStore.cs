using CraneService.Application.Storage;
using CraneService.Core.Models;
using CraneService.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace CraneService.Infrastructure.Storage
{
    public sealed class DbDataStore : IDataStore, IDeviceStateReader, IOutboxDispatcher
    {
        private readonly DatabaseOptions _options;

        public DbDataStore(IOptions<DatabaseOptions> options)
        {
            _options = options.Value;
            if (_options.Enabled)
            {
                Initialize();
            }
        }

        public async Task AppendDeviceDataAsync(
            DeviceData data,
            DateTimeOffset receivedAt,
            IngestionMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            if (!_options.Enabled)
            {
                return;
            }

            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            var rawTx = await connection.BeginTransactionAsync(cancellationToken);
            await using var transaction = (SqliteTransaction)rawTx;

            const string sqlDevice = @"
INSERT INTO CraneDevice (DeviceId, CraneType)
VALUES ($deviceId, $craneType)
ON CONFLICT(DeviceId) DO UPDATE SET CraneType = excluded.CraneType;";

            await using (var cmd = new SqliteCommand(sqlDevice, connection, transaction))
            {
                cmd.Parameters.AddWithValue("$deviceId", data.DeviceId);
                cmd.Parameters.AddWithValue("$craneType", (int)data.CraneType);
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }

            const string sqlData = @"
INSERT INTO CraneData
(DeviceId, TimestampUtc, Weight, Height, WindSpeed, OperatorId, OperationId, MechanismName, ParametersJson, StatusesJson, SourcesJson, Seq, DeviceTimestampUnixMs, RemoteEndPoint, Mode, ProtocolVersion)
VALUES ($deviceId, $ts, $weight, $height, $windSpeed, $operatorId, $operationId, $mechanismName, $params, $statuses, $sources, $seq, $deviceTs, $remote, $mode, $ver);";

            var parametersJson = System.Text.Json.JsonSerializer.Serialize(data.Parameters);
            var statusesJson = System.Text.Json.JsonSerializer.Serialize(data.Statuses);
            var sourcesJson = System.Text.Json.JsonSerializer.Serialize(data.Sources);

            await using (var cmd = new SqliteCommand(sqlData, connection, transaction))
            {
                cmd.Parameters.AddWithValue("$deviceId", data.DeviceId);
                cmd.Parameters.AddWithValue("$ts", receivedAt.UtcDateTime);
                cmd.Parameters.AddWithValue("$weight", data.Weight);
                cmd.Parameters.AddWithValue("$height", data.Height);
                cmd.Parameters.AddWithValue("$windSpeed", data.WindSpeed);
                cmd.Parameters.AddWithValue("$operatorId", (object?)data.OperatorId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$operationId", (object?)data.OperationId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$mechanismName", (object?)data.MechanismName ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$params", parametersJson);
                cmd.Parameters.AddWithValue("$statuses", statusesJson);
                cmd.Parameters.AddWithValue("$sources", sourcesJson);
                cmd.Parameters.AddWithValue("$seq", (object?)metadata?.Seq ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$deviceTs", (object?)metadata?.DeviceTimestampUnixMs ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$remote", (object?)metadata?.RemoteEndPoint ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$mode", (object?)metadata?.Mode ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ver", (object?)metadata?.ProtocolVersion ?? DBNull.Value);
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }

            long dataId;
            await using (var idCmd = new SqliteCommand("SELECT last_insert_rowid();", connection, transaction))
            {
                var scalar = await idCmd.ExecuteScalarAsync(cancellationToken);
                dataId = scalar is long id ? id : 0;
            }
            await UpsertMechanismActionAsync(connection, transaction, data, receivedAt, dataId, cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            if (!string.IsNullOrWhiteSpace(data.DeviceId) && metadata?.Seq is not null)
            {
                await UpdateDeviceStateAsync(data.DeviceId, metadata.Seq.Value, receivedAt, cancellationToken);
            }
        }

        public async Task AppendEventAsync(
            string eventType,
            string message,
            DateTimeOffset occurredAt,
            IngestionMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            if (!_options.Enabled)
            {
                return;
            }

            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(cancellationToken);

            if (!_options.OutboxEnabled)
            {
                await InsertCraneAlarmEventAsync(connection, eventType, message, occurredAt, metadata, cancellationToken);
                return;
            }

            const string sqlOutbox = @"
INSERT INTO OutboxMessage
(Type, PayloadJson, Status, Attempts, NextAttemptUtc, LastError, CreatedUtc, ProcessedUtc)
VALUES
($type, $payload, 0, 0, $nextAttemptUtc, NULL, $createdUtc, NULL);";
            var payloadJson = System.Text.Json.JsonSerializer.Serialize(new OutboxEventPayload
            {
                EventType = eventType,
                Message = message,
                OccurredAtUtc = occurredAt.UtcDateTime,
                Metadata = metadata
            });

            await using var cmd = new SqliteCommand(sqlOutbox, connection);
            cmd.Parameters.AddWithValue("$type", "crane_event");
            cmd.Parameters.AddWithValue("$payload", payloadJson);
            cmd.Parameters.AddWithValue("$nextAttemptUtc", DateTime.UtcNow);
            cmd.Parameters.AddWithValue("$createdUtc", DateTime.UtcNow);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<int> DispatchPendingEventsAsync(CancellationToken cancellationToken = default)
        {
            if (!_options.Enabled || !_options.OutboxEnabled)
            {
                return 0;
            }

            var batchSize = Math.Clamp(_options.OutboxBatchSize, 10, 2000);
            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

            var entries = new List<(long Id, string PayloadJson, int Attempts)>();
            await using (var select = new SqliteCommand(@"
SELECT Id, PayloadJson, Attempts
FROM OutboxMessage
WHERE Status = 0
  AND NextAttemptUtc <= $now
ORDER BY Id ASC
LIMIT $limit;", connection, tx))
            {
                select.Parameters.AddWithValue("$now", DateTime.UtcNow);
                select.Parameters.AddWithValue("$limit", batchSize);
                await using var reader = await select.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    entries.Add((reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2)));
                }
            }

            var processed = 0;
            var maxAttempts = Math.Clamp(_options.OutboxMaxAttempts, 1, 1000);
            foreach (var entry in entries)
            {
                try
                {
                    var payload = System.Text.Json.JsonSerializer.Deserialize<OutboxEventPayload>(entry.PayloadJson);
                    if (payload is null || string.IsNullOrWhiteSpace(payload.EventType))
                    {
                        throw new InvalidOperationException("Outbox payload invalid.");
                    }

                    await InsertCraneAlarmEventAsync(
                        connection,
                        payload.EventType,
                        payload.Message,
                        new DateTimeOffset(payload.OccurredAtUtc, TimeSpan.Zero),
                        payload.Metadata,
                        cancellationToken,
                        tx);

                    await using var done = new SqliteCommand(@"
UPDATE OutboxMessage
SET Status = 1, ProcessedUtc = $processedUtc, LastError = NULL
WHERE Id = $id;", connection, tx);
                    done.Parameters.AddWithValue("$processedUtc", DateTime.UtcNow);
                    done.Parameters.AddWithValue("$id", entry.Id);
                    await done.ExecuteNonQueryAsync(cancellationToken);
                    processed++;
                }
                catch (Exception ex)
                {
                    var nextAttempts = entry.Attempts + 1;
                    if (nextAttempts >= maxAttempts)
                    {
                        await using var dlqInsert = new SqliteCommand(@"
INSERT INTO OutboxDeadLetter
(OutboxId, Type, PayloadJson, Attempts, LastError, CreatedUtc, DeadLetteredUtc)
SELECT Id, Type, PayloadJson, $attempts, $err, CreatedUtc, $deadLetteredUtc
FROM OutboxMessage
WHERE Id = $id;", connection, tx);
                        dlqInsert.Parameters.AddWithValue("$attempts", nextAttempts);
                        dlqInsert.Parameters.AddWithValue("$err", ex.Message);
                        dlqInsert.Parameters.AddWithValue("$deadLetteredUtc", DateTime.UtcNow);
                        dlqInsert.Parameters.AddWithValue("$id", entry.Id);
                        await dlqInsert.ExecuteNonQueryAsync(cancellationToken);

                        await using var markDead = new SqliteCommand(@"
UPDATE OutboxMessage
SET Status = 2, Attempts = $attempts, LastError = $err, ProcessedUtc = $processedUtc
WHERE Id = $id;", connection, tx);
                        markDead.Parameters.AddWithValue("$attempts", nextAttempts);
                        markDead.Parameters.AddWithValue("$err", ex.Message);
                        markDead.Parameters.AddWithValue("$processedUtc", DateTime.UtcNow);
                        markDead.Parameters.AddWithValue("$id", entry.Id);
                        await markDead.ExecuteNonQueryAsync(cancellationToken);
                        continue;
                    }

                    await using var fail = new SqliteCommand(@"
UPDATE OutboxMessage
SET Attempts = Attempts + 1,
    LastError = $err,
    NextAttemptUtc = $next
WHERE Id = $id;", connection, tx);
                    fail.Parameters.AddWithValue("$err", ex.Message);
                    fail.Parameters.AddWithValue("$next", DateTime.UtcNow.AddSeconds(Math.Min(60, Math.Max(3, entry.Attempts + 1))));
                    fail.Parameters.AddWithValue("$id", entry.Id);
                    await fail.ExecuteNonQueryAsync(cancellationToken);
                }
            }

            await tx.CommitAsync(cancellationToken);
            return processed;
        }

        private void Initialize()
        {
            using var connection = new SqliteConnection(_options.ConnectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS CraneDevice
(
    Id        INTEGER PRIMARY KEY AUTOINCREMENT,
    DeviceId  TEXT    NOT NULL UNIQUE,
    CraneType INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS CraneData
(
    Id            INTEGER PRIMARY KEY AUTOINCREMENT,
    DeviceId      TEXT    NOT NULL,
    TimestampUtc  TEXT    NOT NULL,
    Weight        REAL    NOT NULL,
    Height        REAL    NOT NULL,
    WindSpeed     REAL    NOT NULL,
    OperatorId    TEXT    NULL,
    OperationId   TEXT    NULL,
    MechanismName TEXT    NULL,
    ParametersJson TEXT   NOT NULL,
    StatusesJson   TEXT   NOT NULL,
    SourcesJson    TEXT   NOT NULL,
    Seq            INTEGER NULL,
    DeviceTimestampUnixMs INTEGER NULL,
    RemoteEndPoint TEXT NULL,
    Mode           TEXT NULL,
    ProtocolVersion INTEGER NULL
);

CREATE TABLE IF NOT EXISTS CraneAlarm
(
    Id           INTEGER PRIMARY KEY AUTOINCREMENT,
    EventType    TEXT    NOT NULL,
    Message      TEXT    NOT NULL,
    TimestampUtc TEXT    NOT NULL,
    DeviceId     TEXT    NULL,
    Seq          INTEGER NULL,
    DeviceTimestampUnixMs INTEGER NULL,
    RemoteEndPoint TEXT NULL,
    Mode         TEXT NULL,
    ProtocolVersion INTEGER NULL,
    FrameType    TEXT NULL,
    Flags        INTEGER NULL,
    PayloadLength INTEGER NULL,
    Crc32Expected INTEGER NULL,
    Crc32Actual  INTEGER NULL,
    Crc32Ok      INTEGER NULL,
    ErrorCode    TEXT NULL,
    ErrorMessage TEXT NULL,
    ClientVersion TEXT NULL,
    OperatorId    TEXT NULL,
    OperationId   TEXT NULL,
    MechanismName TEXT NULL
);

CREATE TABLE IF NOT EXISTS CraneDeviceState
(
    DeviceId TEXT NOT NULL PRIMARY KEY,
    LastSeq INTEGER NOT NULL,
    UpdatedUtc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS CraneMechanismAction
(
    Id            INTEGER PRIMARY KEY AUTOINCREMENT,
    OperationId   TEXT NOT NULL UNIQUE,
    DeviceId      TEXT NOT NULL,
    MechanismName TEXT NULL,
    OperatorId    TEXT NULL,
    StartUtc      TEXT NOT NULL,
    EndUtc        TEXT NULL,
    StartDataId   INTEGER NULL,
    EndDataId     INTEGER NULL,
    Status        TEXT NOT NULL,
    CreatedAtUtc  TEXT NOT NULL,
    UpdatedAtUtc  TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS OutboxMessage
(
    Id            INTEGER PRIMARY KEY AUTOINCREMENT,
    Type          TEXT NOT NULL,
    PayloadJson   TEXT NOT NULL,
    Status        INTEGER NOT NULL,
    Attempts      INTEGER NOT NULL,
    NextAttemptUtc TEXT NOT NULL,
    LastError     TEXT NULL,
    CreatedUtc    TEXT NOT NULL,
    ProcessedUtc  TEXT NULL
);
CREATE INDEX IF NOT EXISTS IX_OutboxMessage_Status_NextAttemptUtc ON OutboxMessage(Status, NextAttemptUtc);

CREATE TABLE IF NOT EXISTS OutboxDeadLetter
(
    Id             INTEGER PRIMARY KEY AUTOINCREMENT,
    OutboxId       INTEGER NOT NULL,
    Type           TEXT NOT NULL,
    PayloadJson    TEXT NOT NULL,
    Attempts       INTEGER NOT NULL,
    LastError      TEXT NULL,
    CreatedUtc     TEXT NOT NULL,
    DeadLetteredUtc TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS IX_OutboxDeadLetter_OutboxId ON OutboxDeadLetter(OutboxId);
";
            cmd.ExecuteNonQuery();

            EnsureColumnExists(connection, "CraneData", "Seq", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneData", "DeviceTimestampUnixMs", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneData", "RemoteEndPoint", "TEXT NULL");
            EnsureColumnExists(connection, "CraneData", "Mode", "TEXT NULL");
            EnsureColumnExists(connection, "CraneData", "ProtocolVersion", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneData", "SourcesJson", "TEXT NOT NULL DEFAULT '[]'");
            EnsureColumnExists(connection, "CraneData", "OperatorId", "TEXT NULL");
            EnsureColumnExists(connection, "CraneData", "OperationId", "TEXT NULL");
            EnsureColumnExists(connection, "CraneData", "MechanismName", "TEXT NULL");

            EnsureColumnExists(connection, "CraneAlarm", "DeviceId", "TEXT NULL");
            EnsureColumnExists(connection, "CraneAlarm", "Seq", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneAlarm", "DeviceTimestampUnixMs", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneAlarm", "RemoteEndPoint", "TEXT NULL");
            EnsureColumnExists(connection, "CraneAlarm", "Mode", "TEXT NULL");
            EnsureColumnExists(connection, "CraneAlarm", "ProtocolVersion", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneAlarm", "FrameType", "TEXT NULL");
            EnsureColumnExists(connection, "CraneAlarm", "Flags", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneAlarm", "PayloadLength", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneAlarm", "Crc32Expected", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneAlarm", "Crc32Actual", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneAlarm", "Crc32Ok", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneAlarm", "ErrorCode", "TEXT NULL");
            EnsureColumnExists(connection, "CraneAlarm", "ErrorMessage", "TEXT NULL");
            EnsureColumnExists(connection, "CraneAlarm", "ClientVersion", "TEXT NULL");
            EnsureColumnExists(connection, "CraneAlarm", "OperatorId", "TEXT NULL");
            EnsureColumnExists(connection, "CraneAlarm", "OperationId", "TEXT NULL");
            EnsureColumnExists(connection, "CraneAlarm", "MechanismName", "TEXT NULL");

            EnsureColumnExists(connection, "CraneMechanismAction", "MechanismName", "TEXT NULL");
            EnsureColumnExists(connection, "CraneMechanismAction", "OperatorId", "TEXT NULL");
            EnsureColumnExists(connection, "CraneMechanismAction", "StartDataId", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneMechanismAction", "EndDataId", "INTEGER NULL");
            EnsureColumnExists(connection, "CraneMechanismAction", "Status", "TEXT NOT NULL DEFAULT 'Running'");
            EnsureColumnExists(connection, "CraneMechanismAction", "CreatedAtUtc", "TEXT NULL");
            EnsureColumnExists(connection, "CraneMechanismAction", "UpdatedAtUtc", "TEXT NULL");
            EnsureColumnExists(connection, "OutboxMessage", "Type", "TEXT NOT NULL DEFAULT 'crane_event'");
            EnsureColumnExists(connection, "OutboxMessage", "PayloadJson", "TEXT NOT NULL DEFAULT '{}'");
            EnsureColumnExists(connection, "OutboxMessage", "Status", "INTEGER NOT NULL DEFAULT 0");
            EnsureColumnExists(connection, "OutboxMessage", "Attempts", "INTEGER NOT NULL DEFAULT 0");
            EnsureColumnExists(connection, "OutboxMessage", "NextAttemptUtc", "TEXT NULL");
            EnsureColumnExists(connection, "OutboxMessage", "LastError", "TEXT NULL");
            EnsureColumnExists(connection, "OutboxMessage", "CreatedUtc", "TEXT NULL");
            EnsureColumnExists(connection, "OutboxMessage", "ProcessedUtc", "TEXT NULL");
            EnsureColumnExists(connection, "OutboxDeadLetter", "OutboxId", "INTEGER NOT NULL DEFAULT 0");
            EnsureColumnExists(connection, "OutboxDeadLetter", "Type", "TEXT NOT NULL DEFAULT 'crane_event'");
            EnsureColumnExists(connection, "OutboxDeadLetter", "PayloadJson", "TEXT NOT NULL DEFAULT '{}'");
            EnsureColumnExists(connection, "OutboxDeadLetter", "Attempts", "INTEGER NOT NULL DEFAULT 0");
            EnsureColumnExists(connection, "OutboxDeadLetter", "LastError", "TEXT NULL");
            EnsureColumnExists(connection, "OutboxDeadLetter", "CreatedUtc", "TEXT NULL");
            EnsureColumnExists(connection, "OutboxDeadLetter", "DeadLetteredUtc", "TEXT NULL");
        }

        private static async Task InsertCraneAlarmEventAsync(
            SqliteConnection connection,
            string eventType,
            string message,
            DateTimeOffset occurredAt,
            IngestionMetadata? metadata,
            CancellationToken cancellationToken,
            SqliteTransaction? transaction = null)
        {
            const string sql = @"
INSERT INTO CraneAlarm
(EventType, Message, TimestampUtc, DeviceId, Seq, DeviceTimestampUnixMs, RemoteEndPoint, Mode, ProtocolVersion, FrameType, Flags, PayloadLength, Crc32Expected, Crc32Actual, Crc32Ok, ErrorCode, ErrorMessage, ClientVersion, OperatorId, OperationId, MechanismName)
VALUES ($eventType, $message, $ts, $deviceId, $seq, $deviceTs, $remote, $mode, $ver, $frameType, $flags, $payloadLen, $crcExp, $crcAct, $crcOk, $errCode, $errMsg, $clientVer, $operatorId, $operationId, $mechanismName);";

            await using var cmd = new SqliteCommand(sql, connection, transaction);
            cmd.Parameters.AddWithValue("$eventType", eventType);
            cmd.Parameters.AddWithValue("$message", message);
            cmd.Parameters.AddWithValue("$ts", occurredAt.UtcDateTime);
            cmd.Parameters.AddWithValue("$deviceId", (object?)metadata?.DeviceId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$seq", (object?)metadata?.Seq ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$deviceTs", (object?)metadata?.DeviceTimestampUnixMs ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$remote", (object?)metadata?.RemoteEndPoint ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$mode", (object?)metadata?.Mode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ver", (object?)metadata?.ProtocolVersion ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$frameType", (object?)metadata?.FrameType ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$flags", (object?)metadata?.Flags ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$payloadLen", (object?)metadata?.PayloadLength ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$crcExp", (object?)metadata?.Crc32Expected ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$crcAct", (object?)metadata?.Crc32Actual ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$crcOk", (object?)metadata?.Crc32Ok ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$errCode", (object?)metadata?.ErrorCode ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$errMsg", (object?)metadata?.ErrorMessage ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$clientVer", (object?)metadata?.ClientVersion ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$operatorId", (object?)metadata?.OperatorId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$operationId", (object?)metadata?.OperationId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$mechanismName", (object?)metadata?.MechanismName ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        private static async Task UpsertMechanismActionAsync(
            SqliteConnection connection,
            SqliteTransaction transaction,
            DeviceData data,
            DateTimeOffset receivedAt,
            long dataId,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(data.OperationId))
            {
                return;
            }

            const string sql = @"
INSERT INTO CraneMechanismAction
(OperationId, DeviceId, MechanismName, OperatorId, StartUtc, EndUtc, StartDataId, EndDataId, Status, CreatedAtUtc, UpdatedAtUtc)
VALUES
($operationId, $deviceId, $mechanismName, $operatorId, $startUtc, $endUtc, $startDataId, $endDataId, 'Running', $createdAtUtc, $updatedAtUtc)
ON CONFLICT(OperationId) DO UPDATE SET
    DeviceId = excluded.DeviceId,
    MechanismName = COALESCE(excluded.MechanismName, CraneMechanismAction.MechanismName),
    OperatorId = COALESCE(excluded.OperatorId, CraneMechanismAction.OperatorId),
    EndUtc = excluded.EndUtc,
    EndDataId = excluded.EndDataId,
    Status = 'Running',
    UpdatedAtUtc = excluded.UpdatedAtUtc;";

            await using var cmd = new SqliteCommand(sql, connection, transaction);
            cmd.Parameters.AddWithValue("$operationId", data.OperationId);
            cmd.Parameters.AddWithValue("$deviceId", data.DeviceId);
            cmd.Parameters.AddWithValue("$mechanismName", (object?)data.MechanismName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$operatorId", (object?)data.OperatorId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$startUtc", receivedAt.UtcDateTime);
            cmd.Parameters.AddWithValue("$endUtc", receivedAt.UtcDateTime);
            cmd.Parameters.AddWithValue("$startDataId", dataId);
            cmd.Parameters.AddWithValue("$endDataId", dataId);
            cmd.Parameters.AddWithValue("$createdAtUtc", receivedAt.UtcDateTime);
            cmd.Parameters.AddWithValue("$updatedAtUtc", receivedAt.UtcDateTime);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        private async Task UpdateDeviceStateAsync(string deviceId, uint lastSeq, DateTimeOffset receivedAt, CancellationToken cancellationToken)
        {
            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            const string sql = @"
INSERT INTO CraneDeviceState (DeviceId, LastSeq, UpdatedUtc)
VALUES ($deviceId, $lastSeq, $ts)
ON CONFLICT(DeviceId) DO UPDATE SET LastSeq = excluded.LastSeq, UpdatedUtc = excluded.UpdatedUtc;";

            await using var cmd = new SqliteCommand(sql, connection);
            cmd.Parameters.AddWithValue("$deviceId", deviceId);
            cmd.Parameters.AddWithValue("$lastSeq", (long)lastSeq);
            cmd.Parameters.AddWithValue("$ts", receivedAt.UtcDateTime);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<uint?> GetLastSeqAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            if (!_options.Enabled)
            {
                return null;
            }

            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            const string sql = "SELECT LastSeq FROM CraneDeviceState WHERE DeviceId = $deviceId LIMIT 1;";
            await using var cmd = new SqliteCommand(sql, connection);
            cmd.Parameters.AddWithValue("$deviceId", deviceId);
            var result = await cmd.ExecuteScalarAsync(cancellationToken);
            if (result == null || result == DBNull.Value)
            {
                return null;
            }

            if (result is long l && l >= 0)
            {
                return (uint)l;
            }

            return null;
        }

        private static void EnsureColumnExists(SqliteConnection connection, string table, string column, string definition)
        {
            using var check = connection.CreateCommand();
            check.CommandText = $"PRAGMA table_info({table});";
            using var reader = check.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.GetString(1);
                if (string.Equals(name, column, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            using var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
            alter.ExecuteNonQuery();
        }

        private sealed class OutboxEventPayload
        {
            public string EventType { get; set; } = string.Empty;
            public string Message { get; set; } = string.Empty;
            public DateTime OccurredAtUtc { get; set; }
            public IngestionMetadata? Metadata { get; set; }
        }
    }
}

