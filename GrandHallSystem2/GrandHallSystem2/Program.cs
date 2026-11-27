using System;
using System.IO;

string filePath = Path.Combine(AppContext.BaseDirectory, "GrandHallData.csv");

string[] labels =
{
    "Occupancy", "Door access", "Threat level",
    "Lighting", "Emergency mode", "Connection"
};

int snapshot = 0;

try
{
    using var file = new StreamReader(filePath);
    file.ReadLine(); // Skip the CSV header.

    string? line;
    while ((line = file.ReadLine()) != null)
    {
        if (line.Length == 0)
        {
            continue;
        }

        string[] readings = line.Split(',');

        if (readings.Length != labels.Length ||
            Array.Exists(readings, string.IsNullOrEmpty))
        {
            Console.Error.WriteLine("Skipped a row with invalid columns.");
            continue;
        }

        snapshot++;
        Console.WriteLine();
        Console.WriteLine($"--- Grand Hall Snapshot {snapshot} ---");

        for (int i = 0; i < labels.Length; i++)
        {
            string unit = i == 3 ? "%" : "";
            Console.WriteLine($"{labels[i]}: {readings[i]}{unit}");
        }
    }
}
catch (IOException)
{
    Console.Error.WriteLine("Could not read GrandHallData.csv.");
    return 1;
}
catch (UnauthorizedAccessException)
{
    Console.Error.WriteLine("Could not access GrandHallData.csv.");
    return 1;
}

if (snapshot == 0)
{
    Console.Error.WriteLine("No Grand Hall readings were found.");
    return 1;
}

return 0;
