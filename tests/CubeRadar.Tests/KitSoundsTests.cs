using System.Buffers.Binary;
using CubeRadar.Core.Audio;

namespace CubeRadar.Tests;

public class KitSoundsTests
{
    private static short[] Samples(byte[] wav)
    {
        var layout = WavVolume.Find(wav)!.Value;
        var s = new short[layout.DataLength / 2];
        for (var i = 0; i < s.Length; i++) s[i] = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(layout.DataOffset + 2 * i));
        return s;
    }

    public static TheoryData<string, KitSounds.Cue> All()
    {
        var data = new TheoryData<string, KitSounds.Cue>();
        foreach (var style in KitSounds.Styles)
            foreach (var cue in Enum.GetValues<KitSounds.Cue>())
                data.Add(style.Id, cue);
        return data;
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Every_sound_is_a_short_wav_that_starts_and_ends_quietly_and_follows_the_volume(string style, KitSounds.Cue cue)
    {
        var full = KitSounds.Wav(style, cue, 100);
        var s = Samples(full);
        Assert.InRange(s.Length, WavVolume.SampleRate / 20, WavVolume.SampleRate * 3 / 2); // 50 ms – 1.5 s
        Assert.InRange(s.Max(v => Math.Abs((int)v)), 0.69 * short.MaxValue, 0.81 * short.MaxValue);
        Assert.True(Math.Abs((int)s[0]) < 0.05 * short.MaxValue && Math.Abs((int)s[^1]) < 0.05 * short.MaxValue);

        var half = Samples(KitSounds.Wav(style, cue, 50)).Max(v => Math.Abs((int)v));
        Assert.InRange(half, 0.24 * 0.69 * short.MaxValue, 0.26 * 0.81 * short.MaxValue);
        Assert.Equal(full, KitSounds.Wav(style, cue, 100)); // the same every time
    }

    [Fact]
    public void The_styles_differ_and_beep_keeps_the_old_sounds()
    {
        var found = KitSounds.Styles.Select(st => Convert.ToBase64String(KitSounds.Wav(st.Id, KitSounds.Cue.Found, 60))).ToList();
        Assert.Equal(found.Count, found.Distinct().Count());
        Assert.Equal(WavVolume.Beep(60), KitSounds.Wav(KitSounds.Classic, KitSounds.Cue.Found, 60));
        Assert.Equal(WavVolume.Tones([(1320, 55), (0, 35), (1760, 85)], 60), KitSounds.Wav(KitSounds.Classic, KitSounds.Cue.Warn, 60));
    }

    [Fact]
    public void Unknown_styles_fall_back()
    {
        Assert.Equal("marimba", KitSounds.Known(null, "marimba"));
        Assert.Equal("marimba", KitSounds.Known("gong", "marimba"));
        Assert.Equal("drop", KitSounds.Known("drop", "marimba"));
        Assert.Equal(KitSounds.Wav("chime", KitSounds.Cue.Warn, 60), KitSounds.Wav("gong", KitSounds.Cue.Warn, 60));
    }
}
