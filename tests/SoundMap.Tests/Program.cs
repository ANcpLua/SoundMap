using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using SoundMap.Core;
using SoundMap.Engine;
var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
var evidence=Path.Combine(root,"tests/evidence");Directory.CreateDirectory(evidence);
var reports=new List<object>();int failed=0,passed=0;
void Check(string name,Action check){try{check();passed++;reports.Add(new{name,status="PASS"});Console.WriteLine("PASS "+name);}catch(Exception e){failed++;reports.Add(new{name,status="FAIL",detail=e.ToString()});Console.WriteLine("FAIL "+name+": "+e.Message);}}
void Assert(bool condition,string message="Assertion failed"){if(!condition)throw new Exception(message);}
void Throws(Action action,string? code=null){try{action();throw new Exception("Expected rejection");}catch(SoundMapException e){if(code is not null)Assert(e.Code==code,$"Expected {code}, got {e.Code}");}}
async Task CheckAsync(string name,Func<Task> check){try{await check();passed++;reports.Add(new{name,status="PASS"});Console.WriteLine("PASS "+name);}catch(Exception e){failed++;reports.Add(new{name,status="FAIL",detail=e.ToString()});Console.WriteLine("FAIL "+name+": "+e.Message);}}
var packs=new Packs(Path.Combine(root,"data"));var pipeline=new SoundPipeline(packs);var roman=new Romanization(packs);
Check("AC-03 lossless IPA modifiers, ties, tones, unknowns and decomposition",()=>{
 foreach(var raw in new[]{"lʲ t͡ʃ ã n̪ ˈaː n̩ ˥˩ ☃","ã é ŋ̊","ˌa.bˈiˑ ‖ a‿b","a\n b\tθ","😀","a᷄ n͜d a˞"}){
 var units=pipeline.Parse(raw);Assert(string.Concat(units.Select(u=>u.Raw))==raw);Assert(units.SelectMany(u=>u.Parts).Where(p=>p.RawLength>0).All(p=>raw.Substring(p.RawStart,p.RawLength)==p.Raw));
 foreach(var reader in new[]{"en","de"}){var rendered=pipeline.Render(raw,reader);Assert(rendered.CueSegments.Count==units.Count);Assert(rendered.CueSegments.All(s=>s.Text.Length>0));}
 }
 // Engine language-switch markers are parsed as their own unit kind: lossless, no double brackets, not a sound tile.
 var switched=pipeline.Parse("(en)kˈat(ru)");Assert(switched[0].Kind=="switch" && switched[0].Raw=="(en)" && switched[^1].Raw=="(ru)","switch markers are units");Assert(string.Concat(switched.Select(u=>u.Raw))=="(en)kˈat(ru)","lossless with markers");
 foreach(var reader in new[]{"en","de"}){var sw=pipeline.Render("(en)kˈat(ru)",reader);Assert(!sw.Cue.Contains('⟦') && sw.CueSegments.Count(s=>s.Status=="language-switch")==2 && sw.CueSegments.Where(s=>s.Status=="language-switch").All(s=>s.Text.Length==0),"switch markers leave no cue text");Assert(sw.CueSegments.All(s=>s.Status!="unsupported"));}
 Assert(SoundPipeline.LanguageSwitches("(en)a(ru) b (en-us)c").SequenceEqual(["en","ru","en-us"]) && SoundPipeline.LanguageSwitches("abc").Length==0,"switch codes");
 Assert(Romanization.IsRomanizedInput("samolet") && Romanization.IsRomanizedInput("zelenyi les") && !Romanization.IsRomanizedInput("кот cat") && !Romanization.IsRomanizedInput("кот") && !Romanization.IsRomanizedInput("a1") && !Romanization.IsRomanizedInput("---"),"romanized input detection");
 var tied=pipeline.Parse("t͡ʃ");Assert(tied.Count==1&&tied[0].Parts.Count==3);Assert(pipeline.Parse("lʲ")[0].Parts.Count==2);Assert(pipeline.Render("☃","en").Cue.Contains("⟦☃⟧"));
});
Check("AC-04/07 minimal contrasts and stress nuclei in both reader profiles",()=>{
 // Reading-guide composition: nucleus groups, hyphens, upper-case primary stress, ʲ as y/j before a vowel, ru ɭ notation cue, ɵ/ʌ cues.
 foreach(var (ipa,reader,expected) in new[]{("mʲˈeɭnʲitsa","en","MYEHL-nyee-tsah"),("xʌrʌʃˈo","en","khuh-ruh-SHOH"),("xʌrʌʃˈo","de","cha-ra-SCHO"),("kˈot","en","koht"),("konʲ","en","kohnʲ"),("pʲirʲipɭʲˈɵttʃʲik","en","pyee-ryeep-LYOHT-tshyeek")})Assert(pipeline.Render(ipa,reader,"ru").Cue==expected,$"{ipa} {reader}: expected {expected}, got {pipeline.Render(ipa,reader,"ru").Cue}");
 var sample=pipeline.Render("pʲirʲipɭʲˈɵttʃʲik","en","ru");Assert(sample.CueSegments.Any(s=>s.Ipa=="ˈ"),"stress mark stays in the sound list");Assert(!sample.Cue.Contains('ˈ') && !sample.Cue.Contains('⟦') && !sample.Cue.Contains('['),"no marks or fallbacks in the guide");Assert(sample.CueSegments.Single(s=>s.Ipa=="ɭʲ").Instructions.Any(x=>x.Contains("hard")),"ɭ explained as hard л");
 Assert(pipeline.Render("kˈot kʌtˈa","en","ru").Cue=="koht kuh-TAH","words compose independently");Assert(pipeline.Render("ˈt͡ʃãː lʲ n̪ ☃","en").Cue.Contains("⟦☃⟧"),"unknown units stay bracketed in the guide"); foreach(var reader in new[]{"en","de"})foreach(var pair in new[]{("l","lʲ"),("a","ã"),("a","aː"),("ˈaba","abˈa"),("a˥","a˩"),("n","n̪"),("n","n̩")})Assert(pipeline.Render(pair.Item1,reader).Cue!=pipeline.Render(pair.Item2,reader).Cue);
 Assert(pipeline.Parse("ˈpla").Last().Stress=="ˈ");Assert(pipeline.Parse("ˈn̩").Single(u=>u.IsNucleus).Stress=="ˈ");Assert(pipeline.Parse("ɐ ə").Where(u=>u.Kind=="base").Select(u=>u.Parts[0].SymbolId).Distinct().Count()==2);
 Assert(pipeline.Render("lʲ ã aː n̪","en").Explanations.All(e=>e.EvidenceType=="observed-sound"));
});
Check("AC-02 general romanization and bounded ambiguity",()=>{
 Assert(roman.Generate("XENON","english").Items.Any(c=>c.Text=="КСЕНОН"));Assert(roman.Generate("Samolyot","english").Items.Any(c=>c.Text=="Самолёт"));Assert(roman.Generate("Samoljot","german").Items.Any(c=>c.Text=="Самолёт"));
 foreach(var scheme in new[]{"english","german"}){
 var a=roman.Generate("Samolet",scheme);Assert(a.Items.Any(c=>c.Text=="Самолет")&&a.Items.Any(c=>c.Text=="Самолёт"));
 var b=roman.Generate("eeeeeeeeeeeeeeee",scheme);Assert(b.Truncated&&b.Items.Count==8);Assert(JsonSerializer.Serialize(b)==JsonSerializer.Serialize(roman.Generate("eeeeeeeeeeeeeeee",scheme)));
 foreach(var word in new[]{"Beryozovka","Zelenograd","Krasnodar","Kostroma","Vologda"})Assert(roman.Generate(word,scheme).Items.Count>0);
 }Throws(()=>roman.Generate("名","english"),"romanization-character");
});
Check("AC-08 complete alphabet identity coverage",()=>{
 var counts=new Dictionary<string,int>{{"ru",33},{"en-US",26},{"de-DE",30},{"ar",46},{"tr",29},{"sr-Latn",30}};
 foreach(var (profile,count) in counts)Assert(packs.Alphabet(profile).GetProperty("entries").GetArrayLength()==count,profile);
 foreach(var sign in new[]{"ъ","ь"})Assert(packs.Alphabet("ru").GetProperty("entries").EnumerateArray().Single(e=>e.GetProperty("letter").GetString()==sign).GetProperty("soundRoles").GetArrayLength()==0);
 Assert(packs.Alphabet("de-DE").GetRawText().Contains("ẞ"));Assert(packs.Alphabet("zh-CN").GetProperty("entries").GetArrayLength()==0);
 // Turkish casing trap: dotless ı uppercases to plain I, dotted i to İ (never the Python/.NET default I).
 var trEntries=packs.Alphabet("tr").GetProperty("entries").EnumerateArray().ToArray();
 string[] CaseForms(string letter)=>trEntries.Single(e=>e.GetProperty("letter").GetString()==letter).GetProperty("caseForms").EnumerateArray().Select(c=>c.GetString()!).ToArray();
 Assert(CaseForms("ı").SequenceEqual(["ı","I"]),"Turkish dotless ı must uppercase to I");Assert(CaseForms("i").SequenceEqual(["i","İ"]),"Turkish dotted i must uppercase to İ");
 Assert(string.Concat(trEntries.Select(e=>e.GetProperty("letter").GetString()))=="abcçdefgğhıijklmnoöprsştuüvyz","Turkish alphabet order");
 Assert(trEntries.Single(e=>e.GetProperty("letter").GetString()=="ğ").GetProperty("soundRoles").EnumerateArray().All(r=>r.GetString() is "ː" or "j"),"ğ carries only length/glide roles");
 foreach(var profile in counts.Keys)Assert(packs.Alphabet(profile).GetProperty("entries").EnumerateArray().All(e=>e.GetProperty("id").GetString()!.StartsWith(profile+"-")),profile+" entry ids");
 // Serbian Latin digraphs: one letter, two characters; id from all code points, caseForms [lower, title, upper].
 var srEntries=packs.Alphabet("sr-Latn").GetProperty("entries").EnumerateArray().ToArray();
 Assert(string.Join(" ",srEntries.Select(e=>e.GetProperty("letter").GetString()))=="a b c č ć d dž đ e f g h i j k l lj m n nj o p r s š t u v z ž","Serbian Latin alphabet order");
 foreach(var (digraph,title,upperForm,id) in new[]{("lj","Lj","LJ","sr-Latn-006c-006a"),("nj","Nj","NJ","sr-Latn-006e-006a"),("dž","Dž","DŽ","sr-Latn-0064-017e")}){var e=srEntries.Single(e=>e.GetProperty("letter").GetString()==digraph);Assert(e.GetProperty("id").GetString()==id,digraph+" id");Assert(e.GetProperty("caseForms").EnumerateArray().Select(c=>c.GetString()).SequenceEqual([digraph,title,upperForm]),digraph+" case forms");Assert(e.GetProperty("soundRoles").GetArrayLength()>0 && e.GetProperty("linkedIpa").GetArrayLength()>0,digraph+" sound roles");}
 Assert(srEntries.Count(e=>e.GetProperty("letter").GetString()!.Length>1)==3,"exactly three Serbian digraphs");Assert(srEntries.Single(e=>e.GetProperty("letter").GetString()=="đ").GetProperty("caseForms").EnumerateArray().Select(c=>c.GetString()).SequenceEqual(["đ","Đ"]),"đ casing");
});
Check("AC-09 independent official chart inventory comparison",()=>{
 var inventory=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"tests/reference-inventory.json"))).RootElement;
 foreach(var category in inventory.GetProperty("categories").EnumerateObject()){
 var expected=category.Value.GetString()!.Split(' ').Order(StringComparer.Ordinal).ToArray();var actual=packs.Symbols.Values.Where(s=>s.Category==category.Name).Select(s=>s.Symbol).Order(StringComparer.Ordinal).ToArray();Assert(expected.SequenceEqual(actual),category.Name+" inventory mismatch");
 }
 foreach(var raw in inventory.GetProperty("chartExamples").EnumerateArray())Assert(pipeline.Parse(raw.GetString()!).SelectMany(u=>u.Parts).All(p=>p.Kind!="unknown"),raw.GetString()!);
 foreach(var s in packs.Symbols.Values)foreach(var reader in new[]{"en","de"})Assert(pipeline.Render(s.Symbol,reader).CueSegments.All(c=>c.Text.Length>0));
});
Check("AC-13 Unicode limits and reserved syntax",()=>{
 Assert(InputValidation.Validate(new string('a',200)).Length==200);Assert(InputValidation.Validate(string.Concat(Enumerable.Repeat("😀",200))).Length==400);Throws(()=>InputValidation.Validate(new string('a',201)),"input-limit");
 foreach(var bad in new[]{""," ","\ud800","\udc00","a\0b","a\u202eb"})Throws(()=>InputValidation.Validate(bad));Throws(()=>InputValidation.Validate("[[p]]"),"reserved-syntax");
 foreach(var text in new[]{"ё","ةٌ","ä ß ẞ","<script>alert(1)</script>","$(touch /tmp/not-a-command)"})Assert(InputValidation.Validate(text)==text);
});
Check("AC-22 versioned pack changes consumed generically",()=>{
 string temp=Path.Combine(Path.GetTempPath(),"soundmap-packs-"+Guid.NewGuid());Directory.CreateDirectory(temp);
 try{
 foreach(var file in Directory.GetFiles(Path.Combine(root,"data"),"*.json"))File.Copy(file,Path.Combine(temp,Path.GetFileName(file)));
 void Write(string name,Action<JsonObject> edit,bool rehash=true){var path=Path.Combine(temp,name+".json");var obj=JsonNode.Parse(File.ReadAllText(path))!.AsObject();edit(obj);if(rehash)obj["contentHash"]=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(obj["entries"]!.ToJsonString(new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}))));File.WriteAllText(path,obj.ToJsonString());}
 Write("symbols",obj=>{obj["contentVersion"]="test-next";obj["entries"]!.AsArray().First(e=>e!["symbol"]!.GetValue<string>()=="p")!["reader"]!["en"]!["cue"]="P-TEST";});
 Write("alphabets",obj=>obj["entries"]![0]!["entries"]![0]!["contextualNotes"]="Versioned test metadata.");
 Write("romanization",obj=>obj["entries"]![0]!["rules"]![0]!["input"]= "");Throws(()=>new Packs(temp),"pack-romanization");
 Write("romanization",obj=>obj["entries"]![0]!["rules"]![0]!["input"]="a");
 var changed=new Packs(temp);Assert(new SoundPipeline(changed).Render("pa","en").Cue.StartsWith("P-TEST"));Assert(changed.Alphabet("ru").GetRawText().Contains("Versioned test metadata"));
 Write("symbols",obj=>obj["schemaVersion"]=2);Throws(()=>new Packs(temp),"pack-schema");
 Write("symbols",obj=>obj["schemaVersion"]=1);Write("symbols",obj=>obj["contentHash"]="invalid",false);Throws(()=>new Packs(temp),"pack-hash");
 }finally{Directory.Delete(temp,true);}
});
var engine=new EspeakEngine();await engine.Initialize();var piper=new PiperEngine();await piper.Initialize();
await CheckAsync("AC-10 Piper neural voices: valid WAV for ru and tr, speed honored, no voice for other profiles, missing install degrades",async()=>{
 Assert(piper.Failure is null,"Piper must be installed for the local suite (scripts/piper-setup.sh): "+piper.Failure);foreach(var profile in PiperEngine.Voices.Keys)Assert(piper.Supports(profile),profile+" voice");Assert(!piper.Supports("de-DE") && !piper.Supports(null));
 foreach(var (profile,text) in new[]{("ru","самолёт, мельница"),("tr","teşekkür ederim")}){var wav=await piper.Audio(text,profile,110);Wave.Validate(wav);Assert(wav.Length>44+22050,profile+" produced at least half a second of audio");Assert(BitConverter.ToUInt32(wav,24)==22050,"sample rate from voice metadata");}
 var slow=await piper.Audio("самолёт","ru",80);var fast=await piper.Audio("самолёт","ru",240);Assert(slow.Length>fast.Length*1.5,"length_scale follows the requested speed");
 try{await piper.Audio("Haus","de-DE");Assert(false);}catch(SoundMapException e){Assert(e.Code=="voice-unavailable");}
 try{await piper.Audio("","ru");Assert(false);}catch(SoundMapException e){Assert(e.Code!="voice-unavailable",e.Code);}
 var missing=new PiperEngine("/nonexistent/piper",Path.GetTempPath());await missing.Initialize();Assert(missing.Available.Values.All(v=>!v) && missing.Failure is not null,"missing install reports failure and no voices");
 var header=PiperEngine.Pcm16ToWav(new byte[]{1,0,2,0,3},22050);Wave.Validate(header);Assert(header.Length==48,"odd trailing byte dropped");
});
var corpus=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"tests/reference-corpus.json"))).RootElement;
var outputs=new List<object>();var ipas=new Dictionary<string,string>();
await CheckAsync("AC-01/04/05/06 real engine corpus and both readers, no example lookup",async()=>{
 foreach(var profile in corpus.GetProperty("profiles").EnumerateObject()){
 Assert(profile.Value.GetArrayLength()>=10);
 foreach(var value in profile.Value.EnumerateArray()){
 string text=value.GetString()!;var output=await engine.Analyze(text,profile.Name);var wav=await engine.Audio(text,profile.Name);Wave.Validate(wav);Assert(wav.Skip(44).Any(b=>b!=0),"Silent corpus waveform");ipas[profile.Name+":"+text]=output.Ipa;
 foreach(var reader in new[]{"en","de"}){
 var r=pipeline.Render(output.Ipa,reader,profile.Name);Assert(!string.IsNullOrWhiteSpace(r.Cue));Assert(string.Concat(r.Units.Select(u=>u.Raw))==output.Ipa);Assert(r.CueSegments.All(c=>c.Text.Length>0));outputs.Add(new{profile=profile.Name,text,reader,ipa=output.Ipa,cue=r.Cue,wavBytes=wav.Length,engineMs=output.DurationMs,unknown=r.CueSegments.Where(s=>s.Status=="unsupported").Select(s=>s.Ipa)});
 }
 }
 }
 Assert(ipas["en-US:quartz"].TrimEnd().EndsWith('s'),"stdin final character was lost");
});
Check("AC-23 independent reference comparison recorded (including engine discrepancies), all Russian letters in context",()=>{
 var ru=string.Join("",corpus.GetProperty("profiles").GetProperty("ru").EnumerateArray().Select(x=>x.GetString())).ToLowerInvariant();foreach(var c in "абвгдеёжзийклмнопрстуфхцчшщъыьэюя")Assert(ru.Contains(c),"Missing Russian letter "+c);
 var referenceResults=new List<object>();
 foreach(var item in corpus.GetProperty("referenceProperties").EnumerateArray()) {
 var actual=ipas[item.GetProperty("profile").GetString()+":"+item.GetProperty("text").GetString()];
 var missing=item.GetProperty("mustContain").EnumerateArray().Select(e=>e.GetString()!).Where(e=>!actual.Contains(e)).ToArray();
 referenceResults.Add(new {reference=item,actualIpa=actual,status=missing.Length==0?"MATCH":"ENGINE DISCREPANCY",missing});
 }
 File.WriteAllText(Path.Combine(evidence,"linguistic-reference-comparison.json"),JsonSerializer.Serialize(referenceResults,new JsonSerializerOptions{WriteIndented=true}));
 Assert(referenceResults.Count==corpus.GetProperty("referenceProperties").GetArrayLength(),"All independent references must be compared and reported, including discrepancies.");
 foreach(var profile in corpus.GetProperty("profiles").EnumerateObject())if(packs.Alphabet(profile.Name).GetProperty("entries").GetArrayLength()>0)Assert(corpus.GetProperty("referenceProperties").EnumerateArray().Any(r=>r.GetProperty("profile").GetString()==profile.Name),"Every alphabet profile needs an independent reference expectation: "+profile.Name);
 foreach(var (profile,required) in new Dictionary<string,string[]>{["tr"]=["ç","ğ","ı","i","ö","ş","ü"],["sr-Latn"]=["č","ć","đ","š","ž","lj","nj","dž"]}){var words=string.Join(" ",corpus.GetProperty("profiles").GetProperty(profile).EnumerateArray().Select(x=>x.GetString())).ToLowerInvariant();foreach(var c in required)Assert(words.Contains(c),"Missing "+profile+" letter "+c);}
});
await CheckAsync("AC-11 verified isolated symbol phoneme mappings and WAV",async()=>{
 foreach(var s in packs.Symbols.Values.Where(s=>s.AudioAvailable)){
 var demo=s.Demo!;var ipa=await engine.Run(["-b","1","-q","-v",EspeakEngine.Voices[demo.Profile],"--ipa","--stdin"],"[["+demo.Phonemes+"]]\n");Assert(Encoding.UTF8.GetString(ipa.Bytes).Trim()==demo.ExpectedIpa,s.Symbol+" demonstration mismatch: "+Encoding.UTF8.GetString(ipa.Bytes));Wave.Validate(await engine.Demonstrate(demo.Phonemes,demo.Profile));
 }
});
await CheckAsync("AC-18 RIFF/WAVE valid streaming, empty and malformed cases",async()=>{
 var wave=await engine.Audio("birch","en-US");Wave.Validate(wave);
 var actual=(byte[])wave.Clone();System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(actual.AsSpan(4),(uint)actual.Length-8);System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(actual.AsSpan(40),(uint)actual.Length-44);Wave.Validate(actual);
 foreach(uint sentinel in new uint[]{0xffffffff,0x7ffff000}){var copy=(byte[])actual.Clone();System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(40),sentinel);Wave.Validate(copy);}
 Throws(()=>Wave.Validate([]),"invalid-wave");Throws(()=>Wave.Validate(Encoding.UTF8.GetBytes("not a wave")),"invalid-wave");Throws(()=>Wave.Validate(actual[..44]),"invalid-wave");
 var empty=actual[..44];System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(empty.AsSpan(40),0);Throws(()=>Wave.Validate(empty),"invalid-wave");
});
await CheckAsync("Engine process concurrency never exceeds two active children",async()=>{
 string dir=Path.Combine(Path.GetTempPath(),"soundmap-concurrency-"+Guid.NewGuid());Directory.CreateDirectory(dir);string script=Path.Combine(dir,"probe"),log=Path.Combine(dir,"events");
 try{
 File.WriteAllText(script,"#!/bin/sh\necho START >> '"+log+"'\nsleep .25\necho END >> '"+log+"'\n");File.SetUnixFileMode(script,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
 var probe=new EspeakEngine(script);var outputs=await Task.WhenAll(Enumerable.Range(0,6).Select(_=>probe.Run([],"")));int active=0,peak=0;foreach(var line in File.ReadAllLines(log)){active+=line=="START"?1:-1;peak=Math.Max(peak,active);Assert(active>=0&&active<=2);}Assert(active==0&&peak==2);Assert(outputs.All(o=>o.DurationMs<650),"Engine duration must exclude queued waiting");
 }finally{Directory.Delete(dir,true);}
});
await CheckAsync("AC-16 unavailable engine, process exit, timeout, cancellation and cleanup",async()=>{
 var unavailable=new EspeakEngine("/nonexistent/soundmap-espeak");await unavailable.Initialize();Assert(unavailable.Available.Values.All(x=>!x));Assert(pipeline.Render("pa","en").Cue.Length>0);
 string dir=Path.Combine(Path.GetTempPath(),"soundmap-fault-"+Guid.NewGuid());Directory.CreateDirectory(dir);
 try{
 string exit=Path.Combine(dir,"exit"),hang=Path.Combine(dir,"hang"),pidfile=Path.Combine(dir,"pid");
 File.WriteAllText(exit,"#!/bin/sh\nexit 7\n");File.WriteAllText(hang,"#!/bin/sh\nsleep 30 &\necho $! > '"+pidfile+"'\nwait\n");File.SetUnixFileMode(exit,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);File.SetUnixFileMode(hang,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
 try{await new EspeakEngine(exit).Run([],"");Assert(false);}catch(SoundMapException e){Assert(e.Code=="engine-exit");}
 var stopwatch=Stopwatch.StartNew();try{await new EspeakEngine(hang).Run([],"");Assert(false);}catch(SoundMapException e){Assert(e.Code=="engine-timeout");}Assert(stopwatch.Elapsed.TotalSeconds<8);
 using var cancel=new CancellationTokenSource(150);try{await new EspeakEngine(hang).Run([],"",cancel.Token);Assert(false);}catch(SoundMapException e){Assert(e.Code=="request-canceled");}
 await Task.Delay(100);var pid=int.Parse(File.ReadAllText(pidfile));try{var child=Process.GetProcessById(pid);Assert(child.HasExited,"Canceled child process remains alive");}catch(ArgumentException){}
 }finally{Directory.Delete(dir,true);}
});
File.WriteAllText(Path.Combine(evidence,"core-tests.json"),JsonSerializer.Serialize(new{passed,failed,engineVersion=engine.Version,reports},new JsonSerializerOptions{WriteIndented=true}));
File.WriteAllText(Path.Combine(evidence,"real-engine-corpus.json"),JsonSerializer.Serialize(outputs,new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
Console.WriteLine($"{passed} checks passed; {failed} failed; {outputs.Count} corpus reader cases.");Environment.ExitCode=failed>0?1:0;
