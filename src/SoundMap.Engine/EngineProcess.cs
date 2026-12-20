using System.Diagnostics;
using System.Text;
using SoundMap.Core;
namespace SoundMap.Engine;

// Shared child-process runner for the external engines (eSpeak NG, Piper): bounded output, execution and queue
// timeouts, at most `slots` concurrent children per engine, and process-tree cleanup on cancellation.
public static class EngineProcess
{
    public static async Task<EngineOutput> Run(string path, string name, IReadOnlyList<string> arguments, string input, SemaphoreSlim slots, TimeSpan execution, TimeSpan total, int outputLimit, CancellationToken ct)
    {
        using var totalSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
        totalSource.CancelAfter(total);
        bool entered = false;
        try
        {
            await slots.WaitAsync(totalSource.Token); entered = true;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(totalSource.Token);
            timeout.CancelAfter(execution);
            using var process = new Process { StartInfo = new ProcessStartInfo(path) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false), CreateNoWindow = true } };
            foreach (var arg in arguments) process.StartInfo.ArgumentList.Add(arg);
            var watch = Stopwatch.StartNew();
            try
            {
                if (!process.Start()) throw new SoundMapException("engine-start", $"Could not start {name}.", 503);
                using var kill = timeout.Token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } });
                var stdout = ReadBounded(process.StandardOutput.BaseStream, outputLimit, timeout.Token);
                var stderr = ReadBounded(process.StandardError.BaseStream, 64 * 1024, timeout.Token);
                try
                {
                    await process.StandardInput.WriteAsync(input.AsMemory(), timeout.Token);
                    process.StandardInput.Close();
                    await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(timeout.Token));
                    if (process.ExitCode != 0) throw new SoundMapException("engine-exit", $"{name} exited unsuccessfully. Check the local engine installation.", 502);
                    return new EngineOutput(await stdout, watch.Elapsed.TotalMilliseconds);
                }
                finally
                {
                    if (!process.HasExited) process.Kill(true);
                    await process.WaitForExitAsync(CancellationToken.None);
                    try { await Task.WhenAll(stdout, stderr); } catch (Exception e) when (e is OperationCanceledException or IOException or SoundMapException) { }
                }
            }
            catch (System.ComponentModel.Win32Exception) { throw new SoundMapException("engine-start", $"{name} is unavailable. Run scripts/bootstrap.sh.", 503); }
            catch (IOException) { throw new SoundMapException("engine-io", "The engine closed its input or output unexpectedly.", 502); }
        }
        catch (OperationCanceledException) { throw new SoundMapException(ct.IsCancellationRequested ? "request-canceled" : "engine-timeout", ct.IsCancellationRequested ? "Analysis canceled." : "The engine exceeded its execution or queue time limit.", ct.IsCancellationRequested ? 499 : 504); }
        finally { if (entered) slots.Release(); }
    }
    private static async Task<byte[]> ReadBounded(Stream stream, int limit, CancellationToken ct)
    {
        using var output = new MemoryStream(); var buffer = new byte[8192];
        while (true) { int read = await stream.ReadAsync(buffer, ct); if (read == 0) break; if (output.Length + read > limit) throw new SoundMapException("engine-output-limit", "Engine output exceeded the safety limit.", 502); output.Write(buffer, 0, read); }
        return output.ToArray();
    }
    // Finds a repository-local tool (e.g. .tools/piper) by walking up from the application directory; used only outside the container.
    public static string? FindUpwards(string relativePath, int levels = 8)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < levels && dir is not null; i++, dir = dir.Parent) { var candidate = Path.Combine(dir.FullName, relativePath); if (File.Exists(candidate) || Directory.Exists(candidate)) return candidate; }
        return null;
    }
}
