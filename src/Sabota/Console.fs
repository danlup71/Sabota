module Sabota.Console

open System
open Sabota.FilesTypes
open Sabota.WorkspaceTypes

let mutable private overwriteOutput = false
let mutable private previousProgressLineLength = 0

let configureOutput (overwrite: bool) =
    overwriteOutput <- overwrite

let finishOutputLine () =
    if overwriteOutput && previousProgressLineLength > 0 then
        Console.WriteLine()
        previousProgressLineLength <- 0

let printColor (color: ConsoleColor) text =
    finishOutputLine ()
    Console.ForegroundColor <- color
    let result = printfn text
    Console.ResetColor()
    result
    
let write (color: ConsoleColor) (text: string) =
    Console.ForegroundColor <- color
    Console.Write text
    Console.ResetColor()
    
let stdWrite (text: string) =
    Console.Write text
 
let stdPrint text =
    finishOutputLine ()
    printfn text

type internal ProgressLine =
    { MutationName: string
      Progress: MutationAnalysisProgress
      OverallProgress: MutationAnalysisOverallProgress
      SourceLine: int
      Outcome: RunnerOutcome
      Last: string
      Average: string
      Eta: string }

let private outcomeLabel (outcome: RunnerOutcome) : string * ConsoleColor =
    match outcome with
    | RunnerOutcome.OutcomeBuildFailed -> "BUILD FAILED", ConsoleColor.DarkGray
    | RunnerOutcome.OutcomeBuildTimedOut -> "BUILD TIMED OUT", ConsoleColor.Yellow
    | RunnerOutcome.OutcomeTestsFailed -> "KILLED", ConsoleColor.DarkGreen
    | RunnerOutcome.OutcomeTestsPassed -> "SURVIVED", ConsoleColor.Red
    | RunnerOutcome.OutcomeTestsTimedOut -> "TIMED OUT", ConsoleColor.Yellow

let printMessage (color: ConsoleColor) (text: string) =
    if overwriteOutput then
        ()
    else
        previousProgressLineLength <- 0
        write color text
        Console.WriteLine()

let internal printProgress (progress: ProgressLine) =

    if overwriteOutput then
        let prefix =
            $"  [{progress.MutationName} Overall {progress.OverallProgress.AnalyzedCandidates}/{progress.OverallProgress.TotalCandidates}] ln. {progress.SourceLine,-3}  -> "
        let suffix = $" | Last: {progress.Last} | Avg: {progress.Average} | ETA: {progress.Eta}"
        let label, color = outcomeLabel progress.Outcome
        let lineLength = prefix.Length + label.Length + suffix.Length

        Console.Write "\r"

        stdWrite prefix
        write color label
        stdWrite suffix

        if previousProgressLineLength > lineLength then
            Console.Write(String(' ', previousProgressLineLength - lineLength))
        previousProgressLineLength <- lineLength
    else
        let prefix =
            $"  [{progress.MutationName} {progress.Progress.TestsCompleted}/{progress.Progress.TotalTests} | {progress.OverallProgress.AnalyzedCandidates}/{progress.OverallProgress.TotalCandidates}] ln. {progress.SourceLine,-3}  -> "
        let suffix = $" | Last: {progress.Last} | Avg: {progress.Average} | ETA: {progress.Eta}"
        let label, color = outcomeLabel progress.Outcome
        let lineLength = prefix.Length + label.Length + suffix.Length

        previousProgressLineLength <- 0

        stdWrite prefix
        write color label
        stdWrite suffix

        Console.WriteLine()

let estdPrint text =
    eprintfn text
    
(*    
My suggestion

1. Overall progress

Completed mutations / total
KILLED, SURVIVED, BUILD FAILED, TIMED OUT
Overall elapsed time and ETA

2. Category progress

One line per active category, showing:

Building: current category if bulding
File currently being processed: category / mutation
Progress bar percentage filled ( [#index / total] number in the middle )
Total [ x: build failed  y:killed j:survivor z:timeOut] 
Overall elapsed time and ETA


One important architectural decision
Workers should never write directly to the console.

Instead:

Workers update their progress state.
One console renderer reads that state.
Only the renderer writes to the terminal.

That avoids interleaved output and keeps reporting independent of execution.

I'd also support two modes:

Interactive terminal: fixed lines, refreshed in place.
Redirected output / CI: ordinary log lines without cursor manipulation.

.NET provides Console.IsOutputRedirected to distinguish redirected output.

About the refresh

I'd suggest:

Refresh around 4 times per second.
Update the current file or mutation description only when it changes.
Keep the final summary permanently visible when execution finishes.    *)