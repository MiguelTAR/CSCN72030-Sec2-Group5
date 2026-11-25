using System.Windows.Forms;

namespace GideonLibrary;

// Connects the CSV simulation to the Library dashboard view.
public class LibraryDashboardController : IDisposable
{
    private readonly GideonLibrarySystem library;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };

    public LibraryDashboardView View { get; } = new() { Dock = DockStyle.Fill };

    public LibraryDashboardController()
    {
        string csvPath = Path.Combine(AppContext.BaseDirectory, "Data", "LibraryData.csv");
        library = new GideonLibrarySystem(csvPath);
        timer.Tick += (_, _) => View.ShowTelemetry(library.Tick());
    }

    public void Start()
    {
        View.ShowTelemetry(library.Tick());
        timer.Start();
    }

    public void Stop() => timer.Stop();

    public void Dispose()
    {
        timer.Stop();
        timer.Dispose();
        View.Dispose();
    }
}
