using System.Collections.Frozen;
using System.Diagnostics;
using System.Text;
using SoundMap.Core;
namespace SoundMap.Engine;

public sealed record EngineOutput(byte[] Bytes, double DurationMs);
public sealed class EspeakEngine(string? executable = null)
{
    public static readonly FrozenDictionary<string, string> Voices = new Dictionary<string, string> { ["ru"]="ru", ["en-US"]="en-us", ["de-DE"]="de", ["ar"]="ar", ["zh-CN"]="cmn", ["tr"]="tr", ["sr-Latn"]="sr" }.ToFrozenDictionary();
    private readonly string path = executable ?? Environment.GetEnvironmentVariable("SOUNDMAP_ESPEAK") ?? "/opt/homebrew/bin/espeak-ng";
    private readonly SemaphoreSlim slots = new(2);
    public string Version { get; private set; } = "unavailable";
    public Dictionary<string, bool> Available { get; } = Voices.Keys.ToDictionary(k => k, _ => false);
    public string? Failure { get; private set; }
    public async Task Initialize(CancellationToken ct = default)
    {
        try
        {
            var version = await Run(["--version"], "", ct);
            Version = Encoding.UTF8.GetString(version.Bytes).Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(Version,@"text-to-speech:\s+1\.52\.0(?:\s|$)")) throw new SoundMapException("engine-version", "Install the pinned eSpeak NG 1.52.0 release.", 503);
            foreach (var (profile, voice) in Voices)
            {
                try { var result = await Run(["--voices=" + voice], "", ct); Available[profile] = Encoding.UTF8.GetString(result.Bytes).Split('\n').Skip(1).Any(l => !string.IsNullOrWhiteSpace(l)); }
                catch (SoundMapException) { Available[profile] = false; }
            }
        }
        catch (Exception e) when (e is SoundMapException or System.ComponentModel.Win32Exception) { Failure = e.Message; }
    }
    public string Voice(string profile)
    {
        if (string.IsNullOrEmpty(profile) || !Voices.TryGetValue(profile, out var voice)) throw new SoundMapException("source-profile", "Choose a supported source language.");
        if (!Available[profile]) throw new SoundMapException("engine-unavailable", Failure ?? "This engine voice is unavailable. Explorers and saved results still work.", 503);
        return voice;
    }
    public async Task<(string Ipa, double DurationMs)> Analyze(string text, string profile, CancellationToken ct = default)
    {
        var normalized = InputValidation.Validate(text);
        var output = await Run(["-b", "1", "-q", "-v", Voice(profile), "--ipa", "--stdin"], normalized + "\n", ct);
        var ipa = new UTF8Encoding(false, true).GetString(output.Bytes);
        if (string.IsNullOrWhiteSpace(ipa)) throw new SoundMapException("empty-engine-output", "The engine returned no pronunciation.", 502);
        return (ipa, output.DurationMs);
    }
    public async Task<byte[]> Audio(string text, string profile, int speed = 175, CancellationToken ct = default)
    {
        var normalized = InputValidation.Validate(text);
        if (speed is < 80 or > 300) throw new SoundMapException("audio-speed", "Speed must be between 80 and 300 words per minute.");
        return await Synthesize(normalized + "\n", Voice(profile), speed, ct);
    }
    public async Task<byte[]> Demonstrate(string trustedPhonemes, string profile, CancellationToken ct = default) => await Synthesize("[[" + trustedPhonemes + "]]\n", Voice(profile), 130, ct);
    private async Task<byte[]> Synthesize(string text, string voice, int speed, CancellationToken ct)
    {
        var output = await Run(["-b", "1", "-v", voice, "-s", speed.ToString(System.Globalization.CultureInfo.InvariantCulture), "--stdout", "--stdin"], text, ct);
        Wave.Validate(output.Bytes);
        return Wave.ForBrowser(output.Bytes);
    }
    public Task<EngineOutput> Run(IReadOnlyList<string> arguments, string input, CancellationToken ct = default) =>
        EngineProcess.Run(path, "eSpeak NG", arguments, input, slots, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(12), 16 * 1024 * 1024, ct);
}
public static class Wave
{
    public static byte[] ForBrowser(byte[] data)
    {
        Validate(data);var result=(byte[])data.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4),(uint)result.Length-8);
        for(int pos=12;pos+8<=result.Length;){uint length=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(result.AsSpan(pos+4));if(Encoding.ASCII.GetString(result,pos,4)=="data"){if(length>=0x7fff0000)System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(pos+4),(uint)(result.Length-pos-8));break;}pos+=8+(int)length+((int)length&1);}
        return result;
    }
    public static void Validate(byte[] data)
    {
        void Fail() => throw new SoundMapException("invalid-wave", "The engine did not produce a nonempty PCM WAV stream.", 502);
        if (data.Length < 44 || Encoding.ASCII.GetString(data,0,4) != "RIFF" || Encoding.ASCII.GetString(data,8,4) != "WAVE") Fail();
        uint riffLength=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4));
        if(riffLength<0x7fff0000 && riffLength!=data.Length-8) Fail();
        bool format = false, payload = false; int blockAlign = 0;
        for (int pos = 12; pos + 8 <= data.Length;)
        {
            string id = Encoding.ASCII.GetString(data,pos,4); uint length = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos+4)); pos += 8;
            if (id == "fmt ")
            {
                if (length < 16 || length > data.Length-pos) { Fail(); return; }
                var s = data.AsSpan(pos);
                blockAlign = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(s[12..]);
                var channels=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(s[2..]);var rate=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(s[4..]);var bits=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(s[14..]);var byteRate=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(s[8..]);
                format = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(s) == 1 && channels>0 && rate>0 && bits is 8 or 16 or 24 or 32 && blockAlign==channels*(bits/8) && byteRate==(long)rate*blockAlign;
            }
            if (id == "data")
            {
                int remaining = data.Length-pos;
                bool sentinel = length is 0x7ffff000 or 0x7ffff024 or 0xffffffff || length >= 0x7fff0000;
                if (!sentinel && length > remaining) { Fail(); return; }
                long actual = sentinel ? remaining : length;
                payload = format && actual >= blockAlign && actual % blockAlign == 0; break;
            }
            if (length > data.Length-pos) { Fail(); return; }
            pos += checked((int)length + ((int)length & 1));
        }
        if (!format || !payload) Fail();
    }
}
