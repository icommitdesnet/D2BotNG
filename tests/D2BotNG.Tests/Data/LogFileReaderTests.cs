using System.Text;
using D2BotNG.Data;
using Xunit;

namespace D2BotNG.Tests.Data;

public class LogFileReaderTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"d2botng-log-{Guid.NewGuid():N}.log");

    public void Dispose()
    {
        File.Delete(_path);
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void TailStartsAtAWholeLine()
    {
        File.WriteAllText(_path, "first\nsecond\nthird\n");

        var chunk = LogFileReader.ReadTail(_path, 10);

        Assert.Equal("third\n", chunk.Text);
        Assert.Equal(13, chunk.StartOffset);
        Assert.Equal(19, chunk.EndOffset);
    }

    [Fact]
    public void OlderChunksJoinUpWithTheTail()
    {
        var expected = string.Concat(Enumerable.Range(0, 200).Select(i => $"line {i}\n"));
        File.WriteAllText(_path, expected);

        var chunk = LogFileReader.ReadTail(_path, 64);
        var text = chunk.Text;
        while (chunk.StartOffset > 0)
        {
            chunk = LogFileReader.ReadBefore(_path, chunk.StartOffset, 64);
            text = chunk.Text + text;
        }

        Assert.Equal(expected, text);
    }

    [Fact]
    public void AnUnfinishedLineIsReturnedAgainOnceComplete()
    {
        File.WriteAllText(_path, "done\nhal");
        var first = LogFileReader.ReadTail(_path);
        Assert.Equal("done\n", first.Text);
        Assert.Equal("hal", first.PartialLine);

        File.AppendAllText(_path, "f\n");
        var second = LogFileReader.ReadFrom(_path, first.EndOffset);
        Assert.Equal("half\n", second.Text);
        Assert.Equal("", second.PartialLine);
        Assert.False(second.Reset);
    }

    [Fact]
    public void AShorterFileResetsToItsTail()
    {
        File.WriteAllText(_path, "new\n");

        var chunk = LogFileReader.ReadFrom(_path, 1000);

        Assert.True(chunk.Reset);
        Assert.Equal("new\n", chunk.Text);
        Assert.Equal(4, chunk.EndOffset);
    }

    [Fact]
    public void ALineLongerThanTheChunkIsPassed()
    {
        File.WriteAllText(_path, new string('x', 100) + "\nend\n");

        var text = "";
        long offset = 0;
        for (var i = 0; i < 20 && offset < 105; i++)
        {
            var chunk = LogFileReader.ReadFrom(_path, offset, 16);
            text += chunk.Text;
            offset = chunk.EndOffset;
        }

        Assert.Equal(new string('x', 100) + "\nend\n", text);
    }

    [Fact]
    public void MixedEncodingsAndColorCodesAreReadable()
    {
        byte[] bytes =
        [
            .. Encoding.UTF8.GetBytes("ÿc8Kolbotÿc0: grün\r\n"),
            .. Encoding.Latin1.GetBytes("ÿc1Rot: grün\n")
        ];
        File.WriteAllBytes(_path, bytes);

        Assert.Equal("Kolbot: grün\nRot: grün\n", LogFileReader.ReadTail(_path).Text);
    }

    [Fact]
    public void ReadsWhileAnotherHandleIsWriting()
    {
        using var writer = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.Read);
        writer.Write("live\n"u8);
        writer.Flush();

        Assert.Equal("live\n", LogFileReader.ReadTail(_path).Text);
    }
}
