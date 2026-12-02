using MarymoorStudios.Core;
using MarymoorStudios.Core.Promises;
using MarymoorStudios.Core.Promises.CommandLine;
using MarymoorStudios.Core.Rpc;
using MarymoorStudios.Core.Rpc.Exceptions;
using MarymoorStudios.Core.Rpc.Net;
using Microsoft.Extensions.Logging;
using System.CommandLine;
using System.Net;

// ReSharper disable once CheckNamespace
#pragma warning disable IDE0130
namespace CrossVersionSample;

internal static class CrossVersionV2SampleProgram
{
  private static async Task<int> Main(string[] args)
  {
    using ILoggerFactory loggerFactory = LoggerFactory.Create(loggingBuilder => loggingBuilder
       .SetMinimumLevel(LogLevel.Debug)
        // DEVELOPER NOTE: Try out https://www.nuget.org/packages/MarymoorStudios.Core.Rpc.TraceCli
       .AddEventSourceLogger()
      // DEVELOPER NOTE: Uncomment the following lines to see logging in the console window.
      //.AddSimpleConsole(options =>
      // {
      //   options.ColorBehavior = LoggerColorBehavior.Enabled;
      //   options.SingleLine = true;
      //   // ReSharper disable once StringLiteralTypo
      //   options.TimestampFormat = "[yyyy'-'MM'-'dd'T'HH':'mm':'ss.fffffff] ";
      // })
    );

    RootCommand rootCommand = new("Cross-Version Demo")
    {
      new HostCmd().CreateCommandGroup(loggerFactory),
      new ClientCmd().CreateCommandGroup(loggerFactory),
    };

    ParseResult parseResult = rootCommand.Parse(args);
    return await parseResult.InvokeAsync();
  }
}

[CommandGroup("Commands for running cross-version client.", "client")]
internal sealed class ClientCmd
{
  [Command("Runs a cross-version client", "run")]
  public static async Promise Run(
    ILoggerFactory loggerFactory,
    [Option("The endpoint to connect to", "endpoint")]
    string endpoint = "",
    CancellationToken cancel = default
  )
  {
    if (string.IsNullOrWhiteSpace(endpoint))
    {
      endpoint = "127.0.0.1";
    }
    if (!TcpFactoryConfig.TryParseEndpoint(endpoint, out IPEndPoint? ipe))
    {
      await Console.Error.WriteLineAsync($"Invalid endpoint: {endpoint}", cancel);
      return;
    }
    Console.WriteLine($"Endpoint: {ipe}");

    // Create TCP Scope.
    const int tcpMaxMessageSize = 100 * 1024;
    const int tcpChunksPerSlab = 1000;
    TcpFactoryConfig tcpConfig = new();
    using MemoryPool<byte> pool = new SlabMemoryPool<byte>(tcpMaxMessageSize, tcpChunksPerSlab);
    NothingProxy clientRoot = new(new RemotedException("Client doesn't export anything interface"));
    await using TcpFactory<NothingServer> factory = new(tcpConfig, pool, loggerFactory, clientRoot);

    // Connect to the host.
    MetadataProxy remote = factory.Connect<MetadataProxy, MetadataServer>(ipe, cancel);
    Console.WriteLine($"Connecting: {ipe}");

    try
    {
      foreach (IMetadata.Descriptor cap in await remote.GetCapabilities())
      {
        switch (cap)
        {
          case CrossDescriptor c:
          {
            Guid tag = Guid.NewGuid();
            CrossValue input = new("Hello from CrossVersion Client V2!", 42);
            Console.WriteLine($"[{tag}] Input: {input}");
            CrossValue retval = await c.Capability.Call(input, tag);
            Console.WriteLine($"[{tag}] Retval: {retval}");
            break;
          }
          case ExtraCrossDescriptor c:
          {
            Guid tag = Guid.NewGuid();
            CrossValue input = new("Extra Stuff from CrossVersion Client V2!", 42);
            Console.WriteLine($"[{tag}] Input: {input}");
            CrossValue retval = await c.Capability.CallExtra(input, tag);
            Console.WriteLine($"[{tag}] Retval: {retval}");
            break;
          }
        }
      }
    }
    catch (AbortedException)
    {
      Console.WriteLine("Disconnected");
    }

    Console.WriteLine("Shutting down.");
  }
}

[CommandGroup("Commands for running cross-version host.", "host")]
internal sealed class HostCmd
{
  [Command("Runs a cross-version host", "run")]
  public static async Promise Run(
    ILoggerFactory loggerFactory,
    [Option("The endpoint to listen on")] string endpoint = "",
    CancellationToken cancel = default
  )
  {
    if (string.IsNullOrWhiteSpace(endpoint))
    {
      endpoint = "127.0.0.1";
    }
    if (!TcpFactoryConfig.TryParseEndpoint(endpoint, out IPEndPoint? ipe))
    {
      await Console.Error.WriteLineAsync($"Invalid endpoint: {endpoint}", cancel);
      return;
    }
    Console.WriteLine($"Endpoint: {ipe}");

    // Create TCP Scope.
    const int tcpMaxMessageSize = 100 * 1024;
    const int tcpChunksPerSlab = 1000;
    TcpFactoryConfig tcpConfig = new();
    using MemoryPool<byte> pool = new SlabMemoryPool<byte>(tcpMaxMessageSize, tcpChunksPerSlab);
    await using TcpFactory<MetadataServer> factory = new(tcpConfig,
      pool,
      loggerFactory,
      new MetadataPublisher([
        new CrossDescriptor("ICross", "V2", new CrossProxy(new CrossObject())),
        new ExtraCrossDescriptor("IExtraCross", "V2", new ExtraCrossProxy(new ExtraCrossObject())),
      ]).Self);

    // Create Listener
    await using TcpListener listener = await factory.Listen(ipe);

    // Run until cancelled.
    await Scheduler.Run(cancel);
    Console.WriteLine("Shutting down.");
  }
}
