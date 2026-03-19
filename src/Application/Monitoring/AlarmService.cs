using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CraneService.Application.Storage;
using CraneService.Core.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace CraneService.Application.Monitoring
{
    public sealed class AlarmService : IAlarmService
    {
        private readonly ILogger<AlarmService> _logger;
        private readonly IAlarmRepository _repo;
        private readonly IDataStore _dataStore;
        private readonly AlarmOptions _options;
        private readonly DatabaseOptions _databaseOptions;

        private readonly ConcurrentDictionary<string, AlarmStateRecord> _cache = new();
        private readonly ConcurrentDictionary<string, DateTimeOffset> _ruleOverThresholdSince = new();
        private readonly ConcurrentDictionary<string, double> _ruleLastValue = new();
        private readonly SemaphoreSlim _dbRuleRefreshGate = new(1, 1);
        private DateTimeOffset _dbRulesLoadedAtUtc = DateTimeOffset.MinValue;
        private AlarmRuleDefinition[] _dbRules = Array.Empty<AlarmRuleDefinition>();

        public AlarmService(
            ILogger<AlarmService> logger,
            IAlarmRepository repo,
            IDataStore dataStore,
            IOptions<AlarmOptions> options,
            IOptions<DatabaseOptions> databaseOptions)
        {
            _logger = logger;
            _repo = repo;
            _dataStore = dataStore;
            _options = options.Value;
            _databaseOptions = databaseOptions.Value;
        }

        public async Task ProcessTelemetryAsync(DeviceData data, DateTimeOffset receivedAtUtc, IngestionMetadata? metadata, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(data.DeviceId))
            {
                return;
            }

            // 规则 1：超载
            if (_options.MaxWeight > 0)
            {
                var isAbove = data.Weight > _options.MaxWeight;
                var isActive = EvaluateSustainedActivation(
                    deviceId: data.DeviceId,
                    alarmType: "overweight",
                    isAboveThreshold: isAbove,
                    atUtc: receivedAtUtc,
                    sustainSeconds: _options.MaxWeightSustainSeconds);
                var msg = $"deviceId={data.DeviceId}, weight={data.Weight}, maxWeight={_options.MaxWeight}";
                await UpdateAlarmAsync(data.DeviceId, "overweight", AlarmLevel.Critical, isActive, msg, receivedAtUtc, cancellationToken);
            }

            // 规则 2：风速
            if (_options.MaxWindSpeed > 0)
            {
                var isAbove = data.WindSpeed > _options.MaxWindSpeed;
                var isActive = EvaluateSustainedActivation(
                    deviceId: data.DeviceId,
                    alarmType: "wind_speed_high",
                    isAboveThreshold: isAbove,
                    atUtc: receivedAtUtc,
                    sustainSeconds: _options.MaxWindSpeedSustainSeconds);
                var msg = $"deviceId={data.DeviceId}, windSpeed={data.WindSpeed}, maxWindSpeed={_options.MaxWindSpeed}";
                await UpdateAlarmAsync(data.DeviceId, "wind_speed_high", AlarmLevel.Major, isActive, msg, receivedAtUtc, cancellationToken);
            }

            // 规则 3：状态类（Active=>触发，Inactive=>恢复）
            if (data.Statuses is { Length: > 0 })
            {
                foreach (var s in data.Statuses)
                {
                    var type = s.Status switch
                    {
                        MonitoringStatus.OverloadProtection => "overload_protection",
                        MonitoringStatus.OverspeedProtection => "overspeed_protection",
                        MonitoringStatus.LimitPosition => "limit_position",
                        MonitoringStatus.Interlock => "interlock",
                        MonitoringStatus.AntiSlip => "anti_slip",
                        MonitoringStatus.EmergencyStop => "emergency_stop",
                        MonitoringStatus.SystemFault => "system_fault",
                        _ => $"status_{s.Status}"
                    };

                    var level = s.Status switch
                    {
                        MonitoringStatus.SystemFault => AlarmLevel.Major,
                        MonitoringStatus.EmergencyStop => AlarmLevel.Critical,
                        MonitoringStatus.OverloadProtection => AlarmLevel.Critical,
                        _ => AlarmLevel.Warning
                    };

                    var msg = $"deviceId={data.DeviceId}, status={s.Status}, active={s.Active}, description={s.Description}";
                    await UpdateAlarmAsync(data.DeviceId, type, level, s.Active, msg, receivedAtUtc, cancellationToken);
                }
            }

            // 规则 4：配置化规则（P1 v1，支持从 DB 动态读取）
            var dynamicRules = await GetEffectiveRulesAsync(cancellationToken);
            if (dynamicRules is { Length: > 0 })
            {
                foreach (var rule in dynamicRules)
                {
                    if (!rule.Enabled || string.IsNullOrWhiteSpace(rule.RuleId))
                    {
                        continue;
                    }

                    var alarmType = string.IsNullOrWhiteSpace(rule.AlarmType) ? $"rule_{rule.RuleId}" : rule.AlarmType;
                    var matched = EvaluateDynamicRuleMatched(data, rule, data.DeviceId, alarmType!);
                    var isActive = EvaluateSustainedActivation(
                        deviceId: data.DeviceId,
                        alarmType: alarmType!,
                        isAboveThreshold: matched,
                        atUtc: receivedAtUtc,
                        sustainSeconds: rule.SustainSeconds);
                    var level = ParseAlarmLevel(rule.Level);
                    var msg = $"ruleId={rule.RuleId}, ruleType={rule.RuleType}, source={rule.Source}, comparator={rule.Comparator}, threshold={rule.Threshold}, deviceId={data.DeviceId}";
                    await UpdateAlarmAsync(data.DeviceId, alarmType!, level, isActive, msg, receivedAtUtc, cancellationToken);
                }
            }
        }

        public Task<IReadOnlyList<AlarmStateRecord>> QueryActiveAsync(string deviceId, CancellationToken cancellationToken = default)
            => _repo.GetActiveAlarmsAsync(deviceId, cancellationToken);

        public async Task<bool> AcknowledgeAsync(string alarmId, string? operatorName, DateTimeOffset atUtc, CancellationToken cancellationToken = default)
        {
            var current = await _repo.GetAlarmAsync(alarmId, cancellationToken);
            if (current == null)
            {
                return false;
            }

            if (current.State == AlarmLifecycleState.Disposed)
            {
                return false;
            }

            var from = current.State;
            current.State = AlarmLifecycleState.Acknowledged;
            current.AcknowledgedUtc = atUtc;
            current.AcknowledgedBy = operatorName;
            current.LastUpdatedUtc = atUtc;

            await _repo.UpsertStateAsync(current, cancellationToken);
            await _repo.AppendHistoryAsync(new AlarmHistoryRecord
            {
                AlarmId = current.AlarmId,
                DeviceId = current.DeviceId,
                AlarmType = current.AlarmType,
                Level = current.Level,
                FromState = from,
                ToState = current.State,
                OccurredUtc = atUtc,
                Message = "acknowledged",
                Operator = operatorName
            }, cancellationToken);

            _ = _dataStore.AppendEventAsync("alarm_acknowledged", $"alarmId={alarmId}", atUtc, metadata: new IngestionMetadata { DeviceId = current.DeviceId }, cancellationToken);
            return true;
        }

        public async Task<bool> DisposeAsync(string alarmId, string? operatorName, string? note, DateTimeOffset atUtc, CancellationToken cancellationToken = default)
        {
            var current = await _repo.GetAlarmAsync(alarmId, cancellationToken);
            if (current == null)
            {
                return false;
            }

            var from = current.State;
            current.State = AlarmLifecycleState.Disposed;
            current.DisposedUtc = atUtc;
            current.DisposedBy = operatorName;
            current.LastUpdatedUtc = atUtc;
            current.LastMessage = note ?? current.LastMessage;

            await _repo.UpsertStateAsync(current, cancellationToken);
            await _repo.AppendHistoryAsync(new AlarmHistoryRecord
            {
                AlarmId = current.AlarmId,
                DeviceId = current.DeviceId,
                AlarmType = current.AlarmType,
                Level = current.Level,
                FromState = from,
                ToState = current.State,
                OccurredUtc = atUtc,
                Message = note ?? "disposed",
                Operator = operatorName
            }, cancellationToken);

            _ = _dataStore.AppendEventAsync("alarm_disposed", $"alarmId={alarmId}, note={note}", atUtc, metadata: new IngestionMetadata { DeviceId = current.DeviceId }, cancellationToken);
            return true;
        }

        private async Task UpdateAlarmAsync(string deviceId, string alarmType, AlarmLevel level, bool shouldBeActive, string message, DateTimeOffset atUtc, CancellationToken cancellationToken)
        {
            var alarmId = ComputeAlarmId(deviceId, alarmType);
            var cached = _cache.GetOrAdd(alarmId, _ => new AlarmStateRecord
            {
                AlarmId = alarmId,
                DeviceId = deviceId,
                AlarmType = alarmType,
                Level = level,
                State = AlarmLifecycleState.Unknown,
                FirstTriggeredUtc = atUtc,
                LastUpdatedUtc = atUtc,
                LastMessage = message
            });

            // 已处置的告警不再自动复活；需要新 alarmType 或人工处理（简化策略）
            if (cached.State == AlarmLifecycleState.Disposed)
            {
                return;
            }

            if (shouldBeActive)
            {
                if (cached.State == AlarmLifecycleState.Active || cached.State == AlarmLifecycleState.Acknowledged)
                {
                    cached.LastUpdatedUtc = atUtc;
                    cached.Level = level;
                    cached.LastMessage = message;
                    await _repo.UpsertStateAsync(cached, cancellationToken);
                    return;
                }

                var from = cached.State;
                cached.State = AlarmLifecycleState.Active;
                cached.Level = level;
                cached.FirstTriggeredUtc = cached.FirstTriggeredUtc == default ? atUtc : cached.FirstTriggeredUtc;
                cached.LastUpdatedUtc = atUtc;
                cached.ClearedUtc = null;
                cached.LastMessage = message;

                await _repo.UpsertStateAsync(cached, cancellationToken);
                await _repo.AppendHistoryAsync(new AlarmHistoryRecord
                {
                    AlarmId = alarmId,
                    DeviceId = deviceId,
                    AlarmType = alarmType,
                    Level = level,
                    FromState = from,
                    ToState = cached.State,
                    OccurredUtc = atUtc,
                    Message = message
                }, cancellationToken);

                _logger.LogWarning("Alarm triggered: {AlarmType} {Message}", alarmType, message);
                _ = _dataStore.AppendEventAsync("alarm_triggered", $"alarmId={alarmId}, type={alarmType}, level={level}, {message}", atUtc, metadata: new IngestionMetadata { DeviceId = deviceId }, cancellationToken);
                return;
            }

            // should be inactive
            if (cached.State == AlarmLifecycleState.Active || cached.State == AlarmLifecycleState.Acknowledged)
            {
                var from = cached.State;
                cached.State = AlarmLifecycleState.Cleared;
                cached.ClearedUtc = atUtc;
                cached.LastUpdatedUtc = atUtc;
                cached.LastMessage = message;

                await _repo.UpsertStateAsync(cached, cancellationToken);
                await _repo.AppendHistoryAsync(new AlarmHistoryRecord
                {
                    AlarmId = alarmId,
                    DeviceId = deviceId,
                    AlarmType = alarmType,
                    Level = level,
                    FromState = from,
                    ToState = cached.State,
                    OccurredUtc = atUtc,
                    Message = message
                }, cancellationToken);

                _logger.LogInformation("Alarm cleared: {AlarmType} {Message}", alarmType, message);
                _ = _dataStore.AppendEventAsync("alarm_cleared", $"alarmId={alarmId}, type={alarmType}, {message}", atUtc, metadata: new IngestionMetadata { DeviceId = deviceId }, cancellationToken);
            }
        }

        private static string ComputeAlarmId(string deviceId, string alarmType)
        {
            var input = $"{deviceId}|{alarmType}";
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
            return Convert.ToHexString(bytes).ToLowerInvariant()[..16];
        }

        private bool EvaluateSustainedActivation(string deviceId, string alarmType, bool isAboveThreshold, DateTimeOffset atUtc, int sustainSeconds)
        {
            var key = $"{deviceId}|{alarmType}";
            if (!isAboveThreshold)
            {
                _ruleOverThresholdSince.TryRemove(key, out _);
                return false;
            }

            if (sustainSeconds <= 0)
            {
                return true;
            }

            var since = _ruleOverThresholdSince.GetOrAdd(key, atUtc);
            return (atUtc - since).TotalSeconds >= sustainSeconds;
        }

        private bool EvaluateDynamicRuleMatched(DeviceData data, AlarmRuleDefinition rule, string deviceId, string alarmType)
        {
            var ruleType = string.IsNullOrWhiteSpace(rule.RuleType) ? "Threshold" : rule.RuleType.Trim();

            if (string.Equals(ruleType, "Jump", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryGetRuleValue(data, rule.Source, rule.Parameter, out var currentValue))
                {
                    return false;
                }

                var key = $"{deviceId}|{alarmType}|jump";
                var hasPrev = _ruleLastValue.TryGetValue(key, out var prev);
                _ruleLastValue[key] = currentValue;
                if (!hasPrev)
                {
                    return false;
                }

                var delta = Math.Abs(currentValue - prev);
                return IsRuleConditionMatched(delta, rule.Comparator, rule.Threshold);
            }

            if (string.Equals(ruleType, "Composite", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryGetRuleValue(data, rule.Source, rule.Parameter, out var firstValue))
                {
                    return false;
                }

                if (!TryGetRuleValue(data, rule.SecondarySource, rule.SecondaryParameter, out var secondValue))
                {
                    return false;
                }

                var firstMatched = IsRuleConditionMatched(firstValue, rule.Comparator, rule.Threshold);
                var secondMatched = IsRuleConditionMatched(
                    secondValue,
                    string.IsNullOrWhiteSpace(rule.SecondaryComparator) ? ">" : rule.SecondaryComparator!,
                    rule.SecondaryThreshold ?? 0);

                var logic = string.IsNullOrWhiteSpace(rule.CombineLogic) ? "AND" : rule.CombineLogic.Trim();
                return string.Equals(logic, "OR", StringComparison.OrdinalIgnoreCase)
                    ? (firstMatched || secondMatched)
                    : (firstMatched && secondMatched);
            }

            if (string.Equals(ruleType, "Expression", StringComparison.OrdinalIgnoreCase))
            {
                return EvaluateExpressionRule(data, rule.RuleExpressionJson);
            }

            // Threshold (默认)
            if (!TryGetRuleValue(data, rule.Source, rule.Parameter, out var value))
            {
                return false;
            }

            return IsRuleConditionMatched(value, rule.Comparator, rule.Threshold);
        }

        private static bool TryGetRuleValue(DeviceData data, string? source, string? parameter, out double value)
        {
            value = 0;
            if (string.Equals(source, "Weight", StringComparison.OrdinalIgnoreCase))
            {
                value = data.Weight;
                return true;
            }

            if (string.Equals(source, "WindSpeed", StringComparison.OrdinalIgnoreCase))
            {
                value = data.WindSpeed;
                return true;
            }

            if (string.Equals(source, "Parameter", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(parameter) || data.Parameters is not { Length: > 0 })
                {
                    return false;
                }

                foreach (var p in data.Parameters)
                {
                    if (string.Equals(p.Parameter.ToString(), parameter, StringComparison.OrdinalIgnoreCase))
                    {
                        value = p.Value;
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsRuleConditionMatched(double value, string comparator, double threshold)
        {
            return comparator switch
            {
                ">" => value > threshold,
                ">=" => value >= threshold,
                "<" => value < threshold,
                "<=" => value <= threshold,
                _ => value > threshold
            };
        }

        private static bool EvaluateExpressionRule(DeviceData data, string? expressionJson)
        {
            if (string.IsNullOrWhiteSpace(expressionJson))
            {
                return false;
            }

            try
            {
                using var doc = JsonDocument.Parse(expressionJson);
                return EvaluateExpressionNode(data, doc.RootElement, out var hasAny) && hasAny;
            }
            catch
            {
                return false;
            }
        }

        private static bool EvaluateExpressionNode(DeviceData data, JsonElement node, out bool hasAny)
        {
            hasAny = false;
            if (node.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            // 叶子节点：{source, parameter, comparator, threshold}
            if (node.TryGetProperty("source", out var sourceEl))
            {
                var source = sourceEl.GetString();
                var parameter = node.TryGetProperty("parameter", out var p) ? p.GetString() : null;
                var comparator = node.TryGetProperty("comparator", out var c) && c.ValueKind == JsonValueKind.String ? (c.GetString() ?? ">") : ">";
                var threshold = node.TryGetProperty("threshold", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetDouble() : 0d;
                if (!TryGetRuleValue(data, source, parameter, out var currentValue))
                {
                    return false;
                }

                hasAny = true;
                return IsRuleConditionMatched(currentValue, comparator, threshold);
            }

            // 组节点：{logic, conditions:[...]}，conditions 内可继续嵌套组或叶子
            if (!node.TryGetProperty("conditions", out var conditionsEl) || conditionsEl.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var logic = node.TryGetProperty("logic", out var logicEl) && logicEl.ValueKind == JsonValueKind.String
                ? (logicEl.GetString() ?? "AND")
                : "AND";
            var isOr = string.Equals(logic, "OR", StringComparison.OrdinalIgnoreCase);
            var result = isOr ? false : true;
            var localAny = false;

            foreach (var child in conditionsEl.EnumerateArray())
            {
                var childMatched = EvaluateExpressionNode(data, child, out var childAny);
                if (!childAny)
                {
                    continue;
                }

                localAny = true;
                result = isOr ? (result || childMatched) : (result && childMatched);
            }

            hasAny = localAny;
            return localAny && result;
        }

        private static AlarmLevel ParseAlarmLevel(string? level)
        {
            return Enum.TryParse<AlarmLevel>(level, true, out var parsed)
                ? parsed
                : AlarmLevel.Warning;
        }

        private async Task<AlarmRuleDefinition[]> GetEffectiveRulesAsync(CancellationToken cancellationToken)
        {
            if (!_options.PreferDatabaseRules || !_databaseOptions.Enabled || string.IsNullOrWhiteSpace(_databaseOptions.ConnectionString))
            {
                return _options.Rules;
            }

            var refreshSeconds = Math.Max(_options.DatabaseRulesRefreshSeconds, 1);
            var now = DateTimeOffset.UtcNow;
            if ((now - _dbRulesLoadedAtUtc).TotalSeconds < refreshSeconds)
            {
                return _dbRules.Length > 0 ? _dbRules : _options.Rules;
            }

            await _dbRuleRefreshGate.WaitAsync(cancellationToken);
            try
            {
                now = DateTimeOffset.UtcNow;
                if ((now - _dbRulesLoadedAtUtc).TotalSeconds < refreshSeconds)
                {
                    return _dbRules.Length > 0 ? _dbRules : _options.Rules;
                }

                var rulesFromDb = await LoadRulesFromDatabaseAsync(cancellationToken);
                _dbRules = rulesFromDb;
                _dbRulesLoadedAtUtc = now;
                if (_dbRules.Length > 0)
                {
                    return _dbRules;
                }

                return _options.Rules;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Load rules from database failed, fallback to appsettings rules.");
                _dbRulesLoadedAtUtc = DateTimeOffset.UtcNow;
                return _dbRules.Length > 0 ? _dbRules : _options.Rules;
            }
            finally
            {
                _dbRuleRefreshGate.Release();
            }
        }

        private async Task<AlarmRuleDefinition[]> LoadRulesFromDatabaseAsync(CancellationToken cancellationToken)
        {
            var list = new List<AlarmRuleDefinition>();
            await using var db = new SqliteConnection(_databaseOptions.ConnectionString);
            await db.OpenAsync(cancellationToken);
            await EnsureRuleConfigSchemaAsync(db, cancellationToken);
            await using var cmd = db.CreateCommand();
            cmd.CommandText = @"SELECT RuleId, AlarmType, Source, Parameter, Comparator, Threshold, SustainSeconds, Level, Enabled,
RuleType, SecondarySource, SecondaryParameter, SecondaryComparator, SecondaryThreshold, CombineLogic, RuleExpressionJson
FROM AlarmRuleConfig
WHERE Enabled = 1
ORDER BY RuleId ASC;";
            await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await r.ReadAsync(cancellationToken))
            {
                list.Add(new AlarmRuleDefinition
                {
                    RuleId = r.GetString(0),
                    AlarmType = r.IsDBNull(1) ? null : r.GetString(1),
                    Source = r.IsDBNull(2) ? "Parameter" : r.GetString(2),
                    Parameter = r.IsDBNull(3) ? null : r.GetString(3),
                    Comparator = r.IsDBNull(4) ? ">" : r.GetString(4),
                    Threshold = r.GetDouble(5),
                    SustainSeconds = r.GetInt32(6),
                    Level = r.IsDBNull(7) ? "Warning" : r.GetString(7),
                    Enabled = r.GetInt32(8) == 1,
                    RuleType = r.IsDBNull(9) ? "Threshold" : r.GetString(9),
                    SecondarySource = r.IsDBNull(10) ? null : r.GetString(10),
                    SecondaryParameter = r.IsDBNull(11) ? null : r.GetString(11),
                    SecondaryComparator = r.IsDBNull(12) ? null : r.GetString(12),
                    SecondaryThreshold = r.IsDBNull(13) ? null : r.GetDouble(13),
                    CombineLogic = r.IsDBNull(14) ? null : r.GetString(14),
                    RuleExpressionJson = r.IsDBNull(15) ? null : r.GetString(15)
                });
            }

            return list.ToArray();
        }

        private static async Task EnsureRuleConfigSchemaAsync(SqliteConnection db, CancellationToken ct)
        {
            await using (var create = db.CreateCommand())
            {
                create.CommandText = @"
CREATE TABLE IF NOT EXISTS AlarmRuleConfig
(
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    RuleId TEXT NOT NULL UNIQUE,
    AlarmType TEXT NULL,
    Source TEXT NOT NULL,
    Parameter TEXT NULL,
    Comparator TEXT NOT NULL,
    Threshold REAL NOT NULL,
    SustainSeconds INTEGER NOT NULL,
    Level TEXT NOT NULL,
    Enabled INTEGER NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    RuleType TEXT NOT NULL DEFAULT 'Threshold',
    SecondarySource TEXT NULL,
    SecondaryParameter TEXT NULL,
    SecondaryComparator TEXT NULL,
    SecondaryThreshold REAL NULL,
    CombineLogic TEXT NULL,
    RuleExpressionJson TEXT NULL
);";
                await create.ExecuteNonQueryAsync(ct);
            }

            await EnsureColumnExistsAsync(db, "AlarmRuleConfig", "RuleType", "TEXT NOT NULL DEFAULT 'Threshold'", ct);
            await EnsureColumnExistsAsync(db, "AlarmRuleConfig", "SecondarySource", "TEXT NULL", ct);
            await EnsureColumnExistsAsync(db, "AlarmRuleConfig", "SecondaryParameter", "TEXT NULL", ct);
            await EnsureColumnExistsAsync(db, "AlarmRuleConfig", "SecondaryComparator", "TEXT NULL", ct);
            await EnsureColumnExistsAsync(db, "AlarmRuleConfig", "SecondaryThreshold", "REAL NULL", ct);
            await EnsureColumnExistsAsync(db, "AlarmRuleConfig", "CombineLogic", "TEXT NULL", ct);
            await EnsureColumnExistsAsync(db, "AlarmRuleConfig", "RuleExpressionJson", "TEXT NULL", ct);
        }

        private static async Task EnsureColumnExistsAsync(SqliteConnection db, string table, string column, string definition, CancellationToken ct)
        {
            await using var check = db.CreateCommand();
            check.CommandText = $"PRAGMA table_info({table});";
            await using var r = await check.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            await using var alter = db.CreateCommand();
            alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
            await alter.ExecuteNonQueryAsync(ct);
        }
    }
}

