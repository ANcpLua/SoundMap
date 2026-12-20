using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.Json;
using SoundMap.Core;
namespace SoundMap.Engine;

// Piper (neural, offline, CPU) provides whole-text playback for profiles that have a pinned voice. eSpeak NG remains
// the phonetic analyzer and the fallback voice; Piper never produces IPA. Voices are ONNX files next to their .json
// metadata in the voice directory; both are pinned by SHA-256 in scripts/piper-setup.sh and the Dockerfile.
public sealed record PiperVoice(string Name, string Quality, string License);
public sealed class PiperEngine(string? executable = null, string? voiceDirectory = null)
{
    public static readonly FrozenDictionary<string, PiperVoice> Voices = new Dictionary<string, PiperVoice> {
        ["ru"] = new("ru_RU-dmitri-medium", "medium", "CC0 dataset (NabuCasa voice-datasets)"),
        ["tr"] = new("tr_TR-fahrettin-medium", "medium", "CC0 dataset (NabuCasa voice-datasets)") }.ToFrozenDictionary();
    // Piper's natural rate for these voices is close to 160 words per minute; the API speed is mapped onto length_scale.
    public const int NaturalSpeed = 160;
    private readonly string path = executable ?? Environment.GetEnvironmentVariable("SOUNDMAP_PIPER") ?? (File.Exists("/opt/piper/piper") ? "/opt/piper/piper" : EngineProcess.FindUpwards(".tools/piper/venv/bin/piper") ?? "/opt/piper/piper");
    private readonly string voices = voiceDirectory ?? Environment.GetEnvironmentVariable("SOUNDMAP_PIPER_VOICES") ?? (Directory.Exists("/opt/piper/voices") ? "/opt/piper/voices" : EngineProcess.FindUpwards(".tools/piper/voices") ?? "/opt/piper/voices");
    private readonly SemaphoreSlim slots = new(2);
    private readonly Dictionary<string, int> sampleRates = [];
    public Dictionary<string, bool> Available { get; } = Voices.Keys.ToDictionary(k => k, _ => false);
    public string? Failure { get; private set; }
    public string Executable => path;
    public Task Initialize(CancellationToken ct = default)
    {
        if (!File.Exists(path)) { Failure = "Piper is not installed; eSpeak NG voices are used for playback. Run scripts/piper-setup.sh."; return Task.CompletedTask; }
        foreach (var (profile, voice) in Voices)
        {
            try
            {
                var model = Path.Combine(voices, voice.Name + ".onnx"); var meta = Path.Combine(voices, voice.Name + ".onnx.json");
                if (!File.Exists(model) || !File.Exists(meta)) continue;
                using var json = JsonDocument.Parse(File.ReadAllText(meta));
                int rate = json.RootElement.GetProperty("audio").GetProperty("sample_rate").GetInt32();
                if (rate is < 8000 or > 48000) continue;
                sampleRates[profile] = rate; Available[profile] = true;
            }
            catch (Exception e) when (e is JsonException or IOException or KeyNotFoundException) { Available[profile] = false; }
        }
        if (Available.Values.All(v => !v)) Failure = "No Piper voice files were found; eSpeak NG voices are used for playback.";
        return Task.CompletedTask;
    }
    public bool Supports(string? profile) => profile is not null && Available.TryGetValue(profile, out var ok) && ok;
    public async Task<byte[]> Audio(string text, string profile, int speed = 175, CancellationToken ct = default)
    {
        var normalized = InputValidation.Validate(text);
        if (speed is < 80 or > 300) throw new SoundMapException("audio-speed", "Speed must be between 80 and 300 words per minute.");
        if (!Supports(profile)) throw new SoundMapException("voice-unavailable", Failure ?? "No Piper voice is installed for this profile.", 503);
        var voice = Voices[profile];
        double lengthScale = Math.Clamp((double)NaturalSpeed / speed, 0.5, 2.2);
        var output = await EngineProcess.Run(path, "Piper", ["-m", Path.Combine(voices, voice.Name + ".onnx"), "--output_raw", "--length_scale", lengthScale.ToString("0.###", CultureInfo.InvariantCulture), "--sentence_silence", "0.2"], normalized + "\n", slots, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(28), 32 * 1024 * 1024, ct);
        if (output.Bytes.Length < 2) throw new SoundMapException("empty-engine-output", "Piper returned no audio.", 502);
        var wav = Pcm16ToWav(output.Bytes, sampleRates[profile]);
        Wave.Validate(wav);
        return wav;
    }
    // Piper writes raw signed 16-bit little-endian mono PCM at the voice's sample rate; wrap it in a canonical 44-byte RIFF header.
    public static byte[] Pcm16ToWav(byte[] pcm, int sampleRate)
    {
        int payload = pcm.Length - pcm.Length % 2;
        var wav = new byte[44 + payload]; var span = wav.AsSpan();
        Encoding.ASCII.GetBytes("RIFF", span); BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(36 + payload)); Encoding.ASCII.GetBytes("WAVE", span[8..]);
        Encoding.ASCII.GetBytes("fmt ", span[12..]); BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16); BinaryPrimitives.WriteUInt16LittleEndian(span[20..], 1); BinaryPrimitives.WriteUInt16LittleEndian(span[22..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)sampleRate); BinaryPrimitives.WriteUInt32LittleEndian(span[28..], (uint)(sampleRate * 2)); BinaryPrimitives.WriteUInt16LittleEndian(span[32..], 2); BinaryPrimitives.WriteUInt16LittleEndian(span[34..], 16);
        Encoding.ASCII.GetBytes("data", span[36..]); BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)payload);
        pcm.AsSpan(0, payload).CopyTo(span[44..]);
        return wav;
    }
}
