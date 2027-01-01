using System.Diagnostics;
using System.Runtime.InteropServices;
using Resurgency.Net;
using Resurgency.Sim;

string Option(string name, string fallback)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : Environment.GetEnvironmentVariable("RESURGENCY_" + name.TrimStart('-').Replace('-', '_').ToUpperInvariant()) ?? fallback;
}

if (args.Contains("--version")) { Console.WriteLine(Protocol.Release); return 0; }
if (args.Contains("--help"))
{
    Console.WriteLine("""
        resurgency-server [options]
          --port 7777          UDP port to listen on
          --password text      what friends must type to join (or set RESURGENCY_PASSWORD)
          --max-players 16
          --match depot        what to play: a file in config/match (yard is the default)
          --level hard         how good the bots are: easy, regular, hard or veteran (a file in config/bots)
          --bots 32            keep this many bots alive at once, up to 64, whatever the match says (in a skirmish: people in all)
          --team 4             people on the players' side in co-op: bots fill the places friends do not take
          --report             say every ten seconds how busy the server is
          --config folder      settings; the default is the config folder beside this program
          --version            say which version this is, and stop
          --no-dummies         leave out the practice targets
          --bad-line 50,2      for testing: add 50 ms each way and lose 2% of packets
        """);
    return 0;
}

try
{
    if (!int.TryParse(Option("--port", "7777"), out var port) || !int.TryParse(Option("--max-players", "16"), out var most))
        throw new ConfigException("--port and --max-players must be whole numbers");
    if (!int.TryParse(Option("--bots", "0"), out var bots) || bots is < 0 or > Assault.MostBots) throw new ConfigException($"--bots must be a whole number up to {Assault.MostBots}");
    if (!int.TryParse(Option("--team", "-1"), out var team) || team > 16) throw new ConfigException("--team must be a whole number up to 16");
    var password = Option("--password", "");
    void Log(string line) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {line}");
    var bad = Option("--bad-line", "") is { Length: > 0 } text ? text.Split(',').Select(double.Parse).ToArray() : null;
    if (bad is not null && bad.Length != 2) throw new ConfigException("--bad-line needs two numbers, such as 50,2");
    using var server = new GameServer(new()
    {
        Port = bad is null ? port : 0, Password = password, MaxPlayers = Math.Clamp(most, 1, 32), Dummies = !args.Contains("--no-dummies"),
        Match = Option("--match", ""), Level = Option("--level", ""), Bots = bots, Team = team, Report = args.Contains("--report"), ConfigFolder = Option("--config", Path.Combine(AppContext.BaseDirectory, "config")), Log = Log,
    });
    using var line = bad is null ? null : new BadLine(server.Port, (int)bad[0], (int)(bad[0] / 5), bad[1] / 100, new(System.Net.IPAddress.Any, port));
    if (line is not null) Log($"Bad line for testing: {bad![0]} ms each way, {bad[1]}% loss");
    Log($"Resurgency server, version {Protocol.Release} (network {Protocol.Version}): {server.Rules.Match.Name}, UDP port {port}, {(password == "" ? "no password" : "password set")}");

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
