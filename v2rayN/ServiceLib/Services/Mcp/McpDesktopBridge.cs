using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ServiceLib.Services.Mcp;

internal static class McpDesktopBridge
{
    public static async Task ListenAsync(string name, Func<McpDesktopRequest, Task<McpDesktopReply>> execute, CancellationToken stoppingToken)
    {
        try
        {
            using var pipe = CreatePipe(name);
            while (!stoppingToken.IsCancellationRequested)
            {
                await pipe.WaitForConnectionAsync(stoppingToken);
                try
                {
                    using var read = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    read.CancelAfter(TimeSpan.FromSeconds(3));
                    var request = await McpDesktopProtocol.ReadRequestAsync(pipe, read.Token);
                    var reply = await execute(request);
                    using var write = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    write.CancelAfter(TimeSpan.FromSeconds(3));
                    await McpDesktopProtocol.WriteReplyAsync(pipe, reply, write.Token);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or JsonException)
                {
                    // Closing a client connection does not cancel the Desktop trial or its rollback.
                }
                finally
                {
                    pipe.Disconnect();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(McpDesktopBridge), ex);
        }
    }

    private static NamedPipeServerStream CreatePipe(string name) =>
        OperatingSystem.IsWindows()
            ? CreateWindowsPipe(name)
            : new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    [SupportedOSPlatform("windows")]
    private static NamedPipeServerStream CreateWindowsPipe(string name)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new InvalidOperationException("Desktop has no Windows user SID.");
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
            AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);
    }
}
