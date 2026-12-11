// A stand-in for Astra's Link socket (AstraPlugins spec/games/link-v1.md), to try this integration's
// Link half in the game before Astra's own is there.
//
//   dotnet run --project tools/MockLink -- [--profile <the game's Astra profile>] [--grant all|none] [--force]
//
// It writes a link file into the profile (link/astra-link.json, valid for an hour; removed when it exits,
// if it is still the one it wrote). A link file already there is Astra's own: it refuses unless --force.
// listens on 127.0.0.1, takes the game's hello, grants what --grant says (all by default) and prints
// everything the game sends. Type on its console:
//   call <tool> [key=value ...]     call a tool (value: true/false, a number, or text; quote text with spaces)
//   turn [human|talk|speaks]        a new AI turn of that kind (human by default): the game-call count restarts
//   grants all | none | tools | events | noacts
//   end [reason]                    end the session for good (stopped by default)
//   quit
// The tools and events it knows are the ones astra-gi.toml declares.
//
// It is NEVER softer than Astra (link-v1.md §5 "Actions in the game", "Refusal codes"), so the game is
// not debugged against behaviour the real daemon does not have. Before a danger = "game" call reaches
// the game it refuses it itself, as Astra would, and prints what the model would get:
//   not_granted  - acts is not granted, or the turn is not a human one (talk, speaks);
//   not_alone    - the game's last world{alone} was not true (every welcome resets it to not alone);
//   turn_limit   - the fifth game call of a turn (a refused call counts, whoever refused it).
// A stops = true tool always passes, uncounted. A result's error that is not on the closed list, or a
// result over 16 KiB, is what the model would get as bad_result, and it says so.
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

static class MockLink
{
    const string Subprotocol = "astra-link.1";
    const string Hash8 = "0123abcd";

    static readonly object consoleLock = new();
    static WebSocket current;
    static string resume;
    static int nextCall;

    // Astra's view of the session, for the game tools (link-v1.md §5 "Actions in the game").
    static volatile bool acts, alone;
    static string turnKind = "human";
    static int gameCalls;
    static readonly Dictionary<string, string> called = new();

    static readonly HashSet<string> Codes = new()
    {
        "not_holding", "not_in_world", "player_dead", "busy", "not_alone", "no_tool", "tool_too_weak",
        "bag_full", "too_far", "limit_reached", "failed", "unknown_tool", "too_large", "unknown_target", "bad_args",
    };

    sealed record ToolDecl(string Name, string Danger, bool Stops);
    static List<ToolDecl> decls = new();

    static int Main(string[] args)
    {
        Console.InputEncoding = Encoding.UTF8;
        Console.OutputEncoding = Encoding.UTF8;
        string root = FindRepoRoot();
        string manifest = File.ReadAllText(Path.Combine(root, "astra-gi.toml"));
        string id = Regex.Match(manifest, @"(?m)^id\s*=\s*""([^""]+)""").Groups[1].Value;
        string appid = Regex.Match(manifest, @"(?m)^steam_appid\s*=\s*(\d+)").Groups[1].Value;
        decls = Tools(manifest);
        var tools = decls.Select(d => d.Name).ToList();
        var events = Names(manifest, "integration.link.events");
        bool talk = Regex.IsMatch(manifest, @"(?m)^talk\s*=\s*true");
        string profile = Arg(args, "--profile") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "astra", "astra", "data", "games", appid);
        string grant = Arg(args, "--grant") ?? "all";
        if (!Directory.Exists(profile))
        {
            Console.Error.WriteLine($"mock-link: no profile at {profile} (give --profile)");
            return 1;
        }

        // Where the launcher writes it since 0.6.1 (<profile>/link/), and the foundation looks first after
        // ASTRA_LINK_FILE. A Play from Astra without a Link removes it: start this AFTER that Play, and
        // the game from Steam with astra-gi.toml's [launch] args (README, "Check Astra Link").
        string linkFile = Path.Combine(profile, "link", "astra-link.json");
        Directory.CreateDirectory(Path.GetDirectoryName(linkFile));
        if (File.Exists(linkFile) && Array.IndexOf(args, "--force") < 0)
        {
            Console.Error.WriteLine($"mock-link: {linkFile} exists (Astra's own, or a mock left behind): --force to replace it");
            return 1;
        }
        int port = FreePort();
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        File.WriteAllText(linkFile, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["schema"] = 1, ["url"] = $"ws://127.0.0.1:{port}/link", ["token"] = token, ["integration"] = id,
            ["game"] = appid, ["issued_unix_ms"] = now, ["expires_unix_ms"] = now + 3_600_000,
        }));
        Say($"link file {linkFile}: {id}, port {port}; tools: {string.Join(", ", decls.Select(d => d.Name + (d.Danger == "game" ? "(game)" : "") + (d.Stops ? "(stops)" : "")))}; events: {string.Join(", ", events)}");
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; Cleanup(linkFile, token); Environment.Exit(0); };

        var http = new HttpListener();
        http.Prefixes.Add($"http://127.0.0.1:{port}/");
        http.Start();
        _ = Task.Run(() => Serve(http, token, tools, events, talk, grant));

        while (true)
        {
            string line = Console.ReadLine();
            if (line == null || line.Trim() == "quit") break;
            try { Command(line.Trim(), tools, events, talk); }
            catch (Exception e) { Say("! " + e.Message); }
        }
        Cleanup(linkFile, token);
        return 0;
    }

    static async Task Serve(HttpListener http, string token, List<string> tools, List<string> events, bool talk, string grant)
    {
        bool tokenSpent = false;
        while (true)
        {
            var ctx = await http.GetContextAsync();
            if (!ctx.Request.IsWebSocketRequest) { ctx.Response.StatusCode = 400; ctx.Response.Close(); continue; }
            var ws = (await ctx.AcceptWebSocketAsync(Subprotocol, 1 << 16, TimeSpan.FromSeconds(10))).WebSocket;
            var hello = await Receive(ws);
            if (hello == null) continue;
            Say("<- " + hello);
            bool byToken = false, byResume = false;
            try
            {
                using var doc = JsonDocument.Parse(hello);
                var r = doc.RootElement;
                byToken = r.TryGetProperty("token", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == token && !tokenSpent;
                byResume = r.TryGetProperty("resume", out var rs) && rs.ValueKind == JsonValueKind.String && rs.GetString() == resume && resume != null;
            }
            catch (JsonException e)
            {
                Say("! a hello that is not JSON: " + e.Message);
            }
            if (!byToken && !byResume)
            {
                await Send(ws, "{\"t\":\"error\",\"code\":\"not_granted\"}");
                await ws.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "", CancellationToken.None);
                continue;
            }
            tokenSpent = true;
            if (current != null && current.State == WebSocketState.Open)
            {
                await Send(current, "{\"t\":\"end\",\"reason\":\"replaced\"}");
                current.Abort();
            }
            current = ws;
            resume = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            alone = false; // every welcome, a resume's too: not alone until the game says so
            acts = grant == "all" || grant == "tools";
            await Send(ws, "{\"t\":\"welcome\",\"granted\":" + Granted(grant, tools, events, talk) +
                ",\"limits\":{\"max_message_bytes\":65536,\"max_messages_per_second\":50},\"resume\":\"" + resume + "\"}");
            _ = Task.Run(() => Listen(ws));
        }
    }

    static async Task Listen(WebSocket ws)
    {
        while (ws.State == WebSocketState.Open)
        {
            string m = await Receive(ws);
            if (m == null) break;
            Say("<- " + m);
            try { Observe(m); }
            catch (Exception e) when (e is JsonException || e is InvalidOperationException) { Say("! unreadable: " + e.Message); }
        }
        Say("-- the game's connection closed");
    }

    static void Command(string line, List<string> tools, List<string> events, bool talk)
    {
        var words = Split(line);
        if (words.Count == 0) return;
        var ws = current;
        if (ws == null || ws.State != WebSocketState.Open) { Say("! no game connected"); return; }
        switch (words[0])
        {
            case "turn":
                turnKind = words.Count > 1 ? words[1] : "human";
                gameCalls = 0;
                Say($"-- a new {turnKind} turn");
                break;
            case "call":
                if (words.Count < 2) { Say("! call <tool> [key=value ...]"); return; }
                var decl = decls.FirstOrDefault(d => d.Name == words[1]);
                if (decl != null && decl.Danger == "game" && !decl.Stops)
                {
                    // Astra's own checks, before the game sees the call; a refused call counts too.
                    gameCalls++;
                    string refused = !acts || turnKind != "human" ? "not_granted"
                        : !alone ? "not_alone"
                        : gameCalls > 4 ? "turn_limit"
                        : null;
                    if (refused != null)
                    {
                        Say($"-x call {words[1]} refused by Astra: the model gets {{\"status\":\"refused\",\"code\":\"{refused}\"}}");
                        return;
                    }
                }
                var argsJson = new Dictionary<string, object>();
                foreach (var kv in words.Skip(2))
                {
                    int eq = kv.IndexOf('=');
                    if (eq <= 0) { Say("! " + kv + ": key=value"); return; }
                    string k = kv[..eq], v = kv[(eq + 1)..];
                    argsJson[k] = v == "true" ? true : v == "false" ? false
                        : double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : v;
                }
                string callId = "c" + (++nextCall);
                lock (called) called[callId] = words[1];
                Send(ws, JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["t"] = "call", ["id"] = callId, ["tool"] = $"game_{Hash8}_{words[1]}", ["args"] = argsJson,
                })).Wait();
                Say($"-> call {callId} {words[1]}");
                break;
            case "grants":
            {
                string what = words.Count > 1 ? words[1] : "all";
                acts = what == "all" || what == "tools";
                Send(ws, "{\"t\":\"grants\",\"granted\":" + Granted(what, tools, events, talk) + "}").Wait();
                Say("-> grants " + what);
                break;
            }
            case "end":
                Send(ws, "{\"t\":\"end\",\"reason\":\"" + (words.Count > 1 ? words[1] : "stopped") + "\"}").Wait();
                Say("-> end");
                break;
            default:
                Say("! call | turn | grants | end | quit");
                break;
        }
    }

    /// <summary>What a grants word gives: all, none, tools (with acts), events, or noacts (everything
    /// but "She may act in the game").</summary>
    static string Granted(string what, List<string> tools, List<string> events, bool talk)
    {
        bool t = what == "all" || what == "tools" || what == "noacts", e = what == "all" || what == "events" || what == "noacts";
        bool a = what == "all" || what == "tools";
        return JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["tools"] = t ? tools.Select(n => $"game_{Hash8}_{n}").ToArray() : Array.Empty<string>(),
            ["triggers"] = Array.Empty<string>(),
            ["events"] = e ? events.ToArray() : Array.Empty<string>(),
            ["context"] = e, ["skill"] = true, ["speaks"] = e, ["talk"] = t && talk, ["acts"] = a,
        });
    }

    /// <summary>What Astra keeps of what the game says: world{alone}, and what the model would get for a
    /// result.</summary>
    static void Observe(string m)
    {
        using var doc = JsonDocument.Parse(m);
        var r = doc.RootElement;
        string t = r.TryGetProperty("t", out var tv) && tv.ValueKind == JsonValueKind.String ? tv.GetString() : null;
        if (t == "world" && r.TryGetProperty("alone", out var al) && (al.ValueKind == JsonValueKind.True || al.ValueKind == JsonValueKind.False))
        {
            alone = al.GetBoolean();
            Say($"-- the player is {(alone ? "alone" : "not alone")}");
        }
        else if (t == "result")
        {
            string id = r.TryGetProperty("id", out var iv) ? iv.GetString() : null;
            string tool;
            lock (called) called.TryGetValue(id ?? "", out tool);
            if (Encoding.UTF8.GetByteCount(m) > 16 * 1024)
                Say($"!! result of {tool}: over 16 KiB, the model gets bad_result");
            else if (r.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False)
            {
                string code = r.TryGetProperty("error", out var ev) && ev.ValueKind == JsonValueKind.String ? ev.GetString() : null;
                if (code == null || !Codes.Contains(code))
                    Say($"!! result of {tool}: '{code}' is not on the closed list, the model gets bad_result");
            }
        }
    }

    /// <summary>The tools [integration.link] declares, with their danger and stops.</summary>
    static List<ToolDecl> Tools(string manifest)
    {
        var list = new List<ToolDecl>();
        string section = null, name = null, danger = "high";
        bool stops = false;
        void Flush()
        {
            if (name != null) list.Add(new ToolDecl(name, danger, stops));
            name = null; danger = "high"; stops = false;
        }
        foreach (var raw in manifest.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("["))
            {
                if (section == "integration.link.tools") Flush();
                section = line.Trim('[', ']');
                continue;
            }
            if (section != "integration.link.tools") continue;
            var m = Regex.Match(line, @"^(name|danger|stops)\s*=\s*(.+?)\s*(#.*)?$");
            if (!m.Success) continue;
            string v = m.Groups[2].Value.Trim('"');
            switch (m.Groups[1].Value)
            {
                case "name": name = v; break;
                case "danger": danger = v; break;
                case "stops": stops = v == "true"; break;
            }
        }
        if (section == "integration.link.tools") Flush();
        return list;
    }

    static async Task<string> Receive(WebSocket ws)
    {
        var buf = new byte[1 << 16];
        int have = 0;
        try
        {
            while (true)
            {
                var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf, have, buf.Length - have), CancellationToken.None);
                if (r.MessageType == WebSocketMessageType.Close) return null;
                have += r.Count;
                if (r.EndOfMessage) return Encoding.UTF8.GetString(buf, 0, have);
                if (have == buf.Length) return null;
            }
        }
        catch (Exception e) when (e is WebSocketException || e is ObjectDisposedException)
        {
            return null;
        }
    }

    static Task Send(WebSocket ws, string json) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    static List<string> Names(string manifest, string table)
    {
        var names = new List<string>();
        string section = null;
        foreach (var raw in manifest.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("[")) section = line.Trim('[', ']');
            else if (section == table)
            {
                var m = Regex.Match(line, @"^name\s*=\s*""([a-z0-9_]+)""");
                if (m.Success) names.Add(m.Groups[1].Value);
            }
        }
        return names;
    }

    static List<string> Split(string line)
    {
        var words = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        foreach (char c in line)
        {
            if (c == '"') { quoted = !quoted; continue; }
            if (c == ' ' && !quoted) { if (sb.Length > 0) { words.Add(sb.ToString()); sb.Clear(); } continue; }
            sb.Append(c);
        }
        if (sb.Length > 0) words.Add(sb.ToString());
        return words;
    }

    static string FindRepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "astra-gi.toml"))) return d.FullName;
        for (var d = new DirectoryInfo(Environment.CurrentDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "astra-gi.toml"))) return d.FullName;
        throw new InvalidOperationException("run it from the integration's repository (no astra-gi.toml found)");
    }

    static string Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    /// <summary>Remove the link file, only if it is still the one this wrote (Astra may have written its own).</summary>
    static void Cleanup(string linkFile, string token)
    {
        try
        {
            if (File.Exists(linkFile) && File.ReadAllText(linkFile).Contains(token))
            {
                File.Delete(linkFile);
                Say("link file removed");
            }
        }
        catch (IOException) { }
    }

    static void Say(string line)
    {
        lock (consoleLock) Console.WriteLine($"{DateTime.Now:HH:mm:ss} {line}");
    }
}
