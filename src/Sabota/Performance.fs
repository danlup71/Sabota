module Sabota.Performance

open System
open System.Diagnostics
open Sabota.FilesTypes
open Sabota.Console
open Sabota.KernelFunctions
open Sabota.MutationTypes
open Sabota.PerformanceTypes
open Sabota.VisitorTypes
open Sabota.WorkspaceTypes


/// Create a new empty timing collector
let instrumentCreateTimeCollector () : TimingCollector =
    { entries = ResizeArray() }

/// Record a completed phase with its elapsed time
let record (collector : TimingCollector) (phase : string) (elapsed : TimeSpan) : unit =
    collector.entries.Add({ Phase = phase; Elapsed = elapsed })

/// Stop a stopwatch and record the phase
let instrumentStopAndRecord (collector : TimingCollector) (phase : string) (sw : Stopwatch) : TimeSpan =
    sw.Stop()
    record collector phase sw.Elapsed
    sw.Elapsed

/// Group entries by phase and compute count, total, and average
let private groupByPhase (entries : TimingEntry list) : (string * int * TimeSpan * TimeSpan) list =
    entries
    |> Seq.groupBy (fun e -> e.Phase)
    |> Seq.map (fun (phase, group) ->
        let count = Seq.length group
        let total = group |> Seq.fold (fun acc e -> acc + e.Elapsed) TimeSpan.Zero
        let avgTicks = total.Ticks / int64 count
        (phase, count, total, TimeSpan.FromTicks(avgTicks))
    )
    |> Seq.sortBy (fun (_, _, total, _) -> -total.TotalMilliseconds)
    |> Seq.toList

/// Format a TimeSpan as a human-readable string
let private formatTime (ts : TimeSpan) : string =
    if ts.TotalSeconds >= 1.0 then
        formatSecondsToTime ts.TotalSeconds
    else
        $"%.0f{ts.TotalMilliseconds}ms"

/// Print the timing summary to the console
let instrumentPrintTimingSummary (collector : TimingCollector) (overallElapsed : TimeSpan) : unit =
    let entries = collector.entries |> Seq.toList

    if List.isEmpty entries then
        printColor ConsoleColor.Cyan $"\nPerformance: no timing data collected (overall {formatTime overallElapsed})"
    else
        let groups = groupByPhase entries
        let measuredTotal =
            groups
            |> List.fold (fun acc (_, _, total, _) -> acc + total) TimeSpan.Zero
        let overhead = overallElapsed - measuredTotal

        printColor ConsoleColor.Cyan $"\n===== Performance Summary ====="
        printColor ConsoleColor.Cyan $"Overall time: {formatTime overallElapsed}"
        stdPrint ""

        // Header
        stdPrint "  %-35s %8s %12s %12s" "Phase" "Count" "Total" "Avg"
        stdPrint $"  %s{String('-', 72)}"

        // Per-phase rows
        groups
        |> List.iter (fun (phase, count, total, avg) ->
            stdPrint $"  %-35s{phase} %8d{count} %12s{formatTime total} %12s{formatTime avg}"
        )

        stdPrint $"  %s{String('-', 72)}"

        // Overhead
        if overhead > TimeSpan.Zero then
            stdPrint "  %-25s %12s" "Unmeasured overhead" (formatTime overhead)
        else
            stdPrint "  %-25s %12s" "Unmeasured overhead" "0ms"

        printColor ConsoleColor.Cyan "==============================="

let instrumentPrintMutationDiscoverySummary (summary: DiscoverySummary) (categoryDiscoveries: MutationCategoryDiscovery list) =
    printColor ConsoleColor.Gray "**************************************************"
    printColor ConsoleColor.Cyan $"  Discovered {summary.TotalMutations} candidates across {summary.TotalFiles} files..."
    categoryDiscoveries
    |> List.iter (fun categoryDiscovery ->
        let candidateCount = categoryDiscovery.Files |> List.sumBy (fun file -> file.Candidates.Length)
        printColor ConsoleColor.Gray $"    {string categoryDiscovery.Category,-20} {candidateCount}"
    )
    printColor ConsoleColor.Gray "**************************************************"

let private outcomeLabel (outcome: RunnerOutcome) : string * ConsoleColor =
    match outcome with
    | RunnerOutcome.OutcomeBuildFailed -> "BUILD FAILED", ConsoleColor.DarkGray
    | RunnerOutcome.OutcomeBuildTimedOut -> "BUILD TIMED OUT", ConsoleColor.Yellow
    | RunnerOutcome.OutcomeTestsFailed -> "KILLED", ConsoleColor.DarkGreen
    | RunnerOutcome.OutcomeTestsPassed -> "SURVIVED", ConsoleColor.Red
    | RunnerOutcome.OutcomeTestsTimedOut -> "TIMED OUT", ConsoleColor.Yellow

let internal instrumentPrintProgress (overwrite: bool) (progress: MutationAnalysisProgress) (overallProgress: MutationAnalysisOverallProgress) (line: int, kind: MutationKind) (outcome: RunnerOutcome, testSw: Stopwatch) =
    progress.TestsCompleted <- progress.TestsCompleted + 1
    overallProgress.AnalyzedCandidates <- overallProgress.AnalyzedCandidates + 1
    progress.TotalTestTime <- progress.TotalTestTime + testSw.Elapsed
    let label, color = outcomeLabel outcome
    let kindName =
        match kind with
        | BuiltIn builtInKind -> string builtInKind
        | Custom name -> name
    let avgSeconds = progress.TotalTestTime.TotalSeconds / double progress.TestsCompleted
    let remaining = progress.TotalTests - progress.TestsCompleted

    let etaSeconds =
        if remaining > 0 then
            avgSeconds * double remaining
        else
            0.0
    let lastSeconds = testSw.Elapsed.TotalSeconds
    let prefix = $"  [{kindName} {progress.TestsCompleted}/{progress.TotalTests} | {overallProgress.AnalyzedCandidates}/{overallProgress.TotalCandidates}] ln. {line,-3}  -> "
    let suffix = $" | Last: {formatSecondsToTime lastSeconds} | Avg: {formatSecondsToTime avgSeconds} | ETA: {formatSecondsToTime etaSeconds}"
    printProgressLine overwrite prefix color label suffix

let internal instrumentStartTracking() =
    Stopwatch.StartNew()