using System.Text;
namespace SoundMap.Core;
public sealed class SoundMapException(string code, string message, int status = 400) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}
public static class InputValidation
{
    public static string Validate(string? text, bool ordinary = true, int maximumScalars = 200)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new SoundMapException("empty-input", "Enter 1–200 Unicode characters.");
        int count = 0;
        for (int i = 0; i < text.Length;)
        {
            if (!Rune.TryGetRuneAt(text, i, out var r)) throw new SoundMapException("invalid-unicode", "Malformed Unicode is not accepted.");
            if (Rune.IsControl(r) && r.Value != 10 && r.Value != 13 && r.Value != 9) throw new SoundMapException("control-character", "Control characters are not accepted.");
            if (r.Value is >= 0x202A and <= 0x202E or >= 0x2066 and <= 0x2069) throw new SoundMapException("control-character", "Directional control characters are not accepted; direction is set by the interface.");
            count++; i += r.Utf16SequenceLength;
        }
        if (count > maximumScalars || Encoding.UTF8.GetByteCount(text) > maximumScalars * 20 + 96) throw new SoundMapException("input-limit", "Use at most 200 Unicode characters and 4 KiB.");
        if (ordinary && (text.Contains("[[") || text.Contains("]]"))) throw new SoundMapException("reserved-syntax", "Engine phoneme control syntax is not allowed in ordinary text.");
        return text.Normalize(NormalizationForm.FormC);
    }
    public static string Reader(string? reader) => reader is "en" or "de" ? reader : throw new SoundMapException("reader-profile", "Choose English or German reading cues.");
}
