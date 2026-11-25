using System.Drawing;
using System.Windows.Forms;

namespace GideonLibrary;

// The Library section of the shared dashboard.
public class LibraryDashboardView : UserControl
{
    private readonly Label statusLabel = new()
    {
        Dock = DockStyle.Top,
        Height = 45,
        Font = new Font("Segoe UI", 14, FontStyle.Bold),
        Text = "Library: Offline"
    };

    private readonly ListView readingsList = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true
    };

    private readonly ListBox alarmsList = new()
    {
        Dock = DockStyle.Bottom,
        Height = 125
    };

    public LibraryDashboardView()
    {
        readingsList.Columns.Add("Monitor", 210);
        readingsList.Columns.Add("Value", 140);
        readingsList.Columns.Add("Condition", 120);
        Controls.Add(readingsList);
        Controls.Add(alarmsList);
        Controls.Add(statusLabel);
    }

    public void ShowTelemetry(LibrarySnapshot snapshot)
    {
        statusLabel.Text = $"Library: {snapshot.Status}"
            + (snapshot.IsStale ? " (last known readings)" : "");
        statusLabel.ForeColor = snapshot.Status switch
        {
            LibraryStatus.Critical => Color.DarkRed,
            LibraryStatus.Warning => Color.DarkOrange,
            LibraryStatus.Normal => Color.DarkGreen,
            _ => Color.DimGray
        };

        readingsList.BeginUpdate();
        readingsList.Items.Clear();
        foreach (var reading in snapshot.Readings)
        {
            var row = new ListViewItem(reading.Name);
            row.SubItems.Add($"{reading.Value} {reading.Unit}".Trim());
            row.SubItems.Add(reading.Status.ToString());
            readingsList.Items.Add(row);
        }
        readingsList.EndUpdate();

        alarmsList.Items.Clear();
        if (snapshot.AlarmDetails.Count == 0)
            alarmsList.Items.Add("No active Library alarms.");
        foreach (var alarm in snapshot.AlarmDetails)
            alarmsList.Items.Add($"{alarm.Severity} - {alarm.DeviceId}: {alarm.Message}");
    }
}
