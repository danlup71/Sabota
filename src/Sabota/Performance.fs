module Sabota.Performance

open System
open System.Diagnostics
open Sabota.FilesTypes
open Sabota.KernelFunctions
open Sabota.MutationTypes
open Sabota.PerformanceTypes
open Sabota.WorkspaceTypes

type TimingEntry = Sabota.PerformanceTypes.TimingEntry
type TimingCollector = Sabota.PerformanceTypes.TimingCollector

/// Create a new empty timing collector
let createTimeCollector () : TimingCollector =
    { entries = ResizeArray() }

/// Record a completed phase with its elapsed time
let record (collector : TimingCollector) (phase : string) (elapsed : TimeSpan) : unit =
    collector.entries.Add({ Phase = phase; Elapsed = elapsed })

/// Stop a stopwatch and record the phase
let stopAndRecord (collector : TimingCollector) (phase : string) (sw : Stopwatch) : TimeSpan =
    sw.Stop()
    record collector phase sw.Elapsed
    sw.Elapsed

/// Start a new stopwatch for a phase
let startTimer () : Stopwatch =
    Stopwatch.StartNew()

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
let printTimingSummary (collector : TimingCollector) (overallElapsed : TimeSpan) : unit =
    let entries = collector.entries |> Seq.toList

    let printfnColor (color: ConsoleColor) text : unit =
        Console.ForegroundColor <- color
        printfn text
        Console.ResetColor()

    if List.isEmpty entries then
        printfnColor ConsoleColor.Cyan $"\nPerformance: no timing data collected (overall {formatTime overallElapsed})"
    else
        let groups = groupByPhase entries
        let measuredTotal =
            groups
            |> List.fold (fun acc (_, _, total, _) -> acc + total) TimeSpan.Zero
        let overhead = overallElapsed - measuredTotal

        printfnColor ConsoleColor.Cyan $"\n===== Performance Summary ====="
        printfnColor ConsoleColor.Cyan $"Overall time: {formatTime overallElapsed}"
        printfn ""

        // Header
        printfn "  %-25s %8s %12s %12s" "Phase" "Count" "Total" "Avg"
        printfn "  %s" (String('-', 62))

        // Per-phase rows
        groups
        |> List.iter (fun (phase, count, total, avg) ->
            printfn "  %-25s %8d %12s %12s" phase count (formatTime total) (formatTime avg)
        )

        printfn "  %s" (String('-', 62))
        
        // Overhead
        if overhead > TimeSpan.Zero then
            printfn "  %-25s %12s" "Unmeasured overhead" (formatTime overhead)
        else
            printfn "  %-25s %12s" "Unmeasured overhead" "0ms"

        printfnColor ConsoleColor.Cyan "==============================="

let printMutationDiscoverySummary (summary: MutationDiscoverySummary) (categoryDiscoveries: MutationCategoryDiscovery list) =
    printColor ConsoleColor.Gray "**************************************************"
    printColor ConsoleColor.Cyan $"  Discovered {summary.TotalMutations} candidates across {summary.TotalFiles} files..."
    categoryDiscoveries
    |> List.iter (fun categoryDiscovery ->
        let candidateCount = categoryDiscovery.Files |> List.sumBy (fun file -> file.Candidates.Length)
        printColor ConsoleColor.Gray $"    {string categoryDiscovery.Category,-20} {candidateCount}"
    )
    printColor ConsoleColor.Gray "**************************************************"

let private outcomeLabel (outcome: TestRunnerOutcome) : string * ConsoleColor =
    match outcome with
    | TestRunnerOutcome.BuildFailed -> "BUILD FAILED", ConsoleColor.DarkGray
    | TestRunnerOutcome.BuildTimedOut -> "BUILD TIMED OUT", ConsoleColor.Yellow
    | TestRunnerOutcome.TestsFailed -> "KILLED", ConsoleColor.DarkGreen
    | TestRunnerOutcome.TestsPassed -> "SURVIVED", ConsoleColor.Red
    | TestRunnerOutcome.TestsTimedOut -> "TIMED OUT", ConsoleColor.Yellow

let internal printProgressPrefix (progress: MutationAnalysisProgress) (line: int, kind: string) =
    progress.TestsCompleted <- progress.TestsCompleted + 1
    let prefix = $"  [{progress.TestsCompleted}/{progress.TotalTests}] ln. {line,-3} testing {kind,-20} -> "
    System.Console.Write prefix

let internal printProgressSuffix (progress: MutationAnalysisProgress) (outcome: TestRunnerOutcome, testSw: Stopwatch) =
    progress.TotalTestTime <- progress.TotalTestTime + testSw.Elapsed
    let label, color = outcomeLabel outcome
    let avgSeconds = progress.TotalTestTime.TotalSeconds / double progress.TestsCompleted
    let remaining = progress.TotalTests - progress.TestsCompleted

    let etaSeconds =
        if remaining > 0 then
            avgSeconds * double remaining
        else
            0.0
    let lastSeconds = testSw.Elapsed.TotalSeconds
    System.Console.ForegroundColor <- color
    System.Console.Write label
    System.Console.ResetColor()
    printfn $" | Last: {formatSecondsToTime lastSeconds} | Avg: {formatSecondsToTime avgSeconds} | ETA: {formatSecondsToTime etaSeconds}"
