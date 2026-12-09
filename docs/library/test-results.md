# Gideon's Library test results

The Library checks started from the published version `00519d2` and include the CSV fixes and tests in this branch.

From the solution folder, run:

```powershell
dotnet test ".\Roundtable Hold SCADA_HMI.Tests\RoundtableHold.Tests.csproj"
```

All 39 test cases passed on Windows with .NET 10. This is the total for the whole test project. The new Library tests cover CSV errors, monitor limits, recovery, alarm messages, command failures, and saved door history.

## Check the dashboard

1. Open Gideon's Library and select **Open Door**. The dashboard showed **Door opened.** and the door changed to **Open**.
2. Open **Event History**. The Library had an **Issued** entry for the command and a **Succeeded** entry with the message **Door opened.**
3. Close the door, then turn the lights off and on. Each action changed the matching value. With the Library input unavailable, the dashboard showed **Failure: Gideon's Library is offline.**

The dashboard check reopened the SQLite database and found all five command results.

![The Library dashboard after opening the door](library-door.png)

![The issued and successful Open Door entries in Event History](library-history.png)
