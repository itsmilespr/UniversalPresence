using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using UniversalPresence.Discord;
using UniversalPresence.Infrastructure;
using Xunit;

namespace UniversalPresence.Tests;

/// <summary>
/// Cliente IPC contra un servidor de mentira: un error de Discord no puede darse por
/// actividad publicada. La variable de entorno del pipe es del proceso, así que los tests
/// de esta clase van en serie (xUnit no paraleliza dentro de una misma clase).
/// </summary>
public class DiscordIpcClientTests
{
    [Fact]
    public async Task ReportsAnExplicitRejection() => Assert.False(await ExchangeAsync(
        """{"cmd":"SET_ACTIVITY","evt":"ERROR","data":{"code":4000,"message":"Invalid activity"}}"""));

    [Fact]
    public async Task ReportsARejectionWithoutEventName() => Assert.False(await ExchangeAsync(
        """{"cmd":"SET_ACTIVITY","data":{"code":4000,"message":"Invalid activity"}}"""));

    [Fact]
    public async Task ReportsAnAcceptedActivity() => Assert.True(await ExchangeAsync(
        """{"cmd":"SET_ACTIVITY","data":null}"""));

    [Fact]
    public async Task ReportsFailureWhenPipeClosesDuringAck()
    {
        var accepted = await WithServerAsync(
            async server =>
            {
                await ReadFrameAsync(server);
                await WriteFrameAsync(server, """{"cmd":"DISPATCH","evt":"READY","data":{"v":1}}""");
                await ReadFrameAsync(server);
                // Cierra el pipe sin contestar: SetActivityAsync debe detectar la caída.
                await server.DisposeAsync();
            },
            client => client.SetActivityAsync(null, CancellationToken.None));

        Assert.False(accepted);
    }

    [Fact]
    public async Task DoesNotAcceptWhenCancelledDuringAck()
    {
        using var serverDone = new ManualResetEventSlim(false);
        using var sendCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(120));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await WithServerAsync(
                async server =>
                {
                    await ReadFrameAsync(server);
                    await WriteFrameAsync(server, """{"cmd":"DISPATCH","evt":"READY","data":{"v":1}}""");
                    await ReadFrameAsync(server);
                    serverDone.Wait(TimeSpan.FromSeconds(2));
                },
                async client =>
                {
                    try
                    {
                        return await client.SetActivityAsync(null, sendCts.Token);
                    }
                    finally
                    {
                        serverDone.Set();
                    }
                });
        });
    }

    [Fact]
    public async Task TreatsSilentServerAsAcceptedAfterAckTimeout()
    {
        using var releaseServer = new ManualResetEventSlim(false);

        var accepted = await WithServerAsync(
            async server =>
            {
                await ReadFrameAsync(server);
                await WriteFrameAsync(server, """{"cmd":"DISPATCH","evt":"READY","data":{"v":1}}""");
                await ReadFrameAsync(server);
                releaseServer.Wait(TimeSpan.FromSeconds(3));
            },
            async client =>
            {
                try
                {
                    return await client.SetActivityAsync(null, CancellationToken.None);
                }
                finally
                {
                    releaseServer.Set();
                }
            });

        Assert.True(accepted);
    }

    /// <summary>Handshake, SET_ACTIVITY y respuesta con el mismo <c>nonce</c>.</summary>
    private static Task<bool> ExchangeAsync(string response) =>
        WithServerAsync(
            async server =>
            {
                await ReadFrameAsync(server);
                await WriteFrameAsync(server, """{"cmd":"DISPATCH","evt":"READY","data":{"v":1}}""");

                var request = await ReadFrameAsync(server);
                var nonce = JsonDocument.Parse(request).RootElement.GetProperty("nonce").GetString();

                await WriteFrameAsync(
                    server,
                    response.Replace(
                        "\"cmd\":\"SET_ACTIVITY\"",
                        $"\"cmd\":\"SET_ACTIVITY\",\"nonce\":\"{nonce}\"",
                        StringComparison.Ordinal));
            },
            client => client.SetActivityAsync(null, CancellationToken.None));

    private static async Task<T> WithServerAsync<T>(
        Func<NamedPipeServerStream, Task> handleServer,
        Func<DiscordIpcClient, Task<T>> runClient)
    {
        var pipeName = "up-test-" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable("UNIVERSAL_PRESENCE_IPC_PIPE", pipeName);

        try
        {
            await using var server = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);

            var serverTask = Task.Run(async () =>
            {
                await server.WaitForConnectionAsync();
                await handleServer(server);
            });

            using var log = Log.ForReading();

            await using var client = await DiscordIpcClient.ConnectAsync(
                "1",
                TimeSpan.FromSeconds(5),
                log,
                CancellationToken.None);

            Assert.NotNull(client);

            var result = await runClient(client!);
            await serverTask;
            return result;
        }
        finally
        {
            Environment.SetEnvironmentVariable("UNIVERSAL_PRESENCE_IPC_PIPE", null);
        }
    }

    private static async Task WriteFrameAsync(Stream stream, string json)
    {
        var payload = Encoding.UTF8.GetBytes(json);
        var header = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header, 1);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), payload.Length);

        await stream.WriteAsync(header);
        await stream.WriteAsync(payload);
        await stream.FlushAsync();
    }

    private static async Task<string> ReadFrameAsync(Stream stream)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header);

        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload);

        return Encoding.UTF8.GetString(payload);
    }
}
