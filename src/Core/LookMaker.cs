using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Afterglow.Core;

/// <summary>
/// Turns a description into a <see cref="Recipe"/> with an AI model that runs on this PC. It talks only to its own
/// process on this machine, starts it when first needed, and lets it go after a few quiet minutes so games get the
/// graphics memory back.
/// </summary>
public sealed class LookMaker : IDisposable
{
    static readonly TimeSpan Idle = TimeSpan.FromMinutes(3);
    readonly SemaphoreSlim _one = new(1);
    readonly string _key = Guid.NewGuid().ToString("N");
    readonly Timer _rest;
    Process? _run;
    HttpClient? _http;
    nint _job;

    public LookMaker() => _rest = new(_ => Rest());

    /// <summary>Lets the AI go now, unless it's busy.</summary>
    public void Rest() { if (_one.Wait(0)) try { Stop(); } finally { _one.Release(); } }

    /// <summary>The model and its runner sit in a folder called ai, beside the app or above it.</summary>
    static (string Model, string Runner)? Files
    {
        get
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                var ai = new DirectoryInfo(Path.Combine(d.FullName, "ai"));
                if (ai.Exists && ai.EnumerateFiles("*.gguf").FirstOrDefault() is { } model && ai.EnumerateFiles("llama-server.exe", SearchOption.AllDirectories).FirstOrDefault() is { } runner) return (model.FullName, runner.FullName);
            }
            return null;
        }
    }
    public static bool Installed => Files != null;

    /// <param name="current">The look to change, or null for a new one.</param>
    public async Task<Recipe> Make(string wish, Recipe? current, CancellationToken stop)
    {
        await _one.WaitAsync(stop);
        try
        {
            _rest.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            await Start(stop);
            string ask = current == null ? $"Look: {wish}" : $"Current look:\n{Write(current)}\n\nChange only what this asks for and keep the rest as it is: {wish}";
            var messages = new JsonArray(Say("system", Guide));
            foreach (var (q, a) in Examples) { messages.Add(Say("user", q)); messages.Add(Say("assistant", a)); }
            messages.Add(Say("user", ask));
            var body = new JsonObject
            {
                ["messages"] = messages, ["temperature"] = 0.45, ["top_p"] = 0.9, ["max_tokens"] = 900, ["cache_prompt"] = true,
                ["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = false },
                ["response_format"] = new JsonObject { ["type"] = "json_schema", ["json_schema"] = new JsonObject { ["name"] = "look", ["schema"] = JsonNode.Parse(Schema) } },
            };
            for (int go = 0; ; go++)
            {
                using var reply = await _http!.PostAsJsonAsync("v1/chat/completions", body, stop);
                var text = await reply.Content.ReadAsStringAsync(stop);
                if (!reply.IsSuccessStatusCode) throw new IOException($"The offline AI answered {(int)reply.StatusCode}: {text}");
                if (Read(JsonNode.Parse(text)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "") is { } made) return made;
                if (go == 1) throw new IOException("The offline AI gave an answer that isn't a look.");
            }
        }
        catch (HttpRequestException e) { Stop(); throw new IOException("The offline AI stopped working.", e); }
        finally { _rest.Change(Idle, Timeout.InfiniteTimeSpan); _one.Release(); }

        static JsonObject Say(string role, string text) => new() { ["role"] = role, ["content"] = text };
    }

    async Task Start(CancellationToken stop)
    {
        if (_run is { HasExited: false }) return;
        Stop();
        var (model, runner) = Files ?? throw new IOException("The offline AI isn't installed.");
        int port;
        using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); port = ((IPEndPoint)free.LocalEndpoint).Port; }
        var info = new ProcessStartInfo(runner) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(runner)! };
        foreach (var a in new[] { "-m", model, "--host", "127.0.0.1", "--port", $"{port}", "-ngl", "99", "-c", "8192", "-np", "1", "--offline" }) info.ArgumentList.Add(a);
        info.Environment["LLAMA_API_KEY"] = _key; // so no other program or web page can use it
        _run = Process.Start(info) ?? throw new IOException("The offline AI didn't start.");
        KeepWithUs(_run);
        _http = new(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromMinutes(3) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        for (var since = Stopwatch.StartNew(); ; await Task.Delay(150, stop))
        {
            if (_run.HasExited) throw new IOException("The offline AI didn't start.");
            if (since.Elapsed > TimeSpan.FromMinutes(2)) { Stop(); throw new IOException("The offline AI took too long to start."); }
            try { using var r = await _http.GetAsync("health", stop); if (r.IsSuccessStatusCode) return; } catch (HttpRequestException) { }
        }
    }

    void Stop()
    {
        _http?.Dispose();
        _http = null;
        try { if (_run is { HasExited: false }) _run.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _run?.Dispose();
        _run = null;
    }

    public void Dispose() { _rest.Dispose(); Stop(); if (_job != 0) CloseHandle(_job); _job = 0; }

    // ---- What the AI is told

    const string Guide = """
        You design lighting for a PC with RGB lights: fans, RAM, a light strip and a keyboard. Turn the user's words into a look, as JSON.
        A look is a background plus 1 to 3 layers drawn over it, first layer lowest. Think about how the real thing moves and pick layers that show it.

        kind:
        - particles: separate glowing dots that travel. Snow, rain, sparks, bubbles, leaves, comets, bullets. trail makes streaks, sway makes them drift from side to side.
        - twinkle: single lights fade in and out in place. Stars, glitter, fireflies, city lights.
        - waves: bands of colour that sweep past. Sea, rainbow, racing stripes, scanner. amount 100 covers everything, lower leaves gaps.
        - flames: fire licking upward. Colours from darkest to brightest.
        - clouds: slow soft patches melting into each other. Fog, aurora, lava, nebula, deep water.
        - lightning: sudden bright flashes now and then.
        - pulse: all lights fade up and down together, taking the colours in turn.
        - heartbeat: a double beat.
        - halves: two sides swap two colours. Police lights.
        direction: down, up, left, right, around (round each fan), outward (from the middle). Snow and rain go down. Bubbles, embers and smoke go up.
        amount, speed, size, trail, sway: 0 to 100. Calm things have speed 10 to 30, lively 40 to 60, frantic 70 to 100.

        Colours: use strong, saturated colours, because pale ones all look white on LEDs. Keep the background dark, below #303060, so moving layers stand out, unless the user wants it bright. Follow any colour the user names.
        keyboard: keys can't go dark, so this colour replaces darkness there. Make it a full bright colour that suits the theme and is clearly different from the moving layers.
        real: first, one plain sentence on what the real thing looks like: its true, best known colours and how it moves. Then use exactly those colours and movements.
        A layer with amount 100, or clouds and flames, hides what is under it, so it goes first. Use few layers: one is often best.
        name: 1 to 3 words, sentence case.
        """;

    static readonly (string, string)[] Examples =
    [
        ("Look: gentle rain at night", """{"real":"Rain streaks straight down, blue and pale blue, in the dark.","name":"Night rain","background":["#02061c","#04103a"],"layers":[{"kind":"particles","direction":"down","colors":["#2f8cff","#7fd0ff"],"amount":55,"speed":60,"size":12,"trail":45,"sway":0}],"keyboard":"#0010ff"}"""),
        ("Look: snow", """{"real":"White flakes drift slowly down, swaying, against a dark blue sky.","name":"Falling snow","background":["#020824","#061040"],"layers":[{"kind":"particles","direction":"down","colors":["#ffffff","#c8e4ff"],"amount":50,"speed":22,"size":18,"trail":0,"sway":50}],"keyboard":"#0030ff"}"""),
        ("Look: campfire", """{"real":"Orange and yellow flames lick up from a red base, with a few gold sparks rising.","name":"Campfire","background":["#0a0200","#2a0800"],"layers":[{"kind":"flames","direction":"up","colors":["#5a0a00","#ff3c00","#ff9a10"],"amount":60,"speed":40,"size":45,"trail":0,"sway":0},{"kind":"particles","direction":"up","colors":["#ffc040"],"amount":15,"speed":35,"size":8,"trail":15,"sway":50}],"keyboard":"#ff1800"}"""),
        ("Look: police", """{"real":"Red light and blue light swap sides quickly.","name":"Police lights","background":["#000000"],"layers":[{"kind":"halves","direction":"around","colors":["#ff0000","#0020ff"],"amount":100,"speed":60,"size":50,"trail":0,"sway":0}],"keyboard":"#ffffff"}"""),
        ("Look: northern lights", """{"real":"Green curtains melt slowly into teal and purple over a night sky, with a few stars.","name":"Northern lights","background":["#000814"],"layers":[{"kind":"clouds","direction":"right","colors":["#003018","#00ff70","#00c8c0","#8020ff"],"amount":80,"speed":20,"size":60,"trail":0,"sway":0},{"kind":"twinkle","direction":"down","colors":["#ffffff"],"amount":8,"speed":20,"size":5,"trail":0,"sway":0}],"keyboard":"#2000c0"}"""),
        ("Look: fairground", """{"real":"Red, yellow, green and blue bulbs blink on and off while bright bands spin round.","name":"Fairground","background":["#180010"],"layers":[{"kind":"waves","direction":"around","colors":["#ff0030","#ffc000"],"amount":50,"speed":45,"size":40,"trail":0,"sway":0},{"kind":"twinkle","direction":"down","colors":["#ff2020","#ffd000","#00ff40","#0060ff"],"amount":50,"speed":55,"size":10,"trail":0,"sway":0}],"keyboard":"#a000ff"}"""),
        ("Look: halloween", """{"real":"Glowing orange pumpkins flicker while eerie purple and green mist creeps around them.","name":"Halloween","background":["#0c0014"],"layers":[{"kind":"clouds","direction":"right","colors":["#1c0030","#8000ff","#ff5000","#ff7800"],"amount":85,"speed":25,"size":55,"trail":0,"sway":0},{"kind":"twinkle","direction":"down","colors":["#40ff00"],"amount":12,"speed":35,"size":10,"trail":0,"sway":0}],"keyboard":"#8000ff"}"""),
        ("Look: christmas lights", """{"real":"Red, green, gold and blue bulbs glow and fade one by one on a dark green tree.","name":"Christmas lights","background":["#001804"],"layers":[{"kind":"twinkle","direction":"down","colors":["#ff0000","#00ff20","#ffb000","#0040ff"],"amount":80,"speed":22,"size":10,"trail":0,"sway":0}],"keyboard":"#009020"}"""),
        ("Look: lava lamp", """{"real":"Big soft blobs of orange and pink wax slowly melt and rise through deep red.","name":"Lava lamp","background":["#200000"],"layers":[{"kind":"clouds","direction":"up","colors":["#300000","#ff1800","#ff7000","#ff0060"],"amount":100,"speed":18,"size":75,"trail":0,"sway":0}],"keyboard":"#ff0000"}"""),
        ("Look: ocean waves", """{"real":"Deep blue water with turquoise swells rolling past and white foam sparkling on top.","name":"Ocean waves","background":["#001030"],"layers":[{"kind":"waves","direction":"right","colors":["#0020a0","#00a0ff","#00ffd0"],"amount":95,"speed":25,"size":60,"trail":0,"sway":0},{"kind":"twinkle","direction":"down","colors":["#ffffff"],"amount":12,"speed":40,"size":10,"trail":0,"sway":0}],"keyboard":"#0040ff"}"""),
        ("Look: cosy and dim", """{"real":"Low amber light that barely moves, like embers or candles.","name":"Cosy glow","background":["#1c0600"],"layers":[{"kind":"clouds","direction":"right","colors":["#300a00","#803000","#a04808"],"amount":100,"speed":12,"size":70,"trail":0,"sway":0}],"keyboard":"#ff5000"}"""),
        ("Look: our team colours are green and gold", """{"real":"Bold green and gold stripes sweep past.","name":"Green and gold","background":["#002008"],"layers":[{"kind":"waves","direction":"right","colors":["#00c030","#ffb000"],"amount":95,"speed":35,"size":45,"trail":0,"sway":0}],"keyboard":"#00c030"}"""),
    ];

    const string Schema = """
        {"type":"object","additionalProperties":false,"required":["real","name","background","layers","keyboard"],"properties":{
          "real":{"type":"string","minLength":10,"maxLength":220},
          "name":{"type":"string","minLength":2,"maxLength":24},
          "background":{"type":"array","minItems":1,"maxItems":3,"items":{"$ref":"#/$defs/color"}},
          "layers":{"type":"array","minItems":1,"maxItems":3,"items":{"type":"object","additionalProperties":false,
            "required":["kind","direction","colors","amount","speed","size","trail","sway"],"properties":{
              "kind":{"enum":["particles","twinkle","waves","flames","clouds","lightning","pulse","heartbeat","halves"]},
              "direction":{"enum":["down","up","left","right","around","outward"]},
              "colors":{"type":"array","minItems":1,"maxItems":6,"items":{"$ref":"#/$defs/color"}},
              "amount":{"$ref":"#/$defs/level"},"speed":{"$ref":"#/$defs/level"},"size":{"$ref":"#/$defs/level"},"trail":{"$ref":"#/$defs/level"},"sway":{"$ref":"#/$defs/level"}}}},
          "keyboard":{"$ref":"#/$defs/color"}},
         "$defs":{"color":{"type":"string","pattern":"^#[0-9a-f]{6}$"},"level":{"type":"integer","minimum":0,"maximum":100}}}
        """;

    // ---- Reading and writing looks

    public static string Write(Recipe r)
    {
        static JsonArray C(IEnumerable<Rgb> c) => [.. c.Select(x => JsonValue.Create(x.ToString().ToLowerInvariant()))];
        return new JsonObject
        {
            ["name"] = r.Name, ["background"] = C(r.Background),
            ["layers"] = new JsonArray([.. r.Layers.Select(l => new JsonObject
            {
                ["kind"] = l.Kind.ToString().ToLowerInvariant(), ["direction"] = l.Direction.ToString().ToLowerInvariant(), ["colors"] = C(l.Colors),
                ["amount"] = l.Amount, ["speed"] = l.Speed, ["size"] = l.Size, ["trail"] = l.Trail, ["sway"] = l.Sway,
            })]),
            ["keyboard"] = r.Keyboard.ToString().ToLowerInvariant(),
        }.ToJsonString();
    }

    /// <summary>Null when the text isn't a usable look.</summary>
    public static Recipe? Read(string json)
    {
        try
        {
            var o = JsonNode.Parse(json)!.AsObject();
            static Rgb[] C(JsonNode? a) => [.. (a as JsonArray ?? []).Select(x => Rgb.TryParse(x!.GetValue<string>(), out var c) ? c : (Rgb?)null).OfType<Rgb>().Take(6)];
            static int N(JsonNode? n) => Math.Clamp(n?.GetValue<int>() ?? 0, 0, 100);
            var layers = new List<Layer>();
            foreach (var l in (o["layers"] as JsonArray ?? []).Take(4))
                if (Enum.TryParse<LayerKind>(l!["kind"]?.GetValue<string>(), true, out var kind) && C(l["colors"]) is { Length: > 0 } colors)
                    layers.Add(new(kind, colors) { Direction = Enum.TryParse<Heading>(l["direction"]?.GetValue<string>(), true, out var d) ? d : Heading.Down, Amount = N(l["amount"]), Speed = N(l["speed"]), Size = N(l["size"]), Trail = N(l["trail"]), Sway = N(l["sway"]) });
            var name = o["name"]?.GetValue<string>().Trim() ?? "";
            if (layers.Count == 0 || name == "") return null;
            var back = C(o["background"]);
            var r = new Recipe(name, back.Length > 0 ? back : [Rgb.Black], layers);
            return Fit(Rgb.TryParse(o["keyboard"]?.GetValue<string>() ?? "", out var k) ? r with { Keyboard = k } : r);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or NullReferenceException) { return null; }
    }

    /// <summary>Puts right what would not show on real LEDs, whatever the AI said.</summary>
    static Recipe Fit(Recipe r)
    {
        static double Top(Rgb c) => Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0;
        static Rgb Full(Rgb c) => c.Scale(1 / Math.Max(0.004, Top(c)));
        // Pale tints look plain white on LEDs, so they are made stronger. True white stays.
        static Rgb Rich(Rgb c) { var (h, s, v) = c.ToHsv(); return s is > 0.1 and < 0.6 ? Rgb.FromHsv(h, Math.Min(0.65, s * 1.9), v) : c; }
        static double Apart(Rgb a, Rgb b) => Math.Sqrt(Math.Pow(a.R - b.R, 2) + Math.Pow(a.G - b.G, 2) + Math.Pow(a.B - b.B, 2)) / 255;
        static bool Dots(Layer l) => l.Kind is LayerKind.Particles or LayerKind.Twinkle or LayerKind.Lightning or LayerKind.Heartbeat or LayerKind.Halves;
        static bool Covers(Layer l) => l.Kind is LayerKind.Flames or LayerKind.Halves || l.Kind is LayerKind.Clouds or LayerKind.Waves && l.Amount >= 60;
        // Dark dots can't be seen; layers that cover everything go underneath.
        var layers = r.Layers.Select(l => !Dots(l) ? l : l with { Colors = [.. l.Colors.Where(c => Top(c) >= 0.3).DefaultIfEmpty(l.Colors[0]).Select(c => Rich(Top(c) < 0.7 ? Full(c) : c))] }).OrderBy(l => Covers(l) ? 0 : 1).ToList();
        // The keyboard's stand-in for darkness must be a real colour that the moving parts stand out from.
        Rgb[] moving = [.. layers.Where(Dots).SelectMany(l => l.Colors).Select(Full)];
        bool Works(Rgb c) => Top(c) > 0.1 && moving.All(m => Apart(m, Full(c)) > 0.45);
        // Failing the AI's own choice, the nearest colour that works, so a warm look keeps a warm keyboard.
        double lead = moving.FirstOrDefault(m => m.ToHsv().S > 0.3) is { } m0 && m0 != default ? m0.ToHsv().H : 0.63;
        double Far(Rgb c) { double d = Math.Abs(c.ToHsv().H - lead); return Math.Min(d, 1 - d); }
        Rgb[] choices = [r.Keyboard, .. new Rgb[] { new(0, 20, 255), new(130, 0, 255), new(255, 0, 0), new(255, 90, 0), new(0, 255, 60), new(0, 200, 255) }.OrderBy(Far)];
        var pick = choices.Select((c, i) => (c, i)).FirstOrDefault(x => Works(x.c) && (x.i == 0 || x.c.ToHsv().S > 0.5));
        return r with { Layers = layers, Keyboard = Full(pick.c == default ? new Rgb(0, 20, 255) : pick.c) };
    }

    // ---- Windows ends the AI process with ours, even after a crash

    void KeepWithUs(Process p)
    {
        if (_job == 0)
        {
            _job = CreateJobObjectW(0, null);
            var limit = new byte[144]; // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            BitConverter.GetBytes(0x2000).CopyTo(limit, 16); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            SetInformationJobObject(_job, 9, limit, limit.Length);
        }
        AssignProcessToJobObject(_job, p.Handle);
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint CreateJobObjectW(nint security, string? name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(nint job, int kind, byte[] info, int size);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
}
