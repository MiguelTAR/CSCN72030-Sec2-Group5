using Roundtable_Hold_SCADA_HMI.Source.Library;

namespace RoundtableHold.Tests;

public sealed class LibraryCsvTests : IDisposable
{
    private readonly string path = Path.GetTempFileName();
    internal const string Header = "RowType,RecordValue,CorruptedValue,CapacityValue,IntegrityValue,ResearchStatus,BackupStatus,SourceAvailable,SmokePpm";
    internal const string Initial = "INIT,100,0,50,100,Active,Successful,true,20";
    internal const string Update = "UPDATE,1,0,0,0,Active,Successful,true,20";

    public void Dispose() => File.Delete(path);

    [Theory]
    [InlineData("999", "Successful")]
    [InlineData("Active", "999")]
    public void UndefinedStatusIsRejected(string research, string backup)
    {
        File.WriteAllLines(path, [Header, $"INIT,100,0,50,100,{research},{backup},true,20", Update]);
        var source = new LibraryCsvSource(path);
        Assert.False(source.TryReadNext(out var frame, out _, out string error));
        Assert.Null(frame);
        Assert.Contains("statuses", error);
    }

    [Fact]
    public void WrongRowTypeNamesTheExpectedRow()
    {
        File.WriteAllLines(path, [Header, Update, Update]);
        var source = new LibraryCsvSource(path);
        Assert.False(source.TryReadNext(out _, out _, out string error));
        Assert.Equal("Expected INIT, found 'UPDATE'.", error);
    }
}
