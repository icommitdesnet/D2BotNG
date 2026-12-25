using D2BotNG.Core.Protos;
using D2BotNG.Data;
using D2BotNG.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace D2BotNG.Tests.Data;

public class LogFileCatalogTests : IDisposable
{
    private static readonly string[] Profiles = ["SCL-1", "SCL-10", "SCL-1-B", "SCL-1-20260101", "my bot"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"d2botng-logs-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("d2bs-SCL-1.log", "SCL-1")]
    [InlineData("d2bs-SCL-1.2.log", "SCL-1")]
    [InlineData("d2bs-SCL-1-20251225.log", "SCL-1")]
    [InlineData("d2bs-SCL-10.log", "SCL-10")]
    [InlineData("d2bs-SCL-1-B-20251225.log", "SCL-1-B")]
    [InlineData("d2bs-SCL-1-20260101.log", "SCL-1-20260101")]
    [InlineData("d2bs-my_bot.log", "my bot")]
    [InlineData("d2bs-my bot-20251225.log", "my bot")]
    [InlineData("console-SCL-1-20251225.log", "SCL-1")]
    [InlineData("console-SCL-10-20251225.log", "SCL-10")]
    [InlineData("console-my_bot-20251225.log", "my bot")]
    [InlineData("crash-SCL-1-20251225-101500-42.packets.txt", "SCL-1")]
    [InlineData("hang-SCL-10-20251225_101500-42.packets.txt", "SCL-10")]
    // The log of a deleted profile must not end up under a similarly named one.
    [InlineData("d2bs-SCL-1-C.log", null)]
    [InlineData("d2bs-SCL-1-002.log", null)]
    [InlineData("d2bs.log", null)]
    public void MatchesFilesToProfiles(string fileName, string? expected) =>
        Assert.Equal(expected, LogFileCatalog.MatchProfile(fileName, Profiles));

    [Fact]
    public void ListsLogsButNotDumpsOrUnrelatedFiles()
    {
        Write("manager/d2bot-20251225.log");
        Write("d2bs/logs/d2bs-SCL-1.log");
        Write("d2bs/logs/crash-SCL-1-20251225-101500-42.packets.txt");
        Write("d2bs/logs/crash-SCL-1-20251225-101500-42.dmp");
        Write("d2bs/d2bs_crash_20251225_101500_0x1_0x2.log");
        Write("d2bs/d2bs.ini");
        Write("d2bs/kolbot/logs/console-SCL-1-20251225.log");
        Write("d2bs/kolbot/logs/ItemLog.txt");

        var frameworks = new[]
        {
            new Framework { Name = "Default", D2BsPath = Path.Combine(_root, "d2bs") },
            new Framework { Name = "Same folder", D2BsPath = Path.Combine(_root, "d2bs") },
            new Framework { Name = "Missing", D2BsPath = Path.Combine(_root, "nowhere") }
        };
        var files = CreateCatalog().List(frameworks, Profiles).Select(e => e.File).ToList();

        Assert.Equal(
            [
                "console-SCL-1-20251225.log", "crash-SCL-1-20251225-101500-42.packets.txt", "d2bot-20251225.log",
                "d2bs-SCL-1.log", "d2bs_crash_20251225_101500_0x1_0x2.log"
            ],
            files.Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.All(files, f => Assert.NotEqual("Same folder", f.Framework));
        Assert.Equal(files.Count, files.Select(f => f.Id).Distinct().Count());
    }

    [Theory]
    [InlineData("Manager//d2bot-20251225.log", true)]
    [InlineData("Manager//../secret.txt", false)]
    [InlineData("", false)]
    public async Task ResolvesOnlyListedIds(string id, bool found)
    {
        Write("manager/d2bot-20251225.log");
        Write("secret.txt");

        Assert.Equal(found, await CreateCatalog().ResolveAsync(id) != null);
    }

    private LogFileCatalog CreateCatalog()
    {
        var paths = new Paths(_root);
        var gate = new DataWriteGate();
        var frameworks = new FrameworkRepository(paths, gate);
        return new LogFileCatalog(
            new ManagerLogDirectory(Path.Combine(_root, "manager")),
            frameworks,
            new ProfileRepository(paths, gate, new IniWriter(NullLogger<IniWriter>.Instance), frameworks),
            NullLogger<LogFileCatalog>.Instance);
    }

    private void Write(string relativePath)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "text\n");
    }
}
