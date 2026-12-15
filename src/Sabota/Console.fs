module Sabota.Console

open System
open System.Diagnostics
open Sabota.Files
open Sabota.KernelFunctions
open Sabota.WorkspaceTypes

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