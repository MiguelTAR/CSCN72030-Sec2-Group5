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
        private const int CurrentSchemaVersion = 2;
        private static readonly TimeSpan MaintenanceRetryInterval =
            TimeSpan.FromHours(1);

        private readonly string _connectionString;
        private readonly SQLiteEventRepositoryOptions? _options;
        private readonly string? _backupDirectory;
        private readonly Channel<PersistedEvent> _events;
        private readonly SemaphoreSlim _connectionLock = new(1, 1);
        private readonly CancellationTokenSource _shutdown = new();
        private readonly Task _writerTask;
        private SqliteConnection? _connection;
        private bool _schemaCreated;
        private int _isOnline;
        private string? _lastError;
        private string? _lastMaintenanceError;
        private DateTime _nextMaintenanceUtc = DateTime.MinValue;
        private long _lastBackupUtcTicks;
        private long _pendingEventCount;

        public SQLiteEventRepository(
            string databaseFilePath,
            SQLiteEventRepositoryOptions? options = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(databaseFilePath);
            options?.Validate();

            DatabaseFilePath = Path.GetFullPath(databaseFilePath);
            _options = options;
            _backupDirectory = options?.BackupDirectory is string backupDirectory
                ? Path.GetFullPath(backupDirectory)
                : null;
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

        public string? LastMaintenanceError =>
            Volatile.Read(ref _lastMaintenanceError);

        public DateTime? LastBackupUtc
        {
            get
            {
                long ticks = Interlocked.Read(ref _lastBackupUtcTicks);
                return ticks == 0
                    ? null
                    : new DateTime(ticks, DateTimeKind.Utc);
            }
        }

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
                alarm.Description ?? string.Empty,
                alarm.AlarmId ?? string.Empty,
                "Raised"));
        }

        public bool QueueAlarmCleared(AlarmClearedMessage alarm)
        {
            ArgumentNullException.ThrowIfNull(alarm);
            return QueueEvent(new PersistedEvent(
                PersistedEventType.Alarm,
                alarm.Timestamp,
                alarm.DeviceId,
                alarm.DeviceName,
                "Cleared",
                $"{alarm.AlarmName}: {alarm.Description}",
                alarm.AlarmId,
                "Resolved"));
        }

        public bool QueueAlarmAcknowledged(AlarmAcknowledgedMessage alarm)
        {
            ArgumentNullException.ThrowIfNull(alarm);
            return QueueEvent(new PersistedEvent(
                PersistedEventType.AlarmAcknowledged,
                alarm.Timestamp,
                alarm.DeviceId,
                string.Empty,
                "Acknowledged",
                "Alarm acknowledged by operator.",
                alarm.AlarmId,
                "Acknowledged"));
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
                        "CASE EventKind " +
                            "WHEN 'Raised' THEN Severity " +
                            "WHEN 'Acknowledged' THEN 'Acknowledged' " +
                            "WHEN 'Resolved' THEN 'Cleared' " +
                            "ELSE Severity END",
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

        public async Task<IReadOnlyList<ActiveAlarmRecord>> GetActiveAlarmsAsync(
            CancellationToken cancellationToken = default)
        {
            await _connectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                SqliteConnection connection =
                    await GetReadyConnectionAsync(cancellationToken).ConfigureAwait(false);
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = """
                    SELECT AlarmId, DeviceId, DeviceName, Timestamp, Severity, Message,
                        EventKind = 'Acknowledged'
                    FROM AlarmEvents AS alarm
                    WHERE AlarmId <> ''
                        AND Id = (
                            SELECT MAX(latest.Id)
                            FROM AlarmEvents AS latest
                            WHERE latest.AlarmId = alarm.AlarmId
                        )
                        AND EventKind IN ('Raised', 'Acknowledged')
                    ORDER BY Timestamp DESC;
                    """;

                List<ActiveAlarmRecord> alarms = new();
                using SqliteDataReader reader =
                    await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    alarms.Add(new ActiveAlarmRecord(
                        reader.GetString(0),
                        reader.GetString(1),
                        reader.GetString(2),
                        DateTime.Parse(
                            reader.GetString(3),
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.RoundtripKind).ToLocalTime(),
                        reader.GetString(4),
                        reader.GetString(5),
                        reader.GetBoolean(6)));
                }

                SetOnline();
                return alarms;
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

        internal async Task RunMaintenanceNowAsync(
            CancellationToken cancellationToken = default)
        {
            await _connectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                SqliteConnection connection =
                    await GetReadyConnectionAsync(cancellationToken).ConfigureAwait(false);
                _nextMaintenanceUtc = DateTime.MinValue;
                await RunScheduledMaintenanceAsync(connection, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                _connectionLock.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            _events.Writer.TryComplete();
            if (PendingEventCount == 0)
            {
                _shutdown.Cancel();
            }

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
                await RunScheduledMaintenanceAsync(_connection, cancellationToken)
                    .ConfigureAwait(false);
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

                await ApplySchemaMigrationsAsync(connection, cancellationToken)
                    .ConfigureAwait(false);

                _connection = connection;
                _schemaCreated = true;
                SetOnline();
                await RunScheduledMaintenanceAsync(connection, cancellationToken)
                    .ConfigureAwait(false);
                return connection;
            }
            catch
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        private static async Task ApplySchemaMigrationsAsync(
            SqliteConnection connection,
            CancellationToken cancellationToken)
        {
            using SqliteCommand versionCommand = connection.CreateCommand();
            versionCommand.CommandText = "PRAGMA user_version;";
            long version = Convert.ToInt64(
                await versionCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                CultureInfo.InvariantCulture);

            if (version < 0 || version > CurrentSchemaVersion)
            {
                throw new InvalidDataException(
                    $"Database schema version {version} is not supported by this application.");
            }

            if (version == 0)
            {
                using SqliteTransaction transaction = connection.BeginTransaction();
                using SqliteCommand migration = connection.CreateCommand();
                migration.Transaction = transaction;
                migration.CommandText = """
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
                    PRAGMA user_version = 1;
                    """;
                await migration.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                transaction.Commit();
                version = 1;
            }

            if (version == 1)
            {
                using SqliteTransaction transaction = connection.BeginTransaction();
                using SqliteCommand migration = connection.CreateCommand();
                migration.Transaction = transaction;
                migration.CommandText = """
                    ALTER TABLE AlarmEvents
                        ADD COLUMN DeviceName TEXT NOT NULL DEFAULT '';
                    ALTER TABLE AlarmEvents
                        ADD COLUMN AlarmId TEXT NOT NULL DEFAULT '';
                    ALTER TABLE AlarmEvents
                        ADD COLUMN EventKind TEXT NOT NULL DEFAULT 'Historical';
                    CREATE INDEX IF NOT EXISTS IX_AlarmEvents_AlarmId_Id
                        ON AlarmEvents (AlarmId, Id DESC);
                    PRAGMA user_version = 2;
                    """;
                await migration.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                transaction.Commit();
            }
        }

        private async Task RunScheduledMaintenanceAsync(
            SqliteConnection connection,
            CancellationToken cancellationToken)
        {
            if (_options is null || DateTime.UtcNow < _nextMaintenanceUtc)
            {
                return;
            }

            DateTime now = DateTime.UtcNow;
            _nextMaintenanceUtc = now + _options.MaintenanceInterval;
            try
            {
                if (_backupDirectory is not null)
                {
                    DateTime? latestBackup = GetMostRecentBackupTimestamp();
                    Interlocked.Exchange(
                        ref _lastBackupUtcTicks,
                        latestBackup?.Ticks ?? 0);

                    if (!latestBackup.HasValue ||
                        now - latestBackup.Value >= _options.BackupInterval)
                    {
                        await CreateBackupAsync(connection, now, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                if (_options.EventRetention is TimeSpan eventRetention)
                {
                    await PruneExpiredEventsAsync(
                        connection,
                        now - eventRetention,
                        cancellationToken).ConfigureAwait(false);
                }

                if (_backupDirectory is not null &&
                    _options.BackupRetention is TimeSpan backupRetention)
                {
                    PruneExpiredBackups(now - backupRetention);
                }

                Volatile.Write(ref _lastMaintenanceError, null);
            }
            catch (Exception exception) when (IsMaintenanceFailure(exception))
            {
                Volatile.Write(ref _lastMaintenanceError, exception.Message);
                _nextMaintenanceUtc = DateTime.UtcNow + MaintenanceRetryInterval;
            }
        }

        private DateTime? GetMostRecentBackupTimestamp()
        {
            if (_backupDirectory is null || !Directory.Exists(_backupDirectory))
            {
                return null;
            }

            string pattern = $"{Path.GetFileNameWithoutExtension(DatabaseFilePath)}-*.db";
            DateTime? latest = null;
            foreach (string backupPath in Directory.EnumerateFiles(_backupDirectory, pattern))
            {
                DateTime timestamp = File.GetLastWriteTimeUtc(backupPath);
                if (!latest.HasValue || timestamp > latest.Value)
                {
                    latest = timestamp;
                }
            }

            return latest;
        }

        private async Task CreateBackupAsync(
            SqliteConnection source,
            DateTime backupTimeUtc,
            CancellationToken cancellationToken)
        {
            if (_backupDirectory is null)
            {
                return;
            }

            Directory.CreateDirectory(_backupDirectory);
            string timestamp = backupTimeUtc.ToString(
                "yyyyMMdd-HHmmssfffffff'Z'",
                CultureInfo.InvariantCulture);
            string baseName = Path.GetFileNameWithoutExtension(DatabaseFilePath);
            string backupPath = Path.Combine(
                _backupDirectory,
                $"{baseName}-{timestamp}.db");
            string temporaryPath = $"{backupPath}.partial";
            try
            {
                SqliteConnectionStringBuilder destinationOptions = new()
                {
                    DataSource = temporaryPath,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    Pooling = false
                };
                await using SqliteConnection destination =
                    new(destinationOptions.ToString());
                await destination.OpenAsync(cancellationToken).ConfigureAwait(false);
                source.BackupDatabase(destination);
                await destination.CloseAsync().ConfigureAwait(false);
                File.Move(temporaryPath, backupPath);
                Interlocked.Exchange(ref _lastBackupUtcTicks, backupTimeUtc.Ticks);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }

        private static async Task PruneExpiredEventsAsync(
            SqliteConnection connection,
            DateTime cutoffUtc,
            CancellationToken cancellationToken)
        {
            using SqliteTransaction transaction = connection.BeginTransaction();
            using SqliteCommand command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                DELETE FROM TelemetryEvents WHERE Timestamp < @cutoff;
                DELETE FROM AlarmEvents WHERE Timestamp < @cutoff;
                DELETE FROM CommandEvents WHERE Timestamp < @cutoff;
                """;
            command.Parameters.AddWithValue(
                "@cutoff",
                cutoffUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            transaction.Commit();
        }

        private void PruneExpiredBackups(DateTime cutoffUtc)
        {
            if (_backupDirectory is null || !Directory.Exists(_backupDirectory))
            {
                return;
            }

            string pattern = $"{Path.GetFileNameWithoutExtension(DatabaseFilePath)}-*.db";
            foreach (string backupPath in Directory.EnumerateFiles(_backupDirectory, pattern))
            {
                if (File.GetLastWriteTimeUtc(backupPath) < cutoffUtc)
                {
                    File.Delete(backupPath);
                }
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
                    "(Timestamp, DeviceId, DeviceName, Severity, Message, AlarmId, EventKind) " +
                    "VALUES (@timestamp, @deviceId, @deviceName, @status, @message, " +
                    "@alarmId, @eventKind);",
                PersistedEventType.AlarmAcknowledged =>
                    "INSERT INTO AlarmEvents " +
                    "(Timestamp, DeviceId, DeviceName, Severity, Message, AlarmId, EventKind) " +
                    "SELECT @timestamp, @deviceId, @deviceName, current.Severity, " +
                    "@message, @alarmId, @eventKind " +
                    "FROM AlarmEvents AS current " +
                    "WHERE current.AlarmId = @alarmId " +
                    "AND current.Id = (SELECT MAX(latest.Id) FROM AlarmEvents AS latest " +
                    "WHERE latest.AlarmId = @alarmId) " +
                    "AND current.EventKind = 'Raised';",
                PersistedEventType.Command =>
                    "INSERT INTO CommandEvents " +
                    "(Timestamp, DeviceId, CommandName, Result) " +
                    "VALUES (@timestamp, @deviceId, @deviceName, @message);",
                _ => throw new ArgumentOutOfRangeException(nameof(persistedEvent))
            };

            if (persistedEvent.Type is not (
                PersistedEventType.Alarm or PersistedEventType.AlarmAcknowledged))
            {
                command.Parameters.AddWithValue("@deviceName", persistedEvent.DeviceName);
            }
            else
            {
                command.Parameters.AddWithValue("@deviceName", persistedEvent.DeviceName);
                command.Parameters.AddWithValue("@alarmId", persistedEvent.AlarmId);
                command.Parameters.AddWithValue("@eventKind", persistedEvent.EventKind);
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
                InvalidDataException or System.Security.SecurityException;

        private static bool IsMaintenanceFailure(Exception exception) =>
            IsStorageFailure(exception) ||
            exception is ArgumentException or NotSupportedException;

        private enum PersistedEventType
        {
            Telemetry,
            Alarm,
            AlarmAcknowledged,
            Command
        }

        private sealed record PersistedEvent(
            PersistedEventType Type,
            DateTime Timestamp,
            string DeviceId,
            string DeviceName,
            string Status,
            string Message,
            string AlarmId = "",
            string EventKind = "");
    }
}
