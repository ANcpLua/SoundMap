using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
namespace SoundMap.Core;
public sealed record SoundPart(string Raw, string Canonical, string Kind, string? SymbolId, int RawStart, int RawLength, string Description, string DescriptionDe, string? CueEn = null, string? CueDe = null);
public sealed class SoundUnit
{
    public string Raw { get; set; } = "";
    public List<SoundPart> Parts { get; } = [];
    public string Kind { get; set; } = "base";
    public string? Stress { get; set; }
    public bool IsNucleus { get; set; }
}
public sealed record CueSegment(string Ipa, string Text, string Status, string[] Instructions, string[] LossNotes, string? Stress);
public sealed record Explanation(string Ipa, string Text, string EvidenceType);
public sealed record RenderedSound(string EngineIpa, List<SoundUnit> Units, List<CueSegment> CueSegments, string Cue, List<Explanation> Explanations, string[] LossNotes, string ReaderLanguage, string GroupingNote, Dictionary<string,string> PackVersions, bool AudioAvailable = false);
public sealed class SoundPipeline(Packs packs)
{
    private readonly string[] keys = packs.Symbols.Keys.OrderByDescending(k=>k.Length).ThenBy(k=>k,StringComparer.Ordinal).ToArray();
    // eSpeak marks a change of language inside its IPA output with the target voice in parentheses, e.g. (en)ɐlˈiːnə(ru). These are not sounds.
    static readonly Regex SwitchMarker=new(@"\G\(([a-z]{2,3}(?:-[a-z0-9]+)?)\)",RegexOptions.Compiled);
    public static string[] LanguageSwitches(string raw)=>Regex.Matches(raw,@"\(([a-z]{2,3}(?:-[a-z0-9]+)?)\)").Select(m=>m.Groups[1].Value).Distinct().ToArray();
    public List<SoundUnit> Parse(string raw, string? sourceProfile = null)
    {
        InputValidation.Validate(raw,false,16384);
        var notation=packs.Documents["engine-notation"].GetProperty("entries").EnumerateArray().Where(e=>e.GetProperty("profile").GetString()==sourceProfile).OrderByDescending(e=>e.GetProperty("symbol").GetString()!.Length).ToArray();
        var parts = new List<SoundPart>();
        for(int offset=0;offset<raw.Length;)
        {
            var marker=SwitchMarker.Match(raw,offset);
            if(marker.Success){var code=marker.Groups[1].Value;parts.Add(new(marker.Value,marker.Value,"switch",null,offset,marker.Length,$"Engine language switch: the following sounds were read with the '{code}' voice, not the selected language.",$"Engine-Sprachwechsel: die folgenden Laute wurden mit der Stimme '{code}' gelesen, nicht mit der gewählten Sprache."));offset+=marker.Length;continue;}
            var special=notation.FirstOrDefault(e=>raw.AsSpan(offset).StartsWith(e.GetProperty("symbol").GetString(),StringComparison.Ordinal));
            if(special.ValueKind!=System.Text.Json.JsonValueKind.Undefined) {
                var token=special.GetProperty("symbol").GetString()!;
                parts.Add(new(token,token,special.GetProperty("kind").GetString()!,null,offset,token.Length,special.GetProperty("description").GetString()!,special.GetProperty("descriptionDe").GetString()!,special.TryGetProperty("cueEn",out var cueEn)?cueEn.GetString():null,special.TryGetProperty("cueDe",out var cueDe)?cueDe.GetString():null));offset+=token.Length;continue;
            }
            var match = keys.FirstOrDefault(k=>raw.AsSpan(offset).StartsWith(k,StringComparison.Ordinal));
            if(match is not null) { Add(match,match,offset,match.Length); offset+=match.Length; continue; }
            var rune=Rune.GetRuneAt(raw,offset); var original=rune.ToString();
            var decomposed=original.Normalize(NormalizationForm.FormD);
            if(decomposed!=original && decomposed.EnumerateRunes().All(r=>packs.Symbols.ContainsKey(r.ToString())))
            {
                bool first=true;
                foreach(var r in decomposed.EnumerateRunes()) { Add(first?original:"",r.ToString(),offset,first?original.Length:0);first=false; }
            }
            else Add(original,original,offset,original.Length);
            offset+=original.Length;
        }
        void Add(string original,string canonical,int start,int length)
        {
            packs.Symbols.TryGetValue(canonical,out var s);
            bool space=canonical.All(char.IsWhiteSpace);
            parts.Add(new(original,canonical,s?.Kind ?? (space?"boundary":"unknown"),s?.Id,start,length,s?.Description ?? (space?"Word/line boundary":"Unsupported unit; preserved verbatim"),s?.DescriptionDe ?? (space?"Wort-/Zeilengrenze":"Nicht unterstützte Einheit; unverändert erhalten")));
        }
        var units=new List<SoundUnit>(); bool tied=false; string? pendingStress=null;
        foreach(var p in parts)
        {
            bool attach=(p.Kind is "modifier" or "tone" or "tie" || tied && p.Kind=="base") && units.Count>0 && units[^1].Kind is "base" or "unknown";
            SoundUnit u;
            if(attach) u=units[^1]; else {u=new(){Kind=p.Kind};units.Add(u);}
            u.Raw+=p.Raw;u.Parts.Add(p);
            if(p.Kind=="stress")pendingStress=p.Canonical;
            if(p.SymbolId is not null && (packs.ById[p.SymbolId].Category=="vowel" || p.Canonical=="̩")) {u.IsNucleus=true;if(pendingStress is not null){u.Stress=pendingStress;pendingStress=null;}}
            if(p.Kind=="boundary" && p.Canonical.Any(char.IsWhiteSpace))pendingStress=null;
            tied=p.Kind=="tie";
        }
        return units;
    }
    // Modifiers that read as a letter when a vowel follows (Russian soft consonants: lʲa -> "lya" / "lja"); elsewhere the mark stays visible.
    static readonly Dictionary<string,(string En,string De)> PreNucleusModifiers=new(){["ʲ"]=("y","j")};
    static readonly HashSet<string> AffricateSeconds=["s","ʃ","ɕ","z","ʒ","ʑ"];
    public RenderedSound Render(string raw,string reader,string? sourceProfile = null)
    {
        InputValidation.Reader(reader);var units=Parse(raw,sourceProfile);var segments=new List<CueSegment>();var explanations=new List<Explanation>();
        for(int i=0;i<units.Count;i++)
        {
            var unit=units[i];bool beforeNucleus=NextSound(units,i)?.IsNucleus==true;
            var cue=new StringBuilder();var instructions=new List<string>();var losses=new List<string>();string status="approximate";
            foreach(var p in unit.Parts)
            {
                string description=reader=="de"?p.DescriptionDe:p.Description;
                if(p.SymbolId is not null)
                {
                    var s=packs.ById[p.SymbolId];var t=s.Reader[reader];instructions.Add(t.Instruction);
                    if(p.Kind=="base")
                    {
                        if(t.Status=="approximate") {cue.Append(t.Cue); losses.AddRange(t.LossNotes);}
                        else {cue.Append('[').Append(p.Canonical).Append(']');status="articulation-only";}
                    }
                    else
                    {
                        if(p.Kind=="modifier" && beforeNucleus && PreNucleusModifiers.TryGetValue(p.Canonical,out var m))cue.Append(reader=="de"?m.De:m.En);else cue.Append(p.Canonical);
                        if(p.Kind is "modifier" or "tone") losses.Add(t.Instruction);
                    }
                }
                else if(p.Kind=="boundary")cue.Append(p.Raw);
                else if(p.Kind=="switch"){instructions.Add(description);status="language-switch";losses.Add(description);}
                else if(p.Kind=="base" && (reader=="de"?p.CueDe:p.CueEn) is {} notationCue){cue.Append(notationCue);instructions.Add(description);losses.Add(description);}
                else {cue.Append('⟦').Append(p.Raw).Append('⟧');instructions.Add(description);status="unsupported";losses.Add(description);}
                if(p.Kind!="boundary") explanations.Add(new(p.Raw.Length>0?p.Raw:p.Canonical,description,"observed-sound"));
            }
            if(unit.Stress is not null) explanations.Add(new(unit.Raw,reader=="de"?(unit.Stress=="ˈ"?"Dieser Lautkern trägt die Hauptbetonung.":"Dieser Lautkern trägt die Nebenbetonung."):(unit.Stress=="ˈ"?"This sound nucleus carries primary stress.":"This sound nucleus carries secondary stress."),"observed-sound"));
            segments.Add(new(unit.Raw,cue.ToString(),status,instructions.Distinct().ToArray(),losses.Distinct().ToArray(),unit.Stress));
        }
        return new(raw,units,segments,Compose(units,segments),explanations,segments.SelectMany(s=>s.LossNotes).Distinct().ToArray(),reader,packs.Documents["reader-rules"].GetProperty("entries")[0].GetProperty("grouping").GetString()!,packs.Versions);
    }
    static SoundUnit? NextSound(List<SoundUnit> units,int i)
    {
        for(int j=i+1;j<units.Count;j++){var k=units[j].Kind;if(k=="stress")continue;if(k=="boundary")return null;return units[j];}
        return null;
    }
    static string FirstBase(SoundUnit u)=>u.Parts.FirstOrDefault(p=>p.Kind=="base")?.Canonical??"";
    // The reading guide shown to the user: per word, cue tokens grouped around each nucleus, hyphen-joined, primary-stressed group upper-cased
    // (ASCII letters only, so IPA fallbacks stay intact). Stress marks and language-switch markers are not printed; the sound list keeps them.
    static string Compose(List<SoundUnit> units,List<CueSegment> segments)
    {
        var text=new StringBuilder();var word=new List<(string Text,bool Nucleus,string? Stress,string Base)>();
        void Flush(){if(word.Count>0)text.Append(ComposeWord(word));word.Clear();}
        for(int i=0;i<units.Count;i++)
        {
            var u=units[i];
            if(u.Kind=="boundary"){Flush();text.Append(segments[i].Text);continue;}
            if(u.Kind is "stress" or "switch")continue;
            word.Add((segments[i].Text,u.IsNucleus,u.Stress,FirstBase(u)));
        }
        Flush();return text.ToString();
    }
    static string ComposeWord(List<(string Text,bool Nucleus,string? Stress,string Base)> word)
    {
        var nuclei=word.Select((w,i)=>(w,i)).Where(x=>x.w.Nucleus).Select(x=>x.i).ToList();
        if(nuclei.Count==0)return string.Concat(word.Select(w=>w.Text));
        var groups=new List<(StringBuilder Text,string? Stress)>{(new StringBuilder(),word[nuclei[0]].Stress)};
        for(int i=0;i<=nuclei[0];i++)groups[^1].Text.Append(word[i].Text);
        for(int n=1;n<nuclei.Count;n++)
        {
            var chunks=new List<string>();
            for(int i=nuclei[n-1]+1;i<nuclei[n];i++)
            {
                bool affricate=i+1<nuclei[n] && word[i].Base is "t" or "d" && AffricateSeconds.Contains(word[i+1].Base);
                chunks.Add(affricate?word[i].Text+word[i+1].Text:word[i].Text);if(affricate)i++;
            }
            int keep=chunks.Count>=2?1:0;
            for(int c=0;c<keep;c++)groups[^1].Text.Append(chunks[c]);
            var next=new StringBuilder();for(int c=keep;c<chunks.Count;c++)next.Append(chunks[c]);next.Append(word[nuclei[n]].Text);
            groups.Add((next,word[nuclei[n]].Stress));
        }
        for(int i=nuclei[^1]+1;i<word.Count;i++)groups[^1].Text.Append(word[i].Text);
        return string.Join("-",groups.Select(g=>g.Stress=="ˈ" && nuclei.Count>1?Upper(g.Text.ToString()):g.Text.ToString()));
    }
    static string Upper(string text)=>string.Concat(text.Select(c=>char.IsAsciiLetter(c)?char.ToUpperInvariant(c):c));
}
