using System.Text;
using System.Text.RegularExpressions;
using D2BotNG.Core.Protos;

namespace D2BotNG.Data;

/// <summary>
/// Reads bounded runs of whole lines from a log another process may be writing.
/// The file is opened per read and never held: an open handle can keep d2bsng from rolling it.
/// </summary>
public static partial class LogFileReader
{
    public const int MaxChunkBytes = 256 * 1024;

    private const byte NewLine = (byte)'\n';

    // Throws on invalid input, which is what selects the Latin-1 fallback.
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    [GeneratedRegex("ÿc.")]
    private static partial Regex ColorCode();

    /// <summary>The end of the file.</summary>
    public static LogChunk ReadTail(string path, int maxBytes = MaxChunkBytes)
    {
        using var file = Open(path);
        return ReadTail(file, file.Length, maxBytes);
    }

    /// <summary>Text added since <paramref name="offset"/>, or the tail if the file has shrunk.</summary>
    public static LogChunk ReadFrom(string path, long offset, int maxBytes = MaxChunkBytes)
    {
        using var file = Open(path);
        var size = file.Length;
        if (offset < 0 || offset > size)
        {
            var tail = ReadTail(file, size, maxBytes);
            tail.Reset = true;
            return tail;
        }

        return ToChunk(ReadBytes(file, offset, Math.Min(size, offset + maxBytes)), offset, size, maxBytes);
    }

    /// <summary>The lines leading up to <paramref name="offset"/>.</summary>
    public static LogChunk ReadBefore(string path, long offset, int maxBytes = MaxChunkBytes)
    {
        using var file = Open(path);
        var size = file.Length;
        var end = Math.Clamp(offset, 0, size);
        var (start, bytes) = ReadBackwards(file, end, maxBytes);
        return new LogChunk
        {
            Text = Decode(bytes),
            StartOffset = start,
            EndOffset = end,
            FileSize = size
        };
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static LogChunk ReadTail(FileStream file, long size, int maxBytes)
    {
        var (start, bytes) = ReadBackwards(file, size, maxBytes);
        return ToChunk(bytes, start, size, maxBytes);
    }

    /// <summary>Reads up to <paramref name="end"/>, dropping a line cut off at the start.</summary>
    private static (long Start, byte[] Bytes) ReadBackwards(FileStream file, long end, int maxBytes)
    {
        var start = Math.Max(0, end - maxBytes);
        var bytes = ReadBytes(file, start, end);
        if (start == 0) return (start, bytes);

        var firstBreak = Array.IndexOf(bytes, NewLine);
        // A single line longer than the chunk has to be shown cut, or it could never be passed.
        if (firstBreak < 0 || firstBreak == bytes.Length - 1) return (start, bytes);
        return (start + firstBreak + 1, bytes[(firstBreak + 1)..]);
    }

    private static LogChunk ToChunk(byte[] bytes, long start, long size, int maxBytes)
    {
        var length = Array.LastIndexOf(bytes, NewLine) + 1;
        if (length == 0 && bytes.Length >= maxBytes) length = bytes.Length;

        var end = start + length;
        return new LogChunk
        {
            Text = Decode(bytes.AsSpan(0, length)),
            StartOffset = start,
            EndOffset = end,
            FileSize = size,
            PartialLine = start + bytes.Length >= size ? Decode(bytes.AsSpan(length)) : ""
        };
    }

    private static byte[] ReadBytes(FileStream file, long start, long end)
    {
        var buffer = new byte[Math.Max(0, end - start)];
        file.Seek(start, SeekOrigin.Begin);
        var read = file.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return read == buffer.Length ? buffer : buffer[..read];
    }

    /// <summary>
    /// Decodes line by line, because one log can mix encodings: UTF-8 from the engine and
    /// single-byte text from the game. Diablo colour codes are removed.
    /// </summary>
    private static string Decode(ReadOnlySpan<byte> bytes)
    {
        var text = new StringBuilder(bytes.Length);
        while (!bytes.IsEmpty)
        {
            var lineBreak = bytes.IndexOf(NewLine);
            var line = lineBreak < 0 ? bytes : bytes[..(lineBreak + 1)];
            text.Append(DecodeLine(line));
            bytes = bytes[line.Length..];
        }

        return ColorCode().Replace(text.ToString(), "").Replace("\r", "");
    }

    private static string DecodeLine(ReadOnlySpan<byte> line)
    {
        try
        {
            return StrictUtf8.GetString(line);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(line);
        }
    }
}
