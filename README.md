# Roundtable Hold SCADA_HMI

## Event database maintenance

The SQLite database is stored at `%LOCALAPPDATA%\RoundtableHold\events.db`.
Weekly consistent snapshots are written beside the application data under
`%LOCALAPPDATA%\RoundtableHold\Database\backup`. Snapshots older than 30 days
are removed. Telemetry, alarm, and command records older than 30 days are
pruned at application startup and during daily maintenance. A fresh backup is
created weekly before pruning whenever the previous snapshot is due. If a due
backup fails, pruning is skipped until retry. The application continues to
record events when SQLite is available and reports a maintenance warning on
the System Diagnostics page; maintenance retries hourly.

The database schema is versioned with SQLite's `PRAGMA user_version`. Version 1
creates the telemetry, alarm, and command event tables and their timestamp and
device/timestamp indexes in one transaction. Version 2 adds stable alarm
identifiers and lifecycle events. Existing version 1 alarm rows are retained as
historical records and are not treated as currently active. Future schema
changes should add an ordered migration and advance `user_version`. The
application refuses to write to a database with a newer unsupported schema
version.

The dashboard's Active Alarms panel lists raised alarms and allows an operator
to acknowledge one without clearing it. Acknowledgment and resolution are
recorded as separate alarm history events; subsystem telemetry resolves an
alarm when its source condition returns to normal.

Event History CSV exports are written automatically to the project's
`Data\Exported Files` folder when run from a source checkout. Packaged runs
without the project files use `%LOCALAPPDATA%\RoundtableHold\Exported Files`.
Each export receives a unique timestamped filename, and the Event History page
shows the saved path without closing or navigating away from the application.

The dashboard sidebar includes the user-authorized Erdtree image as a
decorative, aspect-preserving panel below the navigation links.

### Manual restore

Restore is performed while the application is closed:

1. Copy the current `events.db` to a separate safe location before restoring.
2. Select a timestamped `events-*.db` snapshot from the backup folder.
3. Replace `%LOCALAPPDATA%\RoundtableHold\events.db` with the selected snapshot.
4. Remove any stale `events.db-wal` and `events.db-shm` files from the live
   database folder.
5. Start the application and verify that System Diagnostics reports the
   database online and that Event History contains the expected records.

Keep the pre-restore copy until the restored database has been verified. These
weekly snapshots are on the same machine and volume as the live database; they
do not protect against loss of that device or disk.