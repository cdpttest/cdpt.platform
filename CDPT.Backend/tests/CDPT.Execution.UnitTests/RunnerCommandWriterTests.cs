using System.Text;
using System.Text.Json;
using CDPT.Execution.Infrastructure.Runner;

namespace CDPT.Execution.UnitTests;

public sealed class RunnerCommandWriterTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task TrySendStartAsync_WritesExactlyOneRun()
    {
        using var output = new MemoryStream();
        using var input = new StreamWriter(output, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = false };
        var writer = new RunnerCommandWriter(Json);
        writer.Attach(input);
        var starts = 0;

        var first = await writer.TrySendStartAsync(
            new { command = "run", runId = 1 }, () => true, () => starts++, CancellationToken.None);
        var second = await writer.TrySendStartAsync(
            new { command = "run", runId = 2 }, () => true, () => starts++, CancellationToken.None);

        Assert.True(first);
        Assert.False(second);
        Assert.True(writer.RunSent);
        Assert.Equal(1, starts);
        input.Flush();
        output.Position = 0;
        var lines = new StreamReader(output).ReadToEnd()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var line = Assert.Single(lines);
        using var json = JsonDocument.Parse(line);
        Assert.Equal("run", json.RootElement.GetProperty("command").GetString());
        Assert.Equal(1, json.RootElement.GetProperty("runId").GetInt32());
    }

    [Fact]
    public async Task TrySendStartAsync_RejectedBeforeSend_DoesNotWriteOrMarkRun()
    {
        using var output = new MemoryStream();
        using var input = new StreamWriter(output, new UTF8Encoding(false), leaveOpen: true);
        var writer = new RunnerCommandWriter(Json);
        writer.Attach(input);
        var onStarting = false;

        var started = await writer.TrySendStartAsync(
            new { command = "run" }, () => false, () => onStarting = true, CancellationToken.None);

        Assert.False(started);
        Assert.False(writer.RunSent);
        Assert.False(onStarting);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public async Task SendAsync_SerializesConcurrentCommandsAndFlushesEachLine()
    {
        using var output = new MemoryStream();
        using var input = new StreamWriter(output, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = false };
        var writer = new RunnerCommandWriter(Json);
        writer.Attach(input);

        await Task.WhenAll(Enumerable.Range(0, 80).Select(index =>
            Task.Run(() => writer.SendAsync(new { command = "abort", runId = index }, CancellationToken.None))));

        output.Position = 0;
        var lines = new StreamReader(output).ReadToEnd()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(80, lines.Length);
        var ids = lines.Select(line =>
        {
            using var json = JsonDocument.Parse(line);
            Assert.Equal("abort", json.RootElement.GetProperty("command").GetString());
            return json.RootElement.GetProperty("runId").GetInt32();
        }).OrderBy(id => id).ToArray();
        Assert.Equal(Enumerable.Range(0, 80), ids);
    }

    [Fact]
    public async Task TrySendStartAsync_MarksRunBeforeWriteAndRejectsNullInput()
    {
        var writer = new RunnerCommandWriter(Json);
        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.TrySendStartAsync(
            new { command = "run" }, () => true, null, CancellationToken.None));
        Assert.True(writer.RunSent);
    }

    [Fact]
    public async Task SendAsync_AfterDetachOrWithoutInput_Fails()
    {
        var writer = new RunnerCommandWriter(Json);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writer.SendAsync(new { command = "shutdown" }, CancellationToken.None));
        writer.DetachAndDispose();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writer.SendAsync(new { command = "shutdown" }, CancellationToken.None));
    }
}
