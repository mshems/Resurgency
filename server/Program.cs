using System.Diagnostics;
using System.Runtime.InteropServices;
using Resurgency.Net;
using Resurgency.Sim;

string Option(string name, string fallback)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : Environment.GetEnvironmentVariable("RESURGENCY_" + name.TrimStart('-').Replace('-', '_').ToUpperInvariant()) ?? fallback;
}

if (args.Contains("--help"))
{
    Console.WriteLine("""
        resurgency-server [options]
          --port 7777          UDP port to listen on
          --password text      what friends must type to join (or set RESURGENCY_PASSWORD)
          --max-players 16
          --config folder      settings; the default is the config folder beside this program
          --no-dummies         leave out the practice targets
        """);
    return 0;
}

try
{
    if (!int.TryParse(Option("--port", "7777"), out var port) || !int.TryParse(Option("--max-players", "16"), out var most))
        throw new ConfigException("--port and --max-players must be whole numbers");
    var password = Option("--password", "");
    void Log(string line) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {line}");
    using var server = new GameServer(new()
    {
        Port = port, Password = password, MaxPlayers = Math.Clamp(most, 1, 32), Dummies = !args.Contains("--no-dummies"),
        ConfigFolder = Option("--config", Path.Combine(AppContext.BaseDirectory, "config")), Log = Log,
    });
    Log($"Resurgency server, version {Protocol.Version}: {server.Rules.Match.Name}, UDP port {server.Port}, {(password == "" ? "no password" : "password set")}");

    var stop = false;
    using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; stop = true; });
    using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; stop = true; });
    var clock = Stopwatch.StartNew();
    while (!stop)
    {
        server.Tick(clock.Elapsed.TotalSeconds);
        Thread.Sleep(4);
    }
    Log("Stopped");
    return 0;
}
catch (Exception e) when (e is ConfigException or IOException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
