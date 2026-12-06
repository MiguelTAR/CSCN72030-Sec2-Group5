using System.Globalization;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using Roundtable_Hold_SCADA_HMI.Source.Messages;
using Roundtable_Hold_SCADA_HMI.Source.Models;

namespace Roundtable_Hold_SCADA_HMI.Source.Persistence
{
    public sealed class SQLiteEventRepository : IAsyncDisposable
    {
        private const int MaximumShutdownWaitSeconds = 10;

        private readonly string _connectionString;
        private readonly Channel<PersistedEvent> _events;
        private readonly SemaphoreSlim _connectionLock = new(1, 1);
        private readonly CancellationTokenSource _shutdown = new();
        private readonly Task _writerTask;
        private SqliteConnection? _connection;
        private bool _schemaCreated;
        private int _isOnline;
        private string? _lastError;
        private long _pendingEventCount;

        public SQLiteEventRepository(string databaseFilePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(databaseFilePath);

            DatabaseFilePath = Path.GetFullPath(databaseFilePath);
            _connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = DatabaseFilePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = true
            }.ToString();

            _events = Channel.CreateUnbounded<PersistedEvent>(
                new UnboundedChannelOptions
                {
                    SingleReader = true,
                    SingleWriter = false
                });
            _writerTask = Task.Run(ProcessEventsAsync);
        }

        public string DatabaseFilePath { get; }

        public bool IsOnline =>
            Volatile.Read(ref _isOnline) == 1;

        public string? LastError =>
            Volatile.Read(ref _lastError);

        public long PendingEventCount =>
            Interlocked.Read(ref _pendingEventCount);

        public bool QueueTelemetry(DeviceTelemetry telemetry)
        {
            ArgumentNullException.ThrowIfNull(telemetry);
            return QueueEvent(new PersistedEvent(
                PersistedEventType.Telemetry,
                telemetry.Timestamp,
                telemetry.DeviceId ?? string.Empty,
                telemetry.DeviceName ?? string.Empty,
                telemetry.Status.ToString(),
                telemetry.Summary ?? string.Empty));
        }

        public bool QueueAlarm(AlarmRaisedMessage alarm)
        {
            ArgumentNullException.ThrowIfNull(alarm);
            return QueueEvent(new PersistedEvent(
                PersistedEventType.Alarm,
                alarm.Timestamp,
                alarm.DeviceId ?? string.Empty,
                alarm.DeviceName ?? string.Empty,
                alarm.Severity ?? string.Empty,
                alarm.Description ?? string.Empty));
        }

        public bool QueueAlarmCleared(AlarmClearedMessage alarm)
        {
            ArgumentNullException.ThrowIfNull(alarm);
            return QueueEvent(new PersistedEvent(
                PersistedEventType.Alarm,
                alarm.Timestamp,
                alarm.DeviceId ?? string.Empty,
                alarm.DeviceName ?? string.Empty,
                "Cleared",
                string.IsNullOrWhiteSpace(alarm.AlarmName)
                    ? alarm.Description ?? string.Empty
                    : $"{alarm.AlarmName}: {alarm.Description}"));
        }

        public bool QueueCommand(DeviceCommandMessage command)
        {
            ArgumentNullException.ThrowIfNull(command);
            string result = string.IsNullOrWhiteSpace(command.Parameter)
                ? "Command issued"
                : $"Parameter: {command.Parameter}";

            return QueueEvent(new PersistedEvent(
                PersistedEventType.Command,
                command.Timestamp,
                command.TargetDeviceId ?? string.Empty,
                command.CommandName ?? string.Empty,
                "Issued",
                result));
        }

        public bool QueueCommandResult(CommandResultMessage result)
        {
            ArgumentNullException.ThrowIfNull(result);
            return QueueEvent(new PersistedEvent(
                PersistedEventType.Command,
                result.Timestamp,
                result.DeviceId ?? string.Empty,
                string.IsNullOrWhiteSpace(result.CommandName)
                    ? "Command result"
                    : result.CommandName,
                result.Success ? "Succeeded" : "Failed",
                result.ResultMessage ?? string.Empty));
        }

        public async Task<IReadOnlyList<EventHistoryRecord>> GetEventsAsync(
            EventHistoryFilter filter,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(filter);
            if (filter.Limit is < 1 or > 1000000)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(filter),
                    "The event query limit must be between 1 and 1,000,000.");
            }

            if (filter.EventType is not ("All" or "Telemetry" or "Alarm" or "Command"))
            {
                throw new ArgumentException(
                    "The event type filter must be All, Telemetry, Alarm, or Command.",
                    nameof(filter));
            }

            await _connectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                SqliteConnection connection =
                    await GetReadyConnectionAsync(cancellationToken).ConfigureAwait(false);
                using SqliteCommand command = connection.CreateCommand();

                List<string> selections = new();
                if (filter.EventType is "All" or "Telemetry")
                {
                    selections.Add(BuildSelect(
                        "TelemetryEvents",
                        "'Telemetry'",
                        "Status",
                        "Summary",
                        filter));
                }

                if (filter.EventType is "All" or "Alarm")
                {
                    selections.Add(BuildSelect(
                        "AlarmEvents",
                        "'Alarm'",
                        "Severity",
                        "Message",
                        filter));
                }

                if (filter.EventType is "All" or "Command")
                {
                    selections.Add(BuildSelect(
                        "CommandEvents",
                        "'Command'",
                        "CASE WHEN Result LIKE 'Succeeded:%' THEN 'Succeeded' " +
                            "WHEN Result LIKE 'Failed:%' THEN 'Failed' ELSE 'Issued' END",
                        "CommandName || ': ' || Result",
                        filter));
                }

                command.CommandText = string.Join(
                    " UNION ALL ",
                    selections) +
                    " ORDER BY Timestamp DESC LIMIT @limit;";
                AddFilterParameters(command, filter);
                command.Parameters.AddWithValue("@limit", filter.Limit);

                List<EventHistoryRecord> records = new();
                using SqliteDataReader reader =
                    await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    records.Add(new EventHistoryRecord(
                        DateTime.Parse(
                            reader.GetString(0),
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.RoundtripKind).ToLocalTime(),
                        reader.GetString(1),
                        reader.GetString(2),
                        reader.GetString(3),
                        reader.GetString(4)));
                }

                SetOnline();
                return records;
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                await SetUnavailableAsync(exception).ConfigureAwait(false);
                throw;
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        public async Task<DatabaseStatistics> GetStatisticsAsync(
            CancellationToken cancellationToken = default)
        {
            await _connectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                SqliteConnection connection =
                    await GetReadyConnectionAsync(cancellationToken).ConfigureAwait(false);
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText =
                    "SELECT " +
                    "(SELECT COUNT(*) FROM TelemetryEvents), " +
                    "(SELECT COUNT(*) FROM AlarmEvents), " +
                    "(SELECT COUNT(*) FROM CommandEvents);";

                using SqliteDataReader reader =
                    await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    throw new InvalidOperationException(
                        "SQLite did not return event record counts.");
                }

                long telemetryCount = reader.GetInt64(0);
                long alarmCount = reader.GetInt64(1);
                long commandCount = reader.GetInt64(2);
                SetOnline();

                FileInfo file = new(DatabaseFilePath);
                return new DatabaseStatistics(
                    DatabaseFilePath,
                    file.Exists ? file.Length : 0,
                    telemetryCount,
                    alarmCount,
                    commandCount);
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                await SetUnavailableAsync(exception).ConfigureAwait(false);
                throw;
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            _events.Writer.TryComplete();
            Task shutdownWait = Task.Delay(
                TimeSpan.FromSeconds(MaximumShutdownWaitSeconds));
            if (await Task.WhenAny(_writerTask, shutdownWait).ConfigureAwait(false) != _writerTask)
            {
                Volatile.Write(
                    ref _lastError,
                    $"Shutdown stopped with {PendingEventCount} queued event(s) not yet persisted.");
                _shutdown.Cancel();
            }

            try
            {
                await _writerTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            await _connectionLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_connection is not null)
                {
                    await _connection.DisposeAsync().ConfigureAwait(false);
                    _connection = null;
                }
            }
            finally
            {
                _connectionLock.Release();
                _connectionLock.Dispose();
                _shutdown.Dispose();
            }
        }

        private bool QueueEvent(PersistedEvent persistedEvent)
        {
            Interlocked.Increment(ref _pendingEventCount);
            if (_events.Writer.TryWrite(persistedEvent))
            {
                return true;
            }

            Interlocked.Decrement(ref _pendingEventCount);
            return false;
        }

        private async Task ProcessEventsAsync()
        {
            while (!_shutdown.IsCancellationRequested)
            {
                try
                {
                    await _connectionLock.WaitAsync(_shutdown.Token).ConfigureAwait(false);
                    try
                    {
                        await GetReadyConnectionAsync(_shutdown.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        _connectionLock.Release();
                    }

                    break;
                }
                catch (Exception exception) when (
                    IsStorageFailure(exception) &&
                    !_shutdown.IsCancellationRequested)
                {
                    await _connectionLock.WaitAsync(_shutdown.Token).ConfigureAwait(false);
                    try
                    {
                        await SetUnavailableAsync(exception).ConfigureAwait(false);
                    }
                    finally
                    {
                        _connectionLock.Release();
                    }

                    await Task.Delay(TimeSpan.FromSeconds(2), _shutdown.Token)
                        .ConfigureAwait(false);
                }
            }

            try
            {
                await foreach (PersistedEvent persistedEvent in
                    _events.Reader.ReadAllAsync(_shutdown.Token).ConfigureAwait(false))
                {
                    bool persisted = false;
                    while (!persisted && !_shutdown.IsCancellationRequested)
                    {
                        try
                        {
                            await _connectionLock.WaitAsync(_shutdown.Token)
                                .ConfigureAwait(false);
                            try
                            {
                                SqliteConnection connection =
                                    await GetReadyConnectionAsync(_shutdown.Token)
                                        .ConfigureAwait(false);
                                await InsertEventAsync(
                                    connection,
                                    persistedEvent,
                                    _shutdown.Token).ConfigureAwait(false);
                                SetOnline();
                            }
                            finally
                            {
                                _connectionLock.Release();
                            }

                            persisted = true;
                            Interlocked.Decrement(ref _pendingEventCount);
                        }
                        catch (Exception exception) when (
                            IsStorageFailure(exception) &&
                            !_shutdown.IsCancellationRequested)
                        {
                            await _connectionLock.WaitAsync(_shutdown.Token)
                                .ConfigureAwait(false);
                            try
                            {
                                await SetUnavailableAsync(exception).ConfigureAwait(false);
                            }
                            finally
                            {
                                _connectionLock.Release();
                            }

                            await Task.Delay(TimeSpan.FromSeconds(2), _shutdown.Token)
                                .ConfigureAwait(false);
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
            {
            }
        }

        private async Task<SqliteConnection> GetReadyConnectionAsync(
            CancellationToken cancellationToken)
        {
            if (_connection is { State: System.Data.ConnectionState.Open } &&
                _schemaCreated)
            {
                return _connection;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(DatabaseFilePath)!);
            if (_connection is not null)
            {
                await _connection.DisposeAsync().ConfigureAwait(false);
                _connection = null;
            }

            SqliteConnection connection = new(_connectionString);
            try
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                using (SqliteCommand pragma = connection.CreateCommand())
                {
                    pragma.CommandText = "PRAGMA journal_mode=WAL;";
                    await pragma.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                    pragma.CommandText = "PRAGMA busy_timeout=5000;";
                    await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                using (SqliteCommand schema = connection.CreateCommand())
                {
                    schema.CommandText = """
                        CREATE TABLE IF NOT EXISTS TelemetryEvents (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Timestamp TEXT NOT NULL,
                            DeviceId TEXT NOT NULL,
                            DeviceName TEXT NOT NULL,
                            Status TEXT NOT NULL,
                            Summary TEXT NOT NULL
                        );
                        CREATE INDEX IF NOT EXISTS IX_TelemetryEvents_Timestamp
                            ON TelemetryEvents (Timestamp DESC);
                        CREATE INDEX IF NOT EXISTS IX_TelemetryEvents_Device_Timestamp
                            ON TelemetryEvents (DeviceId, Timestamp DESC);

                        CREATE TABLE IF NOT EXISTS AlarmEvents (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Timestamp TEXT NOT NULL,
                            DeviceId TEXT NOT NULL,
                            Severity TEXT NOT NULL,
                            Message TEXT NOT NULL
                        );
                        CREATE INDEX IF NOT EXISTS IX_AlarmEvents_Timestamp
                            ON AlarmEvents (Timestamp DESC);
                        CREATE INDEX IF NOT EXISTS IX_AlarmEvents_Device_Timestamp
                            ON AlarmEvents (DeviceId, Timestamp DESC);

                        CREATE TABLE IF NOT EXISTS CommandEvents (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Timestamp TEXT NOT NULL,
                            DeviceId TEXT NOT NULL,
                            CommandName TEXT NOT NULL,
                            Result TEXT NOT NULL
                        );
                        CREATE INDEX IF NOT EXISTS IX_CommandEvents_Timestamp
                            ON CommandEvents (Timestamp DESC);
                        CREATE INDEX IF NOT EXISTS IX_CommandEvents_Device_Timestamp
                            ON CommandEvents (DeviceId, Timestamp DESC);
                        """;
                    await schema.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                _connection = connection;
                _schemaCreated = true;
                SetOnline();
                return connection;
            }
            catch
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        private static async Task InsertEventAsync(
            SqliteConnection connection,
            PersistedEvent persistedEvent,
            CancellationToken cancellationToken)
        {
            using SqliteCommand command = connection.CreateCommand();
            command.Parameters.AddWithValue(
                "@timestamp",
                persistedEvent.Timestamp.ToUniversalTime().ToString(
                    "O",
                    CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@deviceId", persistedEvent.DeviceId);

            command.CommandText = persistedEvent.Type switch
            {
                PersistedEventType.Telemetry =>
                    "INSERT INTO TelemetryEvents " +
                    "(Timestamp, DeviceId, DeviceName, Status, Summary) " +
                    "VALUES (@timestamp, @deviceId, @deviceName, @status, @message);",
                PersistedEventType.Alarm =>
                    "INSERT INTO AlarmEvents " +
                    "(Timestamp, DeviceId, Severity, Message) " +
                    "VALUES (@timestamp, @deviceId, @status, @message);",
                PersistedEventType.Command =>
                    "INSERT INTO CommandEvents " +
                    "(Timestamp, DeviceId, CommandName, Result) " +
                    "VALUES (@timestamp, @deviceId, @deviceName, @message);",
                _ => throw new ArgumentOutOfRangeException(nameof(persistedEvent))
            };

            if (persistedEvent.Type != PersistedEventType.Alarm)
            {
                command.Parameters.AddWithValue("@deviceName", persistedEvent.DeviceName);
            }

            command.Parameters.AddWithValue("@status", persistedEvent.Status);
            string message = persistedEvent.Type == PersistedEventType.Command
                ? $"{persistedEvent.Status}: {persistedEvent.Message}"
                : persistedEvent.Message;
            command.Parameters.AddWithValue("@message", message);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        private static string BuildSelect(
            string table,
            string eventType,
            string statusColumn,
            string messageColumn,
            EventHistoryFilter filter)
        {
            List<string> conditions = new();
            if (filter.FromInclusive is DateTime from)
            {
                conditions.Add("Timestamp >= @from");
            }

            if (filter.ToExclusive is DateTime to)
            {
                conditions.Add("Timestamp < @to");
            }

            if (!string.IsNullOrWhiteSpace(filter.DeviceId))
            {
                conditions.Add("DeviceId = @deviceId");
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                conditions.Add(
                    $"(DeviceId LIKE @search OR {messageColumn} LIKE @search OR {statusColumn} LIKE @search)");
            }

            string where = conditions.Count > 0
                ? $" WHERE {string.Join(" AND ", conditions)}"
                : string.Empty;
            return
                $"SELECT Timestamp, DeviceId, {eventType} AS Type, " +
                $"{statusColumn} AS Status, {messageColumn} AS Message " +
                $"FROM {table}{where}";
        }

        private static void AddFilterParameters(
            SqliteCommand command,
            EventHistoryFilter filter)
        {
            if (filter.FromInclusive is DateTime from)
            {
                command.Parameters.AddWithValue(
                    "@from",
                    from.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            }

            if (filter.ToExclusive is DateTime to)
            {
                command.Parameters.AddWithValue(
                    "@to",
                    to.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            }

            if (!string.IsNullOrWhiteSpace(filter.DeviceId))
            {
                command.Parameters.AddWithValue("@deviceId", filter.DeviceId);
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                command.Parameters.AddWithValue("@search", $"%{filter.SearchText}%");
            }
        }

        private async Task SetUnavailableAsync(Exception exception)
        {
            Volatile.Write(ref _isOnline, 0);
            Volatile.Write(ref _lastError, exception.Message);
            _schemaCreated = false;

            if (_connection is not null)
            {
                await _connection.DisposeAsync().ConfigureAwait(false);
                _connection = null;
            }
        }

        private void SetOnline()
        {
            Volatile.Write(ref _lastError, null);
            Volatile.Write(ref _isOnline, 1);
        }

        private static bool IsStorageFailure(Exception exception) =>
            exception is SqliteException or IOException or UnauthorizedAccessException or
                System.Security.SecurityException;

        private enum PersistedEventType
        {
            Telemetry,
            Alarm,
            Command
        }

        private sealed record PersistedEvent(
            PersistedEventType Type,
            DateTime Timestamp,
            string DeviceId,
            string DeviceName,
            string Status,
            string Message);
    }
}
