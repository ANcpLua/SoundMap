using System.Text.Json;
namespace SoundMap.Core;
public sealed record Candidate(string Text,int Cost);
public sealed record Candidates(List<Candidate> Items,bool Truncated);
public sealed class Romanization(Packs packs)
{
    // True when the text is something the Russian romanizer can consume: at least one letter, and only basic Latin letters, spaces, hyphens and sign apostrophes/quotes.
    public static bool IsRomanizedInput(string text)=>text.Any(char.IsLetter) && text.All(c=>c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or '-' or '\'' or '"' || char.IsWhiteSpace(c));
    public Candidates Generate(string text,string? scheme)
    {
        var normalized=InputValidation.Validate(text);
        var pack=packs.Documents["romanization"].GetProperty("entries").EnumerateArray().FirstOrDefault(p=>p.GetProperty("id").GetString()==scheme);
        if(pack.ValueKind==JsonValueKind.Undefined)throw new SoundMapException("romanization-scheme","Select the English-oriented or German-oriented Russian scheme.");
        var rules=pack.GetProperty("rules").EnumerateArray().OrderByDescending(r=>r.GetProperty("input").GetString()!.Length).ToArray();
        List<Candidate> beam=[new("",0)];bool truncated=false;bool allCaps=normalized.Where(char.IsLetter).All(char.IsUpper);
        for(int offset=0;offset<normalized.Length;)
        {
            var rule=rules.FirstOrDefault(r=>normalized.AsSpan(offset).StartsWith(r.GetProperty("input").GetString(),StringComparison.OrdinalIgnoreCase));
            List<Candidate> additions=[];int length;
            if(rule.ValueKind==JsonValueKind.Undefined)
            {
                char c=normalized[offset];if(!char.IsWhiteSpace(c) && c!='-')throw new SoundMapException("romanization-character","This romanization scheme accepts Latin letters, spaces, hyphens and sign apostrophes. Edit Cyrillic in original-script mode.");
                length=1;additions.Add(new(c.ToString(),0));
            }
            else
            {
                length=rule.GetProperty("input").GetString()!.Length;bool upper=char.IsUpper(normalized[offset]);
                foreach(var output in rule.GetProperty("outputs").EnumerateArray())
                {
                    string value=output.GetProperty("text").GetString()!;
                    if(upper)value=allCaps?value.ToUpperInvariant():char.ToUpperInvariant(value[0])+value[1..];
                    additions.Add(new(value,output.GetProperty("cost").GetInt32()));
                }
            }
            var next=beam.SelectMany(b=>additions.Select(a=>new Candidate(b.Text+a.Text,b.Cost+a.Cost))).GroupBy(c=>c.Text).Select(g=>g.MinBy(c=>c.Cost)!).OrderBy(c=>c.Cost).ThenBy(c=>c.Text,StringComparer.Ordinal).ToList();
            if(next.Count>32)truncated=true;beam=next.Take(32).ToList();offset+=length;
        }
        if(beam.Count>8)truncated=true;
        return new(beam.Take(8).ToList(),truncated);
    }
}
