using System.Collections.Concurrent;
using System.Reflection;

namespace DalamudActCompat.Host;

public static partial class HostPluginBridge
{
    internal const string UnguardedScriptMethod = "Evaluate__DalamudActCompatUnguarded";

    // Long enough that a script failing on every match is compiled twice a minute at most, short
    // enough that one which failed for a passing reason (an assembly not loaded yet) recovers by itself.
    internal static readonly TimeSpan ScriptFailureLifetime = TimeSpan.FromSeconds(30);

    // Only a safety net for a compiler that does not give the signal below. The first compile in a
    // Host takes several seconds, so a short limit would let every waiting match compile after all.
    internal static TimeSpan FirstScriptAttemptLimit { get; set; } = TimeSpan.FromSeconds(10);

    // Scripts with values pasted into their text differ on every match, so the tables need a limit.
    private const int RememberedScriptFailures = 64;
    private const int RememberedWorkingScripts = 512;

    // Only the message is kept: the exception's diagnostics hold on to the whole compilation.
    private static readonly ConcurrentDictionary<(string Script, string? Assemblies), (string Message, long ExpiresAt)> ScriptFailures = new();
    private static readonly ConcurrentDictionary<(string Script, string? Assemblies), byte> WorkingScripts = new();
    private static readonly ConcurrentDictionary<(string Script, string? Assemblies), TaskCompletionSource> FirstScriptAttempts = new();
    private static MethodInfo? unguardedScriptMethod;
    private static int watchingScriptAssemblies;

    // The first attempt this thread is compiling. TN compiles on the calling thread.
    [ThreadStatic] private static TaskCompletionSource? compilingAttempt;

    internal static Func<long> ScriptFailureClock { get; set; } = static () => Environment.TickCount64;

    /// <summary>
    /// Runs TN's script evaluation, but does not compile a script again that has just failed to compile.
    /// TN has no cache: a trigger pack made for another TN version compiled the same broken script on
    /// every match, a dozen at once, and the Host reached gigabytes and was restarted during the fight.
    /// </summary>
    public static void EvaluateTriggernometryScript(object interpreter, string script, string? assemblies, object context)
    {
        var key = (script ?? string.Empty, assemblies);
        ThrowIfScriptJustFailed(key);

        // One ability hitting the whole party matches many times at once. Until the script is known to
        // compile, one match tries it and the others wait for the verdict instead of all compiling it.
        if (Interlocked.Exchange(ref watchingScriptAssemblies, 1) == 0)
            AppDomain.CurrentDomain.AssemblyLoad += static (_, loaded) =>
            {
                // The compiler loads its result under this name right before the script starts running.
                if (loaded.LoadedAssembly.GetName().Name?.StartsWith('\u211B') == true) MarkScriptCompiled();
            };
        TaskCompletionSource? attempt = null;
        if (!WorkingScripts.ContainsKey(key))
        {
            var mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = FirstScriptAttempts.GetOrAdd(key, mine);
            if (ReferenceEquals(first, mine)) attempt = mine;
            else if (first.Task.Wait(FirstScriptAttemptLimit)) ThrowIfScriptJustFailed(key);
            else RememberWorkingScript(key);
        }

        var evaluate = unguardedScriptMethod;
        if (evaluate is null || evaluate.DeclaringType != interpreter.GetType())
        {
            unguardedScriptMethod = evaluate = interpreter.GetType().GetMethod(
                    UnguardedScriptMethod, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(interpreter.GetType().FullName, UnguardedScriptMethod);
        }

        var outer = compilingAttempt;
        compilingAttempt = attempt;
        try
        {
            evaluate.Invoke(interpreter, BindingFlags.DoNotWrapExceptions, null, [script, assemblies, context], null);
            RememberWorkingScript(key);
        }
        // By name: the compiler is embedded in TN and the Host has no reference to it. Errors a script
        // raises while running are not remembered; the next match may well succeed.
        catch (Exception ex) when (ex.GetType().Name == "CompilationErrorException")
        {
            if (ScriptFailures.Count >= RememberedScriptFailures) ScriptFailures.Clear();
            ScriptFailures[key] = (ex.Message, ScriptFailureClock() + (long)ScriptFailureLifetime.TotalMilliseconds);
            WorkingScripts.TryRemove(key, out _);
            throw;
        }
        finally
        {
            compilingAttempt = outer;
            if (attempt is not null)
            {
                FirstScriptAttempts.TryRemove(key, out _);
                attempt.TrySetResult();
            }
        }
    }

    /// <summary>The script compiled and starts now: matches waiting for the verdict need not wait for its end.</summary>
    internal static void MarkScriptCompiled() => compilingAttempt?.TrySetResult();

    private static void ThrowIfScriptJustFailed((string Script, string? Assemblies) key)
    {
        if (!ScriptFailures.TryGetValue(key, out var failure)) return;
        // The trigger still fails with the same message, so TN logs every match as before.
        if (ScriptFailureClock() < failure.ExpiresAt) throw new InvalidOperationException(failure.Message);
        ScriptFailures.TryRemove(key, out _);
    }

    private static void RememberWorkingScript((string Script, string? Assemblies) key)
    {
        if (WorkingScripts.ContainsKey(key)) return;
        if (WorkingScripts.Count >= RememberedWorkingScripts) WorkingScripts.Clear();
        WorkingScripts[key] = 0;
    }
}
