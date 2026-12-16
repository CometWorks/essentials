using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using static Shared.Tools.SharedText;

namespace Shared.Core;

/// <summary>What a run belongs to. Cancelling raises <see cref="RunGeneration"/>.</summary>
public interface IStepOwner
{
    int RunGeneration { get; }
}

/// <summary>
/// One step of an auto command or preset. <see cref="Tag"/> lets the host attach
/// its own structured step without this core knowing its type.
/// </summary>
public readonly struct AutoStep
{
    public AutoStep(
        string command,
        TimeSpan delay,
        string shellScript = null,
        int shellTimeoutSeconds = 0,
        object tag = null
    )
    {
        Command = command ?? "";
        Delay = delay;
        ShellScript = shellScript;
        ShellTimeoutSeconds = shellTimeoutSeconds;
        Tag = tag;
    }

    /// <summary>A command line, or empty for a step that only waits or runs a shell.</summary>
    public string Command { get; }

    /// <summary>How long to wait after this step before the next one.</summary>
    public TimeSpan Delay { get; }

    /// <summary>An optional shell script run before the command; the sequence waits for it.</summary>
    public string ShellScript { get; }

    /// <summary>Maximum seconds to wait for the shell, or 0 to wait indefinitely.</summary>
    public int ShellTimeoutSeconds { get; }

    /// <summary>The host's own step object, passed back to <see cref="StepDirector.StepExecutor"/>.</summary>
    public object Tag { get; }
}

/// <summary>
/// Runs the steps of every auto command and preset from one queue, on the game
/// thread. Each run's next step is due a delay after its previous step ran. The
/// queue is the only record of which runs exist, including a run whose step is
/// running right now, so counting a command's runs is exact. Shell waits run on a
/// background waiter and post a completion; <see cref="Update"/> drains those on
/// the game thread, so the game thread never waits for a process.
/// Finished run records are reused, so starting a run from the once-a-second
/// checks allocates nothing once a few records exist.
/// </summary>
public static class StepDirector
{
    /// <summary>What <see cref="Start"/> did.</summary>
    public enum StartResult
    {
        Started,
        NoSteps,
        AlreadyRunning,
        TooManyRuns,
        NoWorld,
        Cancelled,
    }

    /// <summary>A started run. The version tells this run apart from a later run that reuses the record.</summary>
    public readonly struct RunHandle
    {
        internal RunHandle(Run run, long version)
        {
            Run = run;
            Version = version;
        }

        internal Run Run { get; }
        internal long Version { get; }
    }

    /// <summary>One run's record. Only StepDirector changes it; outside code only holds it in a handle.</summary>
    internal sealed class Run : IDisposable
    {
        public IStepOwner Owner { get; private set; }
        public int Generation { get; private set; }
        public string Source { get; private set; } = "";
        public AutoStep[] Steps { get; private set; } = Array.Empty<AutoStep>();
        public int World { get; private set; }
        public long Version { get; private set; }
        public int Next { get; set; }
        public long Due { get; set; }
        public bool InFlight { get; set; }
        public bool Dropped { get; set; }

        /// <summary>True while a background shell waiter owns the next decision.</summary>
        public bool WaitingAsync { get; set; }

        /// <summary>The shell process this run waits on, owned by the run until <see cref="StopShell"/>.</summary>
        public Process Shell { get; private set; }

        /// <summary>Starts <paramref name="startInfo"/> as this run's shell process.</summary>
        public bool Launch(ProcessStartInfo startInfo)
        {
            // A run owns at most one shell; the handle of a leftover one is released first.
            Shell?.Dispose();
            Shell = Process.Start(startInfo);
            return Shell != null;
        }

        /// <summary>Kills the shell process if it still runs and releases it.</summary>
        public void StopShell()
        {
            Process shell = Shell;
            Shell = null;
            if (shell == null)
                return;

            try
            {
                if (!shell.HasExited)
                    shell.Kill();
            }
            catch (Exception e)
            {
                ErrorHandler?.Invoke(e, $"{Source} could not stop its shell script");
            }
            finally
            {
                shell.Dispose();
            }
        }

        public void Dispose() => StopShell();

        /// <summary>The step index whose shell already ran, so a failed or finished shell is not restarted.</summary>
        public int ShellStep { get; set; } = -1;

        public bool IsCurrent =>
            WorldSession.Current == World && (Owner == null || Owner.RunGeneration == Generation);

        public void Begin(
            IStepOwner owner,
            int generation,
            string source,
            AutoStep[] steps,
            int world
        )
        {
            LastStepUtc = DateTime.MinValue;
            Owner = owner;
            Generation = generation;
            Source = source;
            Steps = steps;
            World = world;
            Next = 0;
            Due = Stopwatch.GetTimestamp();
            InFlight = false;
            Dropped = false;
            WaitingAsync = false;
            ShellStep = -1;
        }

        public DateTime LastStepUtc { get; set; }
        public long EndedVersion { get; private set; } = -1;
        public DateTime EndedLastStepUtc { get; private set; }

        public void End()
        {
            EndedVersion = Version;
            EndedLastStepUtc = LastStepUtc;
            Version++;
            Owner = null;
            Source = "";
            Steps = Array.Empty<AutoStep>();
        }
    }

    // Guards Queue, Spare and nextDue. Never held while a command runs.
    private static readonly object Gate = new object();
    private static readonly List<Run> Queue = new List<Run>();
    private static readonly Queue<Run> Spare = new Queue<Run>();
    private const int MaxSpare = 64;
    private static readonly List<Run> DueNow = new List<Run>();
    private static long nextDue = long.MaxValue;
    private static readonly ConcurrentQueue<Completion> Completions = new ConcurrentQueue<Completion>();
    private const long NoDue = long.MaxValue - 1;

    private readonly struct Completion
    {
        public Completion(Run run, long version, Exception error)
        {
            Run = run;
            Version = version;
            Error = error;
        }

        public Run Run { get; }
        public long Version { get; }
        public Exception Error { get; }
    }

    /// <summary>
    /// Runs a step's command. The server plugin sets this to its structured action
    /// handler; tests set it to a recording delegate.
    /// </summary>
    public static Action<AutoStep> StepExecutor { get; set; }

    /// <summary>Receives an error that ended a run. Defaults to the debug trace.</summary>
    public static Action<Exception, string> ErrorHandler { get; set; } =
        (error, message) => Trace.WriteLine(message + ": " + error);

    /// <summary>The wall clock used for last-step times. Tests replace it.</summary>
    public static Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>
    /// Starts a run. With <paramref name="onlyIfIdle"/>, nothing starts while the
    /// owner has a run; never more than <paramref name="maxRuns"/> at once.
    /// Checking and adding happen under one lock. The first step runs on the next
    /// frame.
    /// </summary>
    public static StartResult Start(
        IStepOwner owner,
        int generation,
        string source,
        AutoStep[] steps,
        bool onlyIfIdle,
        int maxRuns,
        out RunHandle handle
    )
    {
        handle = default;
        if (steps == null || steps.Length == 0)
            return StartResult.NoSteps;

        var world = WorldSession.Current;
        if (!WorldSession.IsLoaded)
            return StartResult.NoWorld;

        lock (Gate)
        {
            if (owner != null && owner.RunGeneration != generation)
                return StartResult.Cancelled;

            var count = CountFor(owner);
            if (onlyIfIdle && count > 0)
                return StartResult.AlreadyRunning;
            if (count >= maxRuns)
                return StartResult.TooManyRuns;

            var run = Rent();
            run.Begin(owner, generation, source, steps, world);
            Enqueue(run);
            handle = new RunHandle(run, run.Version);
        }

        return StartResult.Started;
    }

    /// <summary>Starts a preset. It stops when its world unloads.</summary>
    public static bool StartPreset(string source, AutoStep[] steps)
    {
        var world = WorldSession.Current;
        if (!WorldSession.IsLoaded)
            return false;
        if (steps == null || steps.Length == 0)
            return true;

        lock (Gate)
        {
            var run = Rent();
            run.Begin(null, 0, source, steps, world);
            Enqueue(run);
        }

        return true;
    }

    /// <summary>Whether a step is due now. Cheap: one read, no lock.</summary>
    public static bool IsDue() => Stopwatch.GetTimestamp() >= Volatile.Read(ref nextDue);

    /// <summary>Whether the run behind a handle from <see cref="Start"/> is still going.</summary>
    public static bool IsGoing(RunHandle handle)
    {
        if (handle.Run is not { } run)
            return false;
        lock (Gate)
            return run.Version == handle.Version && !run.Dropped && run.IsCurrent && Queue.Contains(run);
    }

    /// <summary>Stops one run: its remaining steps do not run. A step running now finishes.</summary>
    public static void Stop(RunHandle handle)
    {
        if (handle.Run is not { } run)
            return;
        lock (Gate)
        {
            if (run.Version != handle.Version)
                return;
            var index = Queue.IndexOf(run);
            if (index < 0)
                return;
            RemoveAt(index);
            UpdateNextDue();
        }
    }

    /// <summary>When the latest step ran, also after the run ended; null when it ran none.</summary>
    public static DateTime? LastStepOf(RunHandle handle)
    {
        if (handle.Run is not { } run)
            return null;
        lock (Gate)
        {
            var time = DateTime.MinValue;
            if (run.Version == handle.Version)
                time = run.LastStepUtc;
            else if (run.EndedVersion == handle.Version)
                time = run.EndedLastStepUtc;
            return time == DateTime.MinValue ? null : time;
        }
    }

    /// <summary>Whether the owner has a run that is still going, including one whose step is running now.</summary>
    public static bool HasRuns(IStepOwner owner)
    {
        lock (Gate)
            return CountFor(owner) > 0;
    }

    /// <summary>The current runs, for listings and cancel-by-index.</summary>
    public static List<(RunHandle Handle, string Source)> Snapshot()
    {
        lock (Gate)
        {
            var result = new List<(RunHandle, string)>(Queue.Count);
            foreach (var run in Queue)
            {
                if (!run.Dropped && run.IsCurrent)
                    result.Add((new RunHandle(run, run.Version), run.Source));
            }
            return result;
        }
    }

    /// <summary>One run, as shown by listings and used for cancel-by-index.</summary>
    public readonly struct RunInfo
    {
        internal RunInfo(Run run)
        {
            Handle = new RunHandle(run, run.Version);
            Owner = run.Owner;
            Source = run.Source;
            StepIndex = run.Next;
            StepCount = run.Steps.Length;
            Waiting = run.WaitingAsync;
            LastStepUtc = run.LastStepUtc == DateTime.MinValue ? null : run.LastStepUtc;
        }

        public RunHandle Handle { get; }
        public IStepOwner Owner { get; }
        public string Source { get; }
        public int StepIndex { get; }
        public int StepCount { get; }
        public bool Waiting { get; }
        public DateTime? LastStepUtc { get; }
    }

    /// <summary>The current runs, with their progress, for chat, UI and cancel-by-index.</summary>
    public static List<RunInfo> SnapshotDetails()
    {
        lock (Gate)
        {
            var result = new List<RunInfo>(Queue.Count);
            foreach (var run in Queue)
            {
                if (!run.Dropped && run.IsCurrent)
                    result.Add(new RunInfo(run));
            }
            return result;
        }
    }

    /// <summary>Drops the runs an owner's Cancel ended: those from before its current generation.</summary>
    public static void Drop(IStepOwner owner)
    {
        if (owner == null)
            return;
        lock (Gate)
        {
            var current = owner.RunGeneration;
            for (var i = Queue.Count - 1; i >= 0; i--)
            {
                var run = Queue[i];
                if (ReferenceEquals(run.Owner, owner) && run.Generation != current)
                    RemoveAt(i);
            }
            UpdateNextDue();
        }
    }

    /// <summary>Drops every run. Called when the world unloads, after <see cref="WorldSession.End"/>.</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            for (var i = Queue.Count - 1; i >= 0; i--)
                RemoveAt(i);
            Volatile.Write(ref nextDue, long.MaxValue);
        }
    }

    /// <summary>
    /// Drops the runs of a world that is no longer the current one and keeps those started for the
    /// current world, which may already be queued when the first update of a new world comes.
    /// </summary>
    public static void DropOtherWorlds()
    {
        lock (Gate)
        {
            for (var i = Queue.Count - 1; i >= 0; i--)
            {
                if (Queue[i].World != WorldSession.Current)
                    RemoveAt(i);
            }
            UpdateNextDue();
        }
    }

    /// <summary>
    /// Wakes a run whose background waiter finished. Called from the waiter thread;
    /// the completion is applied by <see cref="Update"/> on the game thread. A
    /// completion from a cancelled, recycled or old-world run is discarded.
    /// </summary>
    public static void PostCompletion(RunHandle handle, Exception error = null)
    {
        if (handle.Run is not { } run)
            return;
        Completions.Enqueue(new Completion(run, handle.Version, error));
        Volatile.Write(ref nextDue, 0);
    }

    private static void DrainCompletions()
    {
        if (Completions.IsEmpty)
            return;

        var now = Stopwatch.GetTimestamp();
        while (Completions.TryDequeue(out Completion completion))
        {
            Exception completionError = null;
            string source = null;
            lock (Gate)
            {
                var run = completion.Run;
                if (
                    run.Version != completion.Version
                    || run.Dropped
                    || !run.WaitingAsync
                    || !run.IsCurrent
                    || !Queue.Contains(run)
                )
                    continue;

                run.WaitingAsync = false;
                run.Due = now;
                run.InFlight = false;
                run.StopShell();
                completionError = completion.Error;
                source = run.Source;
            }

            if (completionError != null)
                ErrorHandler?.Invoke(completionError, $"{source} shell script failed");
        }

        lock (Gate)
            UpdateNextDue();
    }

    /// <summary>Runs every step that is due. Called every frame on the game thread.</summary>
    public static void Update()
    {
        DrainCompletions();

        var now = Stopwatch.GetTimestamp();
        if (now < Volatile.Read(ref nextDue))
            return;

        lock (Gate)
        {
            foreach (var run in Queue)
            {
                if (run.InFlight || run.Due > now)
                    continue;
                run.InFlight = true;
                DueNow.Add(run);
            }
            UpdateNextDue();
        }

        // Earliest first, so steps due in the same frame keep their order.
        for (var i = 1; i < DueNow.Count; i++)
        {
            var run = DueNow[i];
            var j = i - 1;
            while (j >= 0 && DueNow[j].Due > run.Due)
            {
                DueNow[j + 1] = DueNow[j];
                j--;
            }
            DueNow[j + 1] = run;
        }

        try
        {
            foreach (var run in DueNow)
            {
                try
                {
                    RunStep(run);
                }
                catch (Exception e)
                {
                    ErrorHandler?.Invoke(e, $"{run.Source} stopped after an error");
                    lock (Gate)
                        Finish(run);
                }
            }
        }
        finally
        {
            DueNow.Clear();
        }
    }

    private static void RunStep(Run run)
    {
        bool stopped;
        bool current;
        lock (Gate)
        {
            stopped = run.Dropped;
            current = run.IsCurrent;
        }
        if (stopped || !current)
        {
            lock (Gate)
                Finish(run);
            return;
        }

        if (run.WaitingAsync)
        {
            lock (Gate)
                run.InFlight = false;
            return;
        }

        if (run.Next < run.Steps.Length)
        {
            var step = run.Steps[run.Next];
            if (
                run.ShellStep != run.Next
                && !string.IsNullOrWhiteSpace(step.ShellScript)
            )
            {
                run.ShellStep = run.Next;
                if (StartShell(run, step))
                {
                    lock (Gate)
                    {
                        run.WaitingAsync = true;
                        run.Due = NoDue;
                        run.InFlight = false;
                    }
                    return;
                }
            }

            try
            {
                // A world change while the shell ran makes this step stale.
                bool stillCurrent;
                lock (Gate)
                    stillCurrent = run.IsCurrent && !run.Dropped;
                if (stillCurrent)
                    StepExecutor?.Invoke(step);
            }
            catch (Exception e)
            {
                ErrorHandler?.Invoke(e, $"{run.Source} failed to run '{step.Command}'");
            }

            lock (Gate)
                run.LastStepUtc = UtcNow();
        }

        lock (Gate)
        {
            if (run.Dropped || run.Next >= run.Steps.Length || !run.IsCurrent)
            {
                Finish(run);
                return;
            }

            run.Due = DueAfter(run.Steps[run.Next].Delay);
            run.Next++;
            run.ShellStep = -1;
            run.InFlight = false;
            if (run.Due < nextDue)
                Volatile.Write(ref nextDue, run.Due);
        }
    }

    private static bool StartShell(Run run, AutoStep step)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                startInfo.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                startInfo.Arguments = "/c " + step.ShellScript;
            }
            else
            {
                startInfo.FileName = "/bin/sh";
                startInfo.Arguments = "-c \"" + ReplaceOrdinal(step.ShellScript, "\"", "\\\"") + "\"";
            }

            if (!run.Launch(startInfo))
                return false;
        }
        catch (Exception e)
        {
            ErrorHandler?.Invoke(e, $"{run.Source} failed to start a shell script");
            return false;
        }

        Process process = run.Shell;

        RunHandle handle = new RunHandle(run, run.Version);
        int timeoutMs =
            step.ShellTimeoutSeconds > 0
                ? (int)Math.Min(step.ShellTimeoutSeconds * 1000L, int.MaxValue)
                : Timeout.Infinite;

        _ = Task.Run(() =>
        {
            Exception error = null;
            try
            {
                if (!process.WaitForExit(timeoutMs))
                {
                    Exception killError = null;
                    try
                    {
                        process.Kill();
                    }
                    catch (Exception e)
                    {
                        killError = e;
                    }
                    error = new TimeoutException("shell script timed out", killError);
                }
            }
            catch (Exception e)
            {
                error = e;
            }

            PostCompletion(handle, error);
        });

        return true;
    }

    private static int CountFor(IStepOwner owner)
    {
        var count = 0;
        foreach (var run in Queue)
        {
            if (ReferenceEquals(run.Owner, owner) && !run.Dropped && run.IsCurrent)
                count++;
        }
        return count;
    }

    private static Run Rent() => Spare.Count > 0 ? Spare.Dequeue() : new Run();

    private static void Enqueue(Run run)
    {
        Queue.Add(run);
        if (run.Due < nextDue)
            Volatile.Write(ref nextDue, run.Due);
    }

    private static void RemoveAt(int index)
    {
        var run = Queue[index];
        Queue.RemoveAt(index);
        if (run.InFlight)
            run.Dropped = true;
        else
            Recycle(run);
    }

    private static void Finish(Run run)
    {
        Queue.Remove(run);
        run.InFlight = false;
        run.StopShell();
        Recycle(run);
        UpdateNextDue();
    }

    private static void Recycle(Run run)
    {
        run.StopShell();
        run.End();
        if (Spare.Count < MaxSpare)
            Spare.Enqueue(run);
    }

    private static void UpdateNextDue()
    {
        var next = long.MaxValue;
        foreach (var run in Queue)
        {
            if (!run.InFlight && run.Due < next)
                next = run.Due;
        }
        Volatile.Write(ref nextDue, next);
    }

    private static long DueAfter(TimeSpan delay)
    {
        var now = Stopwatch.GetTimestamp();
        var ticks = delay.TotalSeconds * Stopwatch.Frequency;
        return ticks >= long.MaxValue - now ? long.MaxValue - 1 : now + (long)ticks;
    }
}
