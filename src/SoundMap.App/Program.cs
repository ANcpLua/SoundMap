using System.Collections.Frozen;
using System.Text.Json;
using System.Text.RegularExpressions;
using SoundMap.Core;
using SoundMap.Engine;

const string localOrigin = "http://127.0.0.1:5274";
var hosted = Environment.GetEnvironmentVariable("SOUNDMAP_HOSTED") == "1";
var publicDomain = Environment.GetEnvironmentVariable("RAILWAY_PUBLIC_DOMAIN");
var origin = hosted ? Environment.GetEnvironmentVariable("SOUNDMAP_PUBLIC_ORIGIN") ?? (publicDomain is null ? "" : "https://" + publicDomain) : localOrigin;
if (origin.Length > 0 && (!Uri.TryCreate(origin,UriKind.Absolute,out var configuredOrigin) || configuredOrigin.Scheme is not ("http" or "https") || configuredOrigin.GetLeftPart(UriPartial.Authority) != origin || configuredOrigin.UserInfo.Length > 0)) throw new InvalidOperationException("SOUNDMAP_PUBLIC_ORIGIN must be an HTTP(S) origin without a path or credentials.");
var port = 8080;
if (hosted && (!int.TryParse(Environment.GetEnvironmentVariable("PORT") ?? "8080",out port) || port is < 1 or > 65535)) throw new InvalidOperationException("PORT must be between 1 and 65535.");
var listenUrl = hosted ? $"http://0.0.0.0:{port}" : localOrigin;
using var requestSlots = new SemaphoreSlim(8);
var builder=WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(listenUrl);
builder.WebHost.ConfigureKestrel(o=>o.Limits.MaxRequestBodySize=32*1024);
builder.Logging.ClearProviders();builder.Logging.AddSimpleConsole(o=>o.SingleLine=true);builder.Logging.SetMinimumLevel(LogLevel.Warning);
var dataPath=Environment.GetEnvironmentVariable("SOUNDMAP_DATA") ?? Path.Combine(AppContext.BaseDirectory,"data");
var packs=new Packs(dataPath);var pipeline=new SoundPipeline(packs);var romanization=new Romanization(packs);var engine=new EspeakEngine();var piper=new PiperEngine();
await engine.Initialize();await piper.Initialize();
var app=builder.Build();
var feedback = new FeedbackStore();
using var feedbackCleanup = new PeriodicTimer(TimeSpan.FromHours(1));
var cleanupTask = Task.Run(async () => {
    if (!feedback.Enabled) return;
    do { try { await feedback.List(); } catch (SoundMapException) { app.Logger.LogWarning("Feedback cleanup unavailable; it will retry."); } }
    while (await feedbackCleanup.WaitForNextTickAsync());
});
app.Use(async(context,next)=>
{
    try
    {
        bool healthProbe = hosted && context.Request.Method == "GET" && context.Request.Path == "/health";
        if (!healthProbe && origin.Length == 0) throw new SoundMapException("hosting-configuration", "Configure a Railway public domain or SOUNDMAP_PUBLIC_ORIGIN.", 503);
        if (!healthProbe && !string.Equals(context.Request.Host.Value,new Uri(origin).Authority,StringComparison.OrdinalIgnoreCase)) throw new SoundMapException("host-rejected","Use the configured SoundMap address.",403);
        if(context.Request.Headers.Origin.Count>0 && context.Request.Headers.Origin.ToString()!=origin)throw new SoundMapException("origin-rejected","Foreign browser origins are not allowed.",403);
        context.Response.Headers.XContentTypeOptions="nosniff";
        context.Response.Headers["Content-Security-Policy"]="default-src 'self'; script-src 'self'; style-src 'self'; font-src 'self'; img-src 'self' data:; media-src 'self' blob:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
        context.Response.Headers["Referrer-Policy"]="no-referrer";
        if(context.Request.Method is "POST" or "PATCH" && !context.Request.HasJsonContentType())throw new SoundMapException("json-required","Write requests require application/json.",415);
        if (context.Request.Path == "/" || context.Request.Path == "/index.html") context.Response.Headers.CacheControl = "no-cache";
        if (hosted && context.Request.Path.StartsWithSegments("/api")) {
            if (!await requestSlots.WaitAsync(0)) throw new SoundMapException("server-busy","SoundMap is busy. Please try again shortly.",429);
            try { await next(context); } finally { requestSlots.Release(); }
        } else await next(context);
    }
    catch(SoundMapException e) {if(!context.Response.HasStarted)await Results.Problem(statusCode:e.Status,title:e.Code,detail:e.Message,type:"urn:soundmap:"+e.Code).ExecuteAsync(context);}
    catch(BadHttpRequestException) {if(!context.Response.HasStarted)await Results.Problem(statusCode:400,title:"invalid-request",detail:"Request JSON is malformed or too large.").ExecuteAsync(context);}
    catch(JsonException) {if(!context.Response.HasStarted)await Results.Problem(statusCode:400,title:"invalid-json",detail:"Request JSON is invalid.").ExecuteAsync(context);}
});
app.UseDefaultFiles();app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = context => { if (context.File.Name == "index.html") context.Context.Response.Headers.CacheControl = "no-cache"; } });
app.MapGet("/health",()=>new {status="alive",engineReady=engine.Available.Values.All(v=>v),origin});
app.MapGet("/api/capabilities",()=>new {schemaVersion=1,origin,hosted,feedbackAvailable=feedback.Enabled,engineVersion=engine.Version,engineFailure=engine.Failure,languages=EspeakEngine.Voices.Select(v=>new {id=v.Key,voice=v.Value,available=engine.Available[v.Key]}),audioVoices=EspeakEngine.Voices.Keys.ToDictionary(k=>k,k=>piper.Supports(k)?new {engine="piper",voice=PiperEngine.Voices[k].Name,quality=PiperEngine.Voices[k].Quality,neural=true}:new {engine="espeak",voice=EspeakEngine.Voices[k],quality="formant",neural=false}),piperFailure=piper.Failure,inputModes=new[]{"native","romanized"},packVersions=packs.Versions,audioSupport=engine.Available});
app.MapPost("/api/feedback", async (FeedbackRequest body, HttpContext ctx) => { ctx.Response.Headers.CacheControl="no-store"; var item=await feedback.Add(body); return Results.Json(new {id=item.Id,createdAt=item.CreatedAt},statusCode:201); });
app.MapGet("/api/feedback/inbox", async (HttpContext ctx) => { feedback.Authorize(ctx); return Results.Json(new {schemaVersion=1,retentionDays=FeedbackStore.RetentionDays,items=await feedback.List()}); });
app.MapPatch("/api/feedback/inbox/{id}", async (string id, FeedbackReview body, HttpContext ctx) => { feedback.Authorize(ctx); return Results.Json(await feedback.Review(id,body.Reviewed)); });
app.MapDelete("/api/feedback/inbox/reviewed", async (HttpContext ctx) => { feedback.Authorize(ctx); return Results.Json(new {deleted=await feedback.ClearReviewed()}); });
app.MapGet("/api/symbols",()=>packs.Documents["symbols"]);
app.MapGet("/api/alphabets/{profile}",(string profile)=>new {schemaVersion=1,contentVersion=packs.Versions["alphabets"],manifest=packs.Alphabet(profile)});
app.MapPost("/api/render-ipa",(IpaRequest request)=>RenderIpa(request,pipeline));
app.MapPost("/api/analyze",async(PronunciationRequest request,HttpContext ctx)=>
{
    InputValidation.Validate(request.Text);InputValidation.Reader(request.ReaderLanguage);
    if(string.IsNullOrEmpty(request.SourceLanguage)||!EspeakEngine.Voices.ContainsKey(request.SourceLanguage))throw new SoundMapException("source-profile","Choose a supported source language.");
    if(request.InputMode is not ("native" or "romanized"))throw new SoundMapException("input-mode","Choose original-script or romanized input.");
    // Latin letters under the Russian profile are romanized input, whatever the declared mode: the ru voice would otherwise hand the word to its English fallback.
    bool autoRomanized=request.SourceLanguage=="ru" && request.InputMode=="native" && Romanization.IsRomanizedInput(request.Text);
    if(autoRomanized)request=request with {InputMode="romanized",RomanizationScheme=request.RomanizationScheme??"english"};
    const string autoNote="Latin letters were read as romanized Russian and converted to Cyrillic. Choose or edit the Cyrillic spelling if it is not the one you meant.";
    string interpreted=request.Text;Candidates? candidates=null;
    if(request.InputMode=="romanized")
    {
        if(request.SourceLanguage!="ru")throw new SoundMapException("romanization-language","Russian is the supported romanization language.");
        candidates=romanization.Generate(request.Text,request.RomanizationScheme);
        if(request.SelectedCandidateText is not null)
        {
            if(!candidates.Items.Any(c=>c.Text==request.SelectedCandidateText))throw new SoundMapException("candidate-invalid","Select a generated candidate, or edit Cyrillic using original-script mode.");
            interpreted=request.SelectedCandidateText;
        }
        else if(candidates.Items.Count>1)return Results.Json(new {schemaVersion=1,status="needsSelection",originalText=request.Text,inputMode=request.InputMode,romanizationScheme=request.RomanizationScheme,candidates=candidates.Items,truncated=candidates.Truncated,warnings=autoRomanized?new[]{autoNote,"Romanization is ambiguous. Choose an interpretation or edit the Cyrillic."}:new[]{"Romanization is ambiguous. Choose an interpretation or edit the Cyrillic."}});
        else interpreted=candidates.Items.Single().Text;
    }
    Repertoire.RejectUnsupportedScript(interpreted,request.SourceLanguage);
    var warnings=Warnings(interpreted,request.SourceLanguage);if(autoRomanized)warnings.Insert(1,autoNote);
    if(request.SourceLanguage=="ar" && !request.AnalyzeOriginal)throw new SoundMapException("arabic-qualification","Arabic requires fully vowel-marked input. Confirm that you intend to analyze this marked text; confirmation is not proof of completeness.");
    if(!engine.Available[request.SourceLanguage])return Results.Json(new {schemaVersion=1,status="unavailable",originalText=request.Text,interpretedText=interpreted,warnings=new[]{engine.Failure??"The source voice is unavailable."},audioAvailable=false});
    var output=await engine.Analyze(interpreted,request.SourceLanguage,ctx.RequestAborted);
    // Engine language-switch markers such as (en)…(ru): the voice read that stretch with another language's rules, so the audio would not sound like the selected language.
    var switched=SoundPipeline.LanguageSwitches(output.Ipa);var otherVoices=switched.Where(c=>c!=EspeakEngine.Voices[request.SourceLanguage]).ToArray();
    if(switched.Length>0)warnings.Add($"The engine read part of this text with another voice ({(otherVoices.Length>0?string.Join(", ",otherVoices):"unnamed")}) because it does not fit the selected language's script. The reading guide skips those markers; audio is disabled because it would not sound like the selected language. Check the source language or spelling.");
    var rendered=pipeline.Render(output.Ipa,request.ReaderLanguage,request.SourceLanguage);
    if(rendered.CueSegments.Any(s=>s.Status=="unsupported"))warnings.Add("Unknown engine notation is preserved in double brackets. It has not been silently interpreted.");
    return Results.Json(new {schemaVersion=1,status="ready",originalText=request.Text,interpretedText=interpreted,sourceLanguage=request.SourceLanguage,readerLanguage=request.ReaderLanguage,inputMode=request.InputMode,romanizationScheme=request.RomanizationScheme,candidates=candidates?.Items,truncated=candidates?.Truncated??false,engineIpa=output.Ipa,units=rendered.Units,cueSegments=rendered.CueSegments,cue=rendered.Cue,lossNotes=rendered.LossNotes,explanations=rendered.Explanations,groupingNote=rendered.GroupingNote,warnings,engineVersion=engine.Version,engineVoice=EspeakEngine.Voices[request.SourceLanguage],engineDurationMs=output.DurationMs,packVersions=packs.Versions,sourceReferences=new[]{"https://github.com/espeak-ng/espeak-ng/tree/1.52.0",packs.Documents["symbols"].GetProperty("sourceUrl").GetString()},pronunciationSource="Automatic eSpeak NG estimate; no source-letter alignment is claimed.",audioAvailable=switched.Length==0,audioStatus=switched.Length==0?null:"Audio is disabled: the engine switched to another language for part of this text."});
});
app.MapPost("/api/audio",async(AudioRequest request,HttpContext ctx)=>
{
    Repertoire.RejectUnsupportedScript(request.Text,request.SourceLanguage);
    // Piper (neural) speaks profiles with a pinned voice; eSpeak NG is the fallback, also when Piper fails at runtime. The header names the voice actually used.
    if(piper.Supports(request.SourceLanguage))
    {
        try{var bytes=await piper.Audio(request.Text,request.SourceLanguage,request.Speed,ctx.RequestAborted);ctx.Response.Headers["X-SoundMap-Voice"]="piper:"+PiperEngine.Voices[request.SourceLanguage].Name;return Results.File(bytes,"audio/wav");}
        catch(SoundMapException e) when(e.Code is "engine-timeout" or "engine-exit" or "engine-start" or "engine-io" or "empty-engine-output" or "invalid-wave" or "engine-output-limit"){app.Logger.LogWarning("Piper failed ({Code}); falling back to eSpeak NG for {Profile}.",e.Code,request.SourceLanguage);ctx.Response.Headers["X-SoundMap-Voice-Fallback"]=e.Code;}
    }
    var wav=await engine.Audio(request.Text,request.SourceLanguage,request.Speed,ctx.RequestAborted);ctx.Response.Headers["X-SoundMap-Voice"]="espeak:"+EspeakEngine.Voices[request.SourceLanguage];return Results.File(wav,"audio/wav");
});
app.MapGet("/api/symbols/{id}/audio",async(string id,string? profile,HttpContext ctx)=>
{
    if(!packs.ById.TryGetValue(id,out var symbol))throw new SoundMapException("symbol-not-found","Unknown symbol.",404);
    if(!symbol.AudioAvailable || symbol.Demo is null)throw new SoundMapException("symbol-audio-unavailable",symbol.AudioStatus,422);
    if(profile is not null && profile!=symbol.Demo.Profile)throw new SoundMapException("symbol-voice-unavailable","This mapping is verified only with "+symbol.Demo.Profile,422);
    return Results.File(await engine.Demonstrate(symbol.Demo.Phonemes,symbol.Demo.Profile,ctx.RequestAborted),"audio/wav");
});
app.MapFallbackToFile("index.html");
try { await app.RunAsync(); }
catch(IOException) {Console.Error.WriteLine($"SoundMap could not bind {listenUrl}. The port may be occupied. Stop the other process and retry; SoundMap never changes origin automatically. Export saved results before a deliberate origin change.");Environment.ExitCode=1;}

static RenderedSound RenderIpa(IpaRequest request,SoundPipeline pipeline) { InputValidation.Validate(request.Ipa,false,request.SourceLanguage is null ? 200 : 16384); return pipeline.Render(request.Ipa,request.ReaderLanguage,request.SourceLanguage); }

static List<string> Warnings(string text,string profile)
{
    List<string> result=["Automatic pronunciation estimate. Spelling, stress, names and heteronyms may have other readings; edit the source text when needed."];
    string letters=string.Concat(text.Where(char.IsLetter));
    if(Regex.Replace(letters,Repertoire.For(profile),"").Length>0 || text.EnumerateRunes().Any(r=>r.Value>0xffff))result.Add("Mixed scripts or characters outside the tested repertoire are present. The selected spoken language remains explicit; output may be unreliable.");
    if(profile=="ar")result.Add("Arabic support requires fully vowel-marked input. Some marks may be missing even after confirmation; the engine estimate is not evidence of complete marking.");
    if(profile=="sr-Latn")result.Add("Serbian pitch accent (rising or falling, long or short) is not rendered by the engine; syllabic r (as in vrt, prst) appears without the syllabic mark and vowel length is not shown. Cyrillic input is not supported in this profile.");
    if(profile=="zh-CN")result.Add("Mandarin has no finite alphabet manifest. Coverage is limited to the pinned cmn dictionary/rules and measured corpus; polyphonic characters may differ by context. Engine tone notation is retained. Some Chao-tone codes are ambiguous in this engine IPA output; exact contours are not recoverable from those markers.");
    return result;
}
public sealed record PronunciationRequest(string Text,string SourceLanguage="ru",string ReaderLanguage="en",string InputMode="native",string? RomanizationScheme=null,string? SelectedCandidateText=null,bool AnalyzeOriginal=false);
public sealed record IpaRequest(string Ipa,string ReaderLanguage="en",string? SourceLanguage=null);
public sealed record AudioRequest(string Text,string SourceLanguage,int Speed=175);
// Tested letter repertoire per source profile. Add a row when registering a new profile; profiles without a row use the basic Latin default.
static class Repertoire
{
    const string Latin=@"[a-zA-ZäöüÄÖÜßẞéÉ]";
    static readonly FrozenDictionary<string,string> ByProfile=new Dictionary<string,string>{
        ["ru"]=@"[а-яА-ЯёЁ]",["ar"]=@"[\u0600-\u06ff]",["zh-CN"]=@"[\u3400-\u9fff]",["en-US"]=Latin,["de-DE"]=Latin,
        ["tr"]=@"[a-zA-ZçÇğĞıİöÖşŞüÜâÂîÎûÛ]",["sr-Latn"]=@"[a-zA-ZčČćĆžŽšŠđĐ]"}.ToFrozenDictionary();
    public static string For(string profile)=>ByProfile.GetValueOrDefault(profile,Latin);
    // Scripts that the engine voice would accept silently but the profile does not support. Rejected with a hard error, like the Arabic qualification.
    static readonly FrozenDictionary<string,(string Code,string Pattern,string Message)> RejectedScripts=new Dictionary<string,(string,string,string)>{
        ["sr-Latn"]=("serbian-cyrillic-unsupported",@"\p{IsCyrillic}","Serbian Cyrillic is not supported yet; enter Latin script.")}.ToFrozenDictionary();
    public static void RejectUnsupportedScript(string? text,string? profile){if(text is not null && profile is not null && RejectedScripts.TryGetValue(profile,out var r) && Regex.IsMatch(text,r.Pattern))throw new SoundMapException(r.Code,r.Message);}
}
