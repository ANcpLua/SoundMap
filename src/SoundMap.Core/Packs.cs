using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace SoundMap.Core;
public sealed record ReaderTreatment(string Status, string? Cue, string Instruction, string[] LossNotes);
public sealed record Demo(string Profile, string Phonemes, string ExpectedIpa);
public sealed record SoundSymbol(string Id, string Symbol, string Category, string Kind, string Description, string DescriptionDe, Dictionary<string,ReaderTreatment> Reader, string SourceUrl, string SourceRevision, bool AudioAvailable, string AudioStatus, Demo? Demo);
public sealed class Packs
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };
    public FrozenDictionary<string,SoundSymbol> Symbols { get; }
    public FrozenDictionary<string,SoundSymbol> ById { get; }
    public Dictionary<string,JsonElement> Documents { get; } = [];
    public Dictionary<string,string> Versions { get; } = [];
    public Packs(string directory)
    {
        foreach (var name in new[] { "symbols", "alphabets", "reader-rules", "romanization", "engine-notation" })
        {
            var raw = File.ReadAllText(Path.Combine(directory,name+".json"));
            using var doc = JsonDocument.Parse(raw); var root = doc.RootElement;
            if (root.GetProperty("schemaVersion").GetInt32() != 1) throw new SoundMapException("pack-schema", "Unsupported pack schema: " + name, 503);
            foreach(var required in new[]{"contentVersion","sourceUrl","sourceRevision","license","contentHash"})
                if (string.IsNullOrWhiteSpace(root.GetProperty(required).GetString())) throw new SoundMapException("pack-metadata", "Missing pack metadata: " + name,503);
            // Canonical hash: entries serialized as compact Unicode JSON, preserving property order.
            var options = new JsonSerializerOptions { Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            var canonical = JsonSerializer.Serialize(root.GetProperty("entries"),options);
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
            if (hash != root.GetProperty("contentHash").GetString()) throw new SoundMapException("pack-hash", "Pack content hash mismatch: " + name,503);
            Documents[name] = root.Clone(); Versions[name] = root.GetProperty("contentVersion").GetString()! + ":" + hash;
        }
        foreach(var scheme in Documents["romanization"].GetProperty("entries").EnumerateArray())
        {
            if(scheme.GetProperty("beam").GetInt32()!=32 || scheme.GetProperty("cap").GetInt32()!=8) throw new SoundMapException("pack-romanization", "Romanization bounds must remain 32/8.",503);
            var rules=scheme.GetProperty("rules").EnumerateArray().ToArray();var inputs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(rules.Length==0)throw new SoundMapException("pack-romanization", "Romanization rules are empty.",503);
            foreach(var rule in rules)
            {
                var input=rule.GetProperty("input").GetString();
                if(string.IsNullOrEmpty(input) || input.Length>32 || !inputs.Add(input))throw new SoundMapException("pack-romanization", "Empty, oversized or duplicate romanization input.",503);
                var outputs=rule.GetProperty("outputs").EnumerateArray().ToArray();
                if(outputs.Length is <1 or >32)throw new SoundMapException("pack-romanization", "Invalid romanization alternatives.",503);
                foreach(var output in outputs)if(string.IsNullOrEmpty(output.GetProperty("text").GetString()) || output.GetProperty("text").GetString()!.Length>32 || output.GetProperty("cost").GetInt32() is <0 or >100)throw new SoundMapException("pack-romanization", "Invalid romanization output or cost.",503);
            }
        }
        var notationKeys=new HashSet<string>();
        foreach(var entry in Documents["engine-notation"].GetProperty("entries").EnumerateArray())
        {
            var symbol=entry.GetProperty("symbol").GetString();
            if(string.IsNullOrEmpty(symbol)||symbol.Length>32||!notationKeys.Add(entry.GetProperty("profile").GetString()+":"+symbol)||entry.GetProperty("kind").GetString() is not ("base" or "tone" or "modifier")||string.IsNullOrWhiteSpace(entry.GetProperty("description").GetString())||string.IsNullOrWhiteSpace(entry.GetProperty("descriptionDe").GetString()))throw new SoundMapException("pack-notation", "Invalid or duplicate engine notation.",503);
        }
        if(string.IsNullOrWhiteSpace(Documents["reader-rules"].GetProperty("entries")[0].GetProperty("grouping").GetString()))throw new SoundMapException("pack-reader", "Missing grouping convention.",503);
        var symbols = Documents["symbols"].GetProperty("entries").Deserialize<SoundSymbol[]>(Json)!;
        if (symbols.Length == 0 || symbols.Select(s=>s.Symbol).Distinct().Count()!=symbols.Length || symbols.Select(s=>s.Id).Distinct().Count()!=symbols.Length) throw new SoundMapException("pack-symbols", "Empty or duplicate symbol inventory.",503);
        foreach(var symbol in symbols)
        {
            if (string.IsNullOrWhiteSpace(symbol.Description) || string.IsNullOrWhiteSpace(symbol.SourceUrl) || string.IsNullOrEmpty(symbol.Symbol)) throw new SoundMapException("pack-symbol", "Invalid symbol metadata.",503);
            if (symbol.Kind is not ("base" or "modifier" or "tie" or "stress" or "boundary" or "tone")) throw new SoundMapException("pack-kind", "Invalid sound kind.",503);
            foreach(var reader in new[]{"en","de"})
                if (!symbol.Reader.TryGetValue(reader,out var treatment) || treatment.Status is not ("approximate" or "articulation-only") || string.IsNullOrWhiteSpace(treatment.Instruction) || (treatment.Status=="approximate" && string.IsNullOrWhiteSpace(treatment.Cue))) throw new SoundMapException("pack-reader", "Missing reader treatment.",503);
            if (symbol.AudioAvailable && (symbol.Demo is null || symbol.Demo.Phonemes.Any(c=>!(char.IsAsciiLetterOrDigit(c) || "@_:;!#%+-'. ".Contains(c))))) throw new SoundMapException("pack-demo", "Invalid trusted demonstration.",503);
        }
        Symbols = symbols.ToFrozenDictionary(s=>s.Symbol); ById = symbols.ToFrozenDictionary(s=>s.Id);
        foreach(var alphabet in Documents["alphabets"].GetProperty("entries").EnumerateArray())
        {
            var entries=alphabet.GetProperty("entries").EnumerateArray().ToArray();
            if(entries.Select(e=>e.GetProperty("id").GetString()).Distinct().Count()!=entries.Length) throw new SoundMapException("pack-alphabet", "Duplicate alphabet identities.",503);
            foreach(var entry in entries)
            {
                foreach(var key in new[]{"id","letter","letterName","contextualNotes","sourceUrl"})if(string.IsNullOrWhiteSpace(entry.GetProperty(key).GetString()))throw new SoundMapException("pack-alphabet", "Missing alphabet metadata.",503);
                if(entry.GetProperty("caseForms").GetArrayLength()==0)throw new SoundMapException("pack-alphabet", "Missing case forms.",503);
                foreach(var value in entry.GetProperty("soundRoles").EnumerateArray())if(string.IsNullOrWhiteSpace(value.GetString()))throw new SoundMapException("pack-alphabet", "Invalid sound role.",503);
            }
            foreach(var entry in entries) foreach(var id in entry.GetProperty("linkedIpa").EnumerateArray()) if(!ById.ContainsKey(id.GetString()!)) throw new SoundMapException("pack-alphabet", "Unresolved IPA link.",503);
        }
    }
    public JsonElement Alphabet(string profile) => Documents["alphabets"].GetProperty("entries").EnumerateArray().FirstOrDefault(e=>e.GetProperty("id").GetString()==profile) is var result && result.ValueKind!=JsonValueKind.Undefined ? result : throw new SoundMapException("source-profile", "Unknown alphabet profile.");
}
