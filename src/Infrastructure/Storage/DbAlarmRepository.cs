using CraneService.Application.Monitoring;
using CraneService.Core.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace CraneService.Infrastructure.Storage
{
    public sealed class DbAlarmRepository : IAlarmRepository
    {
        private readonly DatabaseOptions _options;

        public DbAlarmRepository(IOptions<DatabaseOptions> options)
        {
            _options = options.Value;
            if (_options.Enabled)
            {
                Initialize();
            }
        }

        public async Task UpsertStateAsync(AlarmStateRecord state, CancellationToken cancellationToken = default)
        {
            if (!_options.Enabled)
            {
                return;
            }

            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(cancellationToken);

            const string sql = @"
INSERT INTO CraneAlarmState
(AlarmId, DeviceId, AlarmType, Level, State, FirstTriggeredUtc, LastUpdatedUtc, ClearedUtc, AcknowledgedUtc, AcknowledgedBy, DisposedUtc, DisposedBy, LastMessage)
VALUES ($id, $dev, $type, $level, $state, $first, $last, $cleared, $ackUtc, $ackBy, $dispUtc, $dispBy, $msg)
ON CONFLICT(AlarmId) DO UPDATE SET
  DeviceId = excluded.DeviceId,
  AlarmType = excluded.AlarmType,
  Level = excluded.Level,
  State = excluded.State,
  FirstTriggeredUtc = excluded.FirstTriggeredUtc,
  LastUpdatedUtc = excluded.LastUpdatedUtc,
  ClearedUtc = excluded.ClearedUtc,
  AcknowledgedUtc = excluded.AcknowledgedUtc,
  AcknowledgedBy = excluded.AcknowledgedBy,
  DisposedUtc = excluded.DisposedUtc,
  DisposedBy = excluded.DisposedBy,
  LastMessage = excluded.LastMessage;";

            await using var cmd = new SqliteCommand(sql, connection);
            cmd.Parameters.AddWithValue("$id", state.AlarmId);
            cmd.Parameters.AddWithValue("$dev", state.DeviceId);
            cmd.Parameters.AddWithValue("$type", state.AlarmType);
            cmd.Parameters.AddWithValue("$level", (int)state.Level);
            cmd.Parameters.AddWithValue("$state", (int)state.State);
            cmd.Parameters.AddWithValue("$first", state.FirstTriggeredUtc.UtcDateTime);
            cmd.Parameters.AddWithValue("$last", state.LastUpdatedUtc.UtcDateTime);
            cmd.Parameters.AddWithValue("$cleared", (object?)state.ClearedUtc?.UtcDateTime ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ackUtc", (object?)state.AcknowledgedUtc?.UtcDateTime ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ackBy", (object?)state.AcknowledgedBy ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dispUtc", (object?)state.DisposedUtc?.UtcDateTime ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dispBy", (object?)state.DisposedBy ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$msg", (object?)state.LastMessage ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task AppendHistoryAsync(AlarmHistoryRecord history, CancellationToken cancellationToken = default)
        {
            if (!_options.Enabled)
            {
                return;
            }

            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(cancellationToken);

            const string sql = @"
INSERT INTO CraneAlarmHistory
(AlarmId, DeviceId, AlarmType, Level, FromState, ToState, OccurredUtc, Message, Operator)
VALUES ($id, $dev, $type, $level, $from, $to, $ts, $msg, $op);";

            await using var cmd = new SqliteCommand(sql, connection);
            cmd.Parameters.AddWithValue("$id", history.AlarmId);
            cmd.Parameters.AddWithValue("$dev", history.DeviceId);
            cmd.Parameters.AddWithValue("$type", history.AlarmType);
            cmd.Parameters.AddWithValue("$level", (int)history.Level);
            cmd.Parameters.AddWithValue("$from", (int)history.FromState);
            cmd.Parameters.AddWithValue("$to", (int)history.ToState);
            cmd.Parameters.AddWithValue("$ts", history.OccurredUtc.UtcDateTime);
            cmd.Parameters.AddWithValue("$msg", (object?)history.Message ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$op", (object?)history.Operator ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<AlarmStateRecord>> GetActiveAlarmsAsync(string? deviceId, CancellationToken cancellationToken = default)
        {
            var list = new List<AlarmStateRecord>();
            if (!_options.Enabled)
            {
                return list;
            }

            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(cancellationToken);

            const string sql = @"
SELECT AlarmId, DeviceId, AlarmType, Level, State, FirstTriggeredUtc, LastUpdatedUtc, ClearedUtc,
       AcknowledgedUtc, AcknowledgedBy, DisposedUtc, DisposedBy, LastMessage
FROM CraneAlarmState
WHERE DeviceId = $dev AND State IN (1, 3);";

            await using var cmd = new SqliteCommand(sql, connection);
            cmd.Parameters.AddWithValue("$dev", deviceId ?? string.Empty);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                list.Add(ReadState(reader));
            }

            return list;
        }

        public async Task<AlarmStateRecord?> GetAlarmAsync(string? alarmId, CancellationToken cancellationToken = default)
        {
            if (!_options.Enabled)
            {
                return null;
            }

            await using var connection = new SqliteConnection(_options.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            const string sql = @"
SELECT AlarmId, DeviceId, AlarmType, Level, State, FirstTriggeredUtc, LastUpdatedUtc, ClearedUtc,
       AcknowledgedUtc, AcknowledgedBy, DisposedUtc, DisposedBy, LastMessage
FROM CraneAlarmState
WHERE AlarmId = $id
LIMIT 1;";
            await using var cmd = new SqliteCommand(sql, connection);
            cmd.Parameters.AddWithValue("$id", alarmId ?? string.Empty);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                return ReadState(reader);
            }
            return null;
        }

        private static AlarmStateRecord ReadState(SqliteDataReader reader)
        {
            DateTimeOffset? ReadDto(int ordinal)
                => reader.IsDBNull(ordinal) ? null : new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(ordinal), DateTimeKind.Utc));

            return new AlarmStateRecord
            {
                AlarmId = reader.GetString(0),
                DeviceId = reader.GetString(1),
                AlarmType = reader.GetString(2),
                Level = (AlarmLevel)reader.GetInt32(3),
                State = (AlarmLifecycleState)reader.GetInt32(4),
                FirstTriggeredUtc = new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc)),
                LastUpdatedUtc = new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(6), DateTimeKind.Utc)),
                ClearedUtc = ReadDto(7),
                AcknowledgedUtc = ReadDto(8),
                AcknowledgedBy = reader.IsDBNull(9) ? null : reader.GetString(9),
                DisposedUtc = ReadDto(10),
                DisposedBy = reader.IsDBNull(11) ? null : reader.GetString(11),
                LastMessage = reader.IsDBNull(12) ? null : reader.GetString(12)
            };
        }

        private void Initialize()
        {
            using var connection = new SqliteConnection(_options.ConnectionString);
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS CraneAlarmState
(
    AlarmId TEXT NOT NULL PRIMARY KEY,
    DeviceId TEXT NOT NULL,
    AlarmType TEXT NOT NULL,
    Level INTEGER NOT NULL,
    State INTEGER NOT NULL,
    FirstTriggeredUtc TEXT NOT NULL,
    LastUpdatedUtc TEXT NOT NULL,
    ClearedUtc TEXT NULL,
    AcknowledgedUtc TEXT NULL,
    AcknowledgedBy TEXT NULL,
    DisposedUtc TEXT NULL,
    DisposedBy TEXT NULL,
    LastMessage TEXT NULL
);

CREATE TABLE IF NOT EXISTS CraneAlarmHistory
(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    AlarmId TEXT NOT NULL,
    DeviceId TEXT NOT NULL,
    AlarmType TEXT NOT NULL,
    Level INTEGER NOT NULL,
    FromState INTEGER NOT NULL,
    ToState INTEGER NOT NULL,
    OccurredUtc TEXT NOT NULL,
    Message TEXT NULL,
    Operator TEXT NULL
);";
            cmd.ExecuteNonQuery();
        }
    }
}

