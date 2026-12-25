using System.Text;
using System.Text.RegularExpressions;
using D2BotNG.Core.Protos;
using Google.Protobuf.WellKnownTypes;

namespace D2BotNG.Data;

/// <summary>The folder the manager's own log is written to.</summary>
public record ManagerLogDirectory(string FullPath);

/// <summary>A listed log file and where it is on disk. The path stays on the server.</summary>
public record LogFileEntry(LogFile File, string FullPath);

/// <summary>
/// Finds the log files the UI may read: the manager's own, and what the injected engine and
/// kolbot's console write under each framework. Memory dumps are never listed; they are binary and can hold account data.
/// </summary>
public partial class LogFileCatalog
{
    private readonly ManagerLogDirectory _managerLogs;
    private readonly FrameworkRepository _frameworkRepository;
    private readonly ProfileRepository _profileRepository;
    private readonly ILogger<LogFileCatalog> _logger;

    public LogFileCatalog(
        ManagerLogDirectory managerLogs,
        FrameworkRepository frameworkRepository,
        ProfileRepository profileRepository,
        ILogger<LogFileCatalog> logger)
    {
        _managerLogs = managerLogs;
        _frameworkRepository = frameworkRepository;
        _profileRepository = profileRepository;
        _logger = logger;
    }

    // What may follow the profile name. d2bsng rolls to ".1", the legacy DLL appends a date.
    [GeneratedRegex(@"^(-\d{8}([_-]\d+)*)?(\.\d+)?$")]
    private static partial Regex EngineSuffix();

    [GeneratedRegex(@"^-\d{8,}([_-]\d+)*$")]
    private static partial Regex CrashSuffix();

    /// <summary>All readable log files, newest first.</summary>
    public async Task<IReadOnlyList<LogFileEntry>> ListAsync()
    {
        var frameworks = await _frameworkRepository.GetAllAsync();
        var profiles = await _profileRepository.GetAllAsync();
        return List(frameworks, profiles.Select(p => p.Name).ToList());
    }

    /// <summary>
    /// The path behind an id from <see cref="ListAsync"/>, or null. Ids are only ever compared
    /// with a fresh listing, never turned into a path, so a request cannot reach other files.
    /// </summary>
    public async Task<string?> ResolveAsync(string id) =>
        (await ListAsync()).FirstOrDefault(e => e.File.Id == id)?.FullPath;

    internal IReadOnlyList<LogFileEntry> List(IEnumerable<Framework> frameworks, IReadOnlyList<string> profiles)
    {
        var entries = new List<LogFileEntry>();
        Add(entries, _managerLogs.FullPath, "d2bot-*.log", LogFileKind.Manager, "", profiles);

        foreach (var framework in frameworks.Where(f => !string.IsNullOrWhiteSpace(f.D2BsPath)))
        {
            var logs = framework.LogsDirectory();
            Add(entries, logs, "d2bs*.log", LogFileKind.Engine, framework.Name, profiles);
            Add(entries, framework.ScriptLogsDirectory(), "console-*.log", LogFileKind.Script, framework.Name, profiles);
            Add(entries, logs, "crash-*.packets.txt", LogFileKind.Crash, framework.Name, profiles);
            Add(entries, logs, "hang-*.packets.txt", LogFileKind.Crash, framework.Name, profiles);
            Add(entries, framework.D2BsPath, "d2bs_crash_*.log", LogFileKind.Crash, framework.Name, profiles);
        }

        // Two frameworks can share one directory; its files are listed under the first.
        return entries
            .DistinctBy(e => e.FullPath, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(e => e.File.Modified.ToDateTime())
            .ToList();
    }

    private void Add(List<LogFileEntry> entries, string directory, string pattern, LogFileKind kind,
        string framework, IReadOnlyList<string> profiles)
    {
        try
        {
            if (!Directory.Exists(directory)) return;

            foreach (var path in Directory.EnumerateFiles(directory, pattern))
            {
                // Asked per file: for one still being written, the directory's own record of its
                // size lags behind.
                var info = new FileInfo(path);
                if (!info.Exists) continue;

                entries.Add(new LogFileEntry(new LogFile
                {
                    Id = $"{kind}/{framework}/{info.Name}",
                    Name = info.Name,
                    Kind = kind,
                    Framework = framework,
                    Profile = MatchProfile(info.Name, profiles) ?? "",
                    Size = info.Length,
                    Modified = Timestamp.FromDateTime(info.LastWriteTimeUtc)
                }, info.FullName));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _logger.LogDebug(ex, "Failed to list logs in {Directory}", directory);
        }
    }

    /// <summary>
    /// The profile an engine file belongs to, or null. The longest name wins, so the log of
    /// "SCL-1-20260101" is not taken for a dated log of "SCL-1".
    /// </summary>
    internal static string? MatchProfile(string fileName, IEnumerable<string> profiles)
    {
        string rest;
        Regex suffix;
        if ((Strip(fileName, "d2bs-", ".log") ?? Strip(fileName, "console-", ".log")) is { } engine)
        {
            (rest, suffix) = (engine, EngineSuffix());
        }
        else if ((Strip(fileName, "crash-", ".packets.txt") ?? Strip(fileName, "hang-", ".packets.txt")) is { } crash)
        {
            (rest, suffix) = (crash, CrashSuffix());
        }
        else
        {
            return null;
        }

        return profiles
            .OrderByDescending(p => p.Length)
            .FirstOrDefault(p => NamesInFiles(p).Any(name =>
                rest.StartsWith(name, StringComparison.OrdinalIgnoreCase) && suffix.IsMatch(rest[name.Length..])));
    }

    private static string? Strip(string fileName, string prefix, string extension) =>
        fileName.Length > prefix.Length + extension.Length
        && fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
            ? fileName[prefix.Length..^extension.Length]
            : null;

    /// <summary>The name as is (legacy DLL), and as d2bsng's SanitizeForFileName writes it.</summary>
    private static IEnumerable<string> NamesInFiles(string profile)
    {
        yield return profile;

        // Byte by byte like the original, so one non-ASCII character becomes several underscores.
        yield return string.Concat(Encoding.UTF8.GetBytes(profile)
            .Select(b => char.IsAsciiLetterOrDigit((char)b) || b is (byte)'-' or (byte)'_' or (byte)'.' ? (char)b : '_'));
    }
}
