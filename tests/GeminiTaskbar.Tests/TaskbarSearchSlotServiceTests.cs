using System;
using System.IO;
using GeminiTaskbar.Services;
using Xunit;

namespace GeminiTaskbar.Tests;

public sealed class TaskbarSearchSlotServiceTests : IDisposable
{
    private readonly string _tempDir;

    public TaskbarSearchSlotServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"GeminiTaskbar_Tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void WriteBackupMode_AndTryReadBackupMode_RoundTripsValue(int mode)
    {
        string backupPath = Path.Combine(_tempDir, "nested", "search_slot_backup.json");

        TaskbarSearchSlotService.WriteBackupMode(backupPath, mode);
        int? actual = TaskbarSearchSlotService.TryReadBackupMode(backupPath);

        Assert.Equal(mode, actual);
    }

    [Fact]
    public void TryReadBackupMode_MissingFile_ReturnsNull()
    {
        string missingPath = Path.Combine(_tempDir, "does_not_exist.json");

        int? actual = TaskbarSearchSlotService.TryReadBackupMode(missingPath);

        Assert.Null(actual);
    }

    [Theory]
    [InlineData("{not valid json")]
    [InlineData("""{"OriginalMode":"invalid"}""")]
    [InlineData("""{"OtherKey":2}""")]
    public void TryReadBackupMode_CorruptOrUnexpectedFile_ReturnsNull(string content)
    {
        string corruptPath = Path.Combine(_tempDir, "corrupt.json");
        File.WriteAllText(corruptPath, content);

        int? actual = TaskbarSearchSlotService.TryReadBackupMode(corruptPath);

        Assert.Null(actual);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup errors.
        }
    }
}
