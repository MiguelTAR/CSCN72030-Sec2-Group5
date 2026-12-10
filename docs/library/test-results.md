# Gideon's Library test results

## December 10, 2026

Tested code revision `565da98` on Windows with .NET 10. All 43 test cases passed with zero failures and zero skipped tests. This is the total for the whole test project.

The Library tests cover CSV validation, monitor limits, alarm transitions, offline readings, command failures, recovery, and saved command history.

From the solution folder, run the tests with:

```powershell
dotnet test ".\Roundtable Hold SCADA_HMI.Tests\RoundtableHold.Tests.csproj"
```

## Dashboard checks

The final run verified opening and closing the door, turning lights off and on, and the offline failure message. All five results were found after reopening SQLite.

1. Open Gideon's Library and select **Open Door**. Check for **Door opened.** and **Door: Open**.
2. Open **Event History** and find the issued command and successful result.
3. Close the door and turn the lights off and on. Check the matching values and feedback.

These screenshots show the earlier dashboard check. The same five outcomes passed again on December 10.

![Library dashboard after opening the door](library-door.png)

![Open Door entries in Event History](library-history.png)
