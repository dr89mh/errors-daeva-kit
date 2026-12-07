using CubeRadar.Core.Capture;
using CubeRadar.Core.Dump;
using CubeRadar.Core.Protocol;
using DpsMeter.Protocol;

namespace DpsMeter.App;

/// <summary><c>DpsMeter frameprobe &lt;file&gt;</c> (hidden): what the party and ping frames of a recording say.</summary>
public static class FrameProbeCommand
{
    public static int Run(string[] args, TextWriter w)
    {
        if (args.Length < 1) return 2;
        var events = new List<GameEvent>();
        var counts = new Dictionary<string, int>();
        var players = new Dictionary<uint, string>();
        uint self = 0;
        var party = new Dictionary<uint, (int N, bool Force, long Max)>();
        var pongs = new List<(long T, long Echo)>();
        var hpLines = 0;
        using var session = new DumpSession(OpcodeBook.Empty, new DumpOptions { WriteHeartbeats = false }, jsonlPath: null);
        session.Tap = (GameFlow flow, in FrameMeta meta, ReadOnlySpan<byte> body) =>
        {
            events.Clear();
            CombatDecoder.Decode(meta.Opcode, body, flow.TimeMs, events);
            var kind = Op.KindOf(meta.Opcode);
            if (kind is Frame.PartyHp or Frame.ForceHp or Frame.Pong)
            {
                var key = $"{kind} {(events.Count > 0 ? "ok" : "rejected")}";
                counts[key] = counts.GetValueOrDefault(key) + 1;
                if (events.Count == 0 && counts[key] <= 5) w.WriteLine($"?? {kind} [{body.Length}] {Wire.Hex(body, 80)}");
            }
            foreach (var e in events)
                switch (e)
                {
                    case PlayerEvent p: players[p.Entity] = p.Name; break;
                    case SelfEvent s: self = s.Entity; break;
                    case MemberEvent m:
                        var cur = party.GetValueOrDefault(m.Entity);
                        party[m.Entity] = (cur.N + 1, cur.Force || m.Force, Math.Max(cur.Max, m.HpMax));
                        break;
                    case PongEvent p: pongs.Add((p.TimeMs, p.Echoed)); break;
                }
            // --hp: HP frames of the party next to each other (which one is right for players)
            if (args.Contains("--hp") && hpLines < 400)
                foreach (var e in events)
                    if (e is HpEvent h && party.ContainsKey(h.Entity) || e is MemberEvent)
                    {
                        hpLines++;
                        var raw = e is HpEvent ? " " + Wire.Hex(body, 40) : "";
                        w.WriteLine($"{e.TimeMs % 1_000_000,8} {e}{raw}");
                    }
        };
        CaptureFileSource.ReadAll(args[0], raw => session.OnPacket(raw, "replay"));
        foreach (var (k, v) in counts.OrderBy(kv => kv.Key)) w.WriteLine($"{k,-20} {v,8:#,0}");
        w.WriteLine($"self {self}, members {party.Count}");
        foreach (var (id, p) in party.OrderByDescending(kv => kv.Value.N).Take(20))
            w.WriteLine($"  {id,8} {(players.ContainsKey(id) ? "player" : "?"),-7} {(id == self ? "SELF" : ""),-4} ×{p.N,-6} {(p.Force ? "force" : "party")} max {p.Max}");
        foreach (var p in pongs.Take(5).Concat(pongs.TakeLast(3)))
            w.WriteLine($"  pong t={p.T} echo={p.Echo} echo-16777216000={p.Echo - 16_777_216_000L} echo-net={p.Echo - 62_135_596_800_000L}");
        if (pongs.Count > 1)
        {
            // client clock rate check: echo deltas against capture deltas
            var a = pongs[0];
            var z = pongs[^1];
            w.WriteLine($"pongs {pongs.Count}, capture span {(z.T - a.T) / 1000.0:0.0}s, echo span {(z.Echo - a.Echo) / 1000.0:0.0}s");
        }
        return 0;
    }
}
