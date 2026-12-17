namespace CubeRadar.Core.Audio;

/// <summary>
/// The kit's built-in sounds. The old ones were flat sine beeps at 1.2–1.8 kHz, where the ear is most sensitive, so they
/// were piercing; these are struck, plucked or dropping tones that die away, mostly below 1 kHz. Every style has three
/// cues: a new cube, the warning before Bloodlust runs out (short, it must not ring into the next one) and the lower
/// note at five Insignia. <see cref="Classic"/> keeps the old beeps. Same style, cue and volume: same bytes.
/// </summary>
public static class KitSounds
{
    public enum Cue { Found, Warn, Low }

    public sealed record Style(string Id, string Name);

    public const string Classic = "beep";

    public static readonly IReadOnlyList<Style> Styles =
    [
        new("chime", "Soft chime"),
        new("marimba", "Marimba"),
        new("drop", "Water drop"),
        new("pluck", "Plucked string"),
        new(Classic, "Classic beep"),
    ];

    /// <summary>The peak at 100 %. Higher than the beep's 0.7: these sounds die away, so they carry far less energy.</summary>
    private const double Peak = 0.8;

    /// <summary><paramref name="id"/> if it is a style, else <paramref name="fallback"/> (settings of an older kit have none).</summary>
    public static string Known(string? id, string fallback) => Styles.Any(s => s.Id == id) ? id! : fallback;

    /// <summary>The cue in that style (an unknown style: the first one) at a volume of 0–100 %, as a 16-bit mono WAV.</summary>
    public static byte[] Wav(string? style, Cue cue, int volumePct) => Known(style, Styles[0].Id) switch
    {
        Classic => cue switch
        {
            Cue.Found => WavVolume.Beep(volumePct),
            Cue.Warn => WavVolume.Tones([(1320, 55), (0, 35), (1760, 85)], volumePct),
            _ => WavVolume.Tones([(660, 110)], volumePct),
        },
        "marimba" => Marimba(cue).ToWav(volumePct),
        "drop" => Drop(cue).ToWav(volumePct),
        "pluck" => Pluck(cue).ToWav(volumePct),
        _ => Chime(cue).ToWav(volumePct),
    };

    // note frequencies
    private const double E4 = 329.63, A4 = 440.00, C5 = 523.25, D5 = 587.33, E5 = 659.26, G5 = 783.99, A5 = 880.00, C6 = 1046.50;

    /// <summary>A soft bell: the octave and the twelfth above it fade faster than the note itself.</summary>
    private static Mix Chime(Cue cue)
    {
        static (double, double, double)[] Bell(double decay) =>
            [(1, 1.0, decay), (2.0, 0.28, decay * 0.55), (3.0, 0.10, decay * 0.3), (4.16, 0.05, decay * 0.15)];
        return cue switch
        {
            Cue.Found => new Mix(1400).Strike(0, G5, 4, Bell(0.4)).Strike(130, C6, 4, Bell(0.4)),
            Cue.Warn => new Mix(650).Strike(0, E5, 3, Bell(0.18)).Strike(90, A5, 3, Bell(0.18)),
            _ => new Mix(1000).Strike(0, C5, 4, Bell(0.3)),
        };
    }

    /// <summary>A wooden bar: the overtone near four times the note gives the knock and is gone after a few ms.</summary>
    private static Mix Marimba(Cue cue)
    {
        static (double, double, double)[] Bar(double decay) =>
            [(1, 1.0, decay), (3.93, 0.30, decay * 0.22), (9.2, 0.08, decay * 0.06)];
        return cue switch
        {
            Cue.Found => new Mix(900).Strike(0, C5, 1, Bar(0.2)).Strike(85, E5, 1, Bar(0.2)).Strike(170, G5, 1, Bar(0.2)),
            Cue.Warn => new Mix(550).Strike(0, G5, 1, Bar(0.13)).Strike(85, C6, 1, Bar(0.13)),
            _ => new Mix(800).Strike(0, C5, 1, Bar(0.25)),
        };
    }

    /// <summary>Drops into water: a pure tone that slides up quickly and is over in a moment.</summary>
    private static Mix Drop(Cue cue) => cue switch
    {
        Cue.Found => new Mix(420).Drop(0, 450, 1100, 55, 0.045).Drop(120, 650, 1600, 50, 0.045),
        Cue.Warn => new Mix(320).Drop(0, 600, 1400, 40, 0.035).Drop(90, 600, 1400, 40, 0.035),
        _ => new Mix(480).Drop(0, 260, 620, 70, 0.07),
    };

    /// <summary>A plucked string (Karplus–Strong), started soft so it sounds warm, not like a harpsichord.</summary>
    private static Mix Pluck(Cue cue) => cue switch
    {
        Cue.Found => new Mix(1200).Pluck(0, A4, 0.5, 1).Pluck(120, E5, 0.5, 2),
        Cue.Warn => new Mix(600).Pluck(0, D5, 0.25, 3).Pluck(85, A5, 0.25, 4),
        _ => new Mix(900).Pluck(0, E4, 0.45, 5),
    };

    /// <summary>Notes added up in a buffer, then brought to the volume's peak.</summary>
    private sealed class Mix(int ms)
    {
        private const double Rate = WavVolume.SampleRate;
        private readonly double[] _s = new double[WavVolume.SampleRate * ms / 1000];

        private int At(int ms) => (int)(Rate * ms / 1000);

        /// <summary>A struck note: partials (multiple of <paramref name="hz"/>, level, decay time in s) with a soft attack.</summary>
        public Mix Strike(int atMs, double hz, double attackMs, params (double Ratio, double Level, double Decay)[] partials)
        {
            var start = At(atMs);
            var attack = Rate * attackMs / 1000;
            for (var i = 0; start + i < _s.Length; i++)
            {
                var t = i / Rate;
                var rise = Math.Sin(Math.PI / 2 * Math.Min(1.0, i / attack));
                var v = 0.0;
                foreach (var (ratio, level, decay) in partials)
                    if (ratio * hz < Rate / 2) v += level * Math.Exp(-t / decay) * Math.Sin(2 * Math.PI * ratio * hz * t);
                _s[start + i] += rise * rise * v;
            }
            return this;
        }

        /// <summary>A tone sliding from <paramref name="fromHz"/> to <paramref name="toHz"/> in <paramref name="slideMs"/>,
        /// fading with the time constant <paramref name="decay"/> (s).</summary>
        public Mix Drop(int atMs, double fromHz, double toHz, double slideMs, double decay)
        {
            var start = At(atMs);
            var phase = 0.0;
            var attack = Rate * 0.0015;
            for (var i = 0; start + i < _s.Length; i++)
            {
                var t = i / Rate;
                var hz = fromHz * Math.Pow(toHz / fromHz, Math.Min(1.0, t * 1000 / slideMs));
                phase += 2 * Math.PI * hz / Rate;
                var rise = Math.Sin(Math.PI / 2 * Math.Min(1.0, i / attack));
                _s[start + i] += rise * rise * Math.Exp(-t / decay) * Math.Sin(phase);
            }
            return this;
        }

        /// <summary>A plucked string at <paramref name="hz"/>, down to a third after <paramref name="decay"/> s;
        /// <paramref name="seed"/> fixes the noise it starts from.</summary>
        public Mix Pluck(int atMs, double hz, double decay, int seed)
        {
            var start = At(atMs);
            var n = Math.Max(2, (int)Math.Round(Rate / hz - 0.5)); // the averaging adds half a sample of delay
            var line = new double[n];
            var random = new Random(seed);
            // a string pulled aside at a quarter of its length (harmonics fall off fast: warm) and a little noise for life;
            // pure noise, the textbook start, scratches
            for (var i = 0; i < n; i++)
            {
                var x = i / (double)n;
                line[i] = (x < 0.25 ? x / 0.25 : (1 - x) / 0.75) + 0.15 * (random.NextDouble() * 2 - 1);
            }
            for (var pass = 0; pass < 4; pass++)
                for (var i = 0; i < n; i++) line[i] = 0.5 * (line[i] + line[(i + 1) % n]);
            var mean = line.Average();
            for (var i = 0; i < n; i++) line[i] -= mean;
            var loss = Math.Exp(-1 / (hz * decay));
            var rise = Rate * 0.002;
            for (int i = 0, k = 0; start + i < _s.Length; i++, k = (k + 1) % n)
            {
                var now = line[k];
                _s[start + i] += now * Math.Min(1.0, i / rise);
                line[k] = loss * 0.5 * (now + line[(k + 1) % n]);
            }
            return this;
        }

        /// <summary>Peak at <see cref="Peak"/> times the volume's gain, the last 50 ms faded out.</summary>
        public byte[] ToWav(int volumePct)
        {
            var peak = _s.Max(Math.Abs);
            var scale = peak > 0 ? WavVolume.Gain(volumePct) * Peak * short.MaxValue / peak : 0;
            var fade = Rate * 0.05;
            var samples = new short[_s.Length];
            for (var i = 0; i < _s.Length; i++)
                samples[i] = (short)Math.Round(_s[i] * scale * Math.Min(1.0, (_s.Length - 1 - i) / fade));
            return WavVolume.FromSamples(samples);
        }
    }
}
