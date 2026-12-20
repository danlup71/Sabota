module Sabota.Console

open System
open System.Diagnostics
open Sabota.FilesTypes
open Sabota.WorkspaceTypes

type private OutcomeCounts =
    { mutable BuildFailed: int
      mutable Killed: int
      mutable Survived: int
      mutable TimedOut: int }

type private LiveProgressDisplay =
    { mutable BuildingCategory: string
      mutable CurrentFile: string
      mutable CurrentMutation: string
      mutable CurrentCandidate: int
      mutable CompletedCandidates: int
      TotalCandidates: int
      Counts: OutcomeCounts
      ElapsedBeforeDisplay: TimeSpan
      Timer: Stopwatch }

let mutable private overwriteOutput = false
let mutable private previousProgressLineLength = 0
let mutable private liveProgressDisplay: LiveProgressDisplay option = None
let mutable private overwriteDisplayInitialized = false

let configureOutput (overwrite: bool) =
    overwriteOutput <- overwrite

let finishOutputLine () =
    if overwriteOutput then
        match liveProgressDisplay with
        | Some _ when overwriteDisplayInitialized && not Console.IsOutputRedirected -> Console.WriteLine()
        | None when previousProgressLineLength > 0 -> Console.WriteLine()
        | _ -> ()

        liveProgressDisplay <- None
        overwriteDisplayInitialized <- false
        previousProgressLineLength <- 0
    elif previousProgressLineLength > 0 then
        previousProgressLineLength <- 0

let printColor (color: ConsoleColor) format =
    Printf.kprintf (fun text ->
        if not (overwriteOutput && liveProgressDisplay.IsSome) then
            finishOutputLine ()
            Console.ForegroundColor <- color
            Console.WriteLine text
            Console.ResetColor()) format
    
let write (color: ConsoleColor) (text: string) =
    Console.ForegroundColor <- color
    Console.Write text
    Console.ResetColor()
    
let stdWrite (text: string) =
    Console.Write text
 
let stdPrint format =
    Printf.kprintf (fun text ->
        if not (overwriteOutput && liveProgressDisplay.IsSome) then
            finishOutputLine ()
            Console.WriteLine text) format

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

let private maximumOverwriteLineLength () =
    if Console.IsOutputRedirected then
        120
    else
        try
            max 1 (Console.WindowWidth - 1)
        with _ ->
            120

let private fitOverwriteLine (text: string) =
    let maximumLength = maximumOverwriteLineLength ()
    if text.Length <= maximumLength then text
    elif maximumLength = 1 then "…"
    else $"{text.Substring(0, maximumLength - 1)}…"

let private liveProgressLabelWidth = "Processing:".Length

let private liveProgressLabel (label: string) =
    $"{label.PadRight(liveProgressLabelWidth)} "

let private writeOverwriteSegments (segments: (ConsoleColor option * string) list) =
    let lineLength = segments |> List.sumBy (fun (_, text) -> text.Length)
    let maximumLength = maximumOverwriteLineLength ()
    let contentLength = if lineLength <= maximumLength then lineLength else maximumLength - 1
    let mutable remainingLength = contentLength

    for color, text in segments do
        let visibleLength = min remainingLength text.Length
        if visibleLength > 0 then
            let visibleText = text.Substring(0, visibleLength)
            match color with
            | Some color -> write color visibleText
            | None -> Console.Write visibleText
            remainingLength <- remainingLength - visibleLength

    if lineLength > maximumLength then Console.Write "…"

let private writeTotalCounts (display: LiveProgressDisplay) =
    [ None, liveProgressLabel "Outcome:"
      Some ConsoleColor.DarkGray, $"Build failed: {display.Counts.BuildFailed}"
      None, " | "
      Some ConsoleColor.DarkGreen, $"Killed: {display.Counts.Killed}"
      None, " | "
      Some ConsoleColor.Red, $"Survived: {display.Counts.Survived}"
      None, " | "
      Some ConsoleColor.Yellow, $"Timed out: {display.Counts.TimedOut}" ]
    |> writeOverwriteSegments

let private formatDuration (duration: TimeSpan) =
    let totalSeconds = max 0 (int duration.TotalSeconds)
    let hours = totalSeconds / 3600
    let minutes = (totalSeconds % 3600) / 60
    let seconds = totalSeconds % 60
    sprintf "%02d:%02d:%02d" hours minutes seconds

let private elapsedAndEta (display: LiveProgressDisplay) =
    let elapsed = display.ElapsedBeforeDisplay + display.Timer.Elapsed
    let eta =
        if display.CompletedCandidates <= 0 then
            "calculating"
        elif display.CompletedCandidates >= display.TotalCandidates then
            "complete"
        else
            let remaining = display.TotalCandidates - display.CompletedCandidates
            TimeSpan.FromSeconds(elapsed.TotalSeconds / double display.CompletedCandidates * double remaining)
            |> formatDuration

    elapsed, eta

let private progressBarSegments (current: int) (total: int) =
    let targetLineWidth = int (Math.Round(double (maximumOverwriteLineLength ()) * 0.7))
    let surroundingTextWidth = (liveProgressLabel "Progress:" + "[").Length + "] 100%".Length
    let width = max 1 (targetLineWidth - surroundingTextWidth)
    let progress = if total > 0 then min total (max 0 current) else 0
    let filled = if total > 0 then int (Math.Round(double progress / double total * double width)) else 0
    let count = $"{progress}/{total}"
    let labelStart = max 0 ((width - count.Length) / 2)

    Array.init width (fun index ->
        if index >= labelStart && index < labelStart + count.Length then
            Some ConsoleColor.Yellow, string count[index - labelStart]
        elif index < filled then
            Some ConsoleColor.DarkGray, "#"
        else
            None, "-"
    )
    |> Array.toList

let private progressBar (current: int) (total: int) =
    progressBarSegments current total
    |> List.map snd
    |> String.concat ""

let private writeProgressBar (display: LiveProgressDisplay) =
    let progress = if display.TotalCandidates > 0 then min display.TotalCandidates display.CurrentCandidate else 0
    let percentage =
        if display.TotalCandidates > 0 then
            int (Math.Round(double progress / double display.TotalCandidates * 100.0))
        else
            0

    [ None, (liveProgressLabel "Progress:" + "[") ]
    @ progressBarSegments progress display.TotalCandidates
    @ [ None, sprintf "] %d%%" percentage ]
    |> writeOverwriteSegments

let private writeElapsedAndEta (display: LiveProgressDisplay) =
    let elapsed, eta = elapsedAndEta display

    [ None, liveProgressLabel "Elapsed:"
      Some ConsoleColor.DarkYellow, formatDuration elapsed
      None, " | ETA: "
      Some ConsoleColor.DarkYellow, eta ]
    |> writeOverwriteSegments

let private processingLine (display: LiveProgressDisplay) =
    let category =
        if String.IsNullOrWhiteSpace display.BuildingCategory then
            "Waiting for category"
        else
            display.BuildingCategory

    let prefix = liveProgressLabel "Processing:" + category

    if String.IsNullOrWhiteSpace display.CurrentFile then
        fitOverwriteLine prefix
    else
        let pathPrefix = $"{prefix} - "
        let pathLength = maximumOverwriteLineLength () - pathPrefix.Length
        let displayedPath =
            if pathLength <= 0 then ""
            elif display.CurrentFile.Length <= pathLength then display.CurrentFile
            elif pathLength = 1 then "…"
            else $"…{display.CurrentFile.Substring(display.CurrentFile.Length - pathLength + 1)}"

        fitOverwriteLine (pathPrefix + displayedPath)

let private writeLiveProgressLine (display: LiveProgressDisplay) (index: int) (line: string) =
    if index = 0 then
        write ConsoleColor.Cyan line
    elif index = 2 then
        writeProgressBar display
    elif index = 3 then
        writeTotalCounts display
    elif index = 4 then
        writeElapsedAndEta display
    else
        Console.Write line

let private liveProgressLines (display: LiveProgressDisplay) =
    let progress = if display.TotalCandidates > 0 then min display.TotalCandidates display.CurrentCandidate else 0
    let percentage = if display.TotalCandidates > 0 then int (Math.Round(double progress / double display.TotalCandidates * 100.0)) else 0
    let elapsed, eta = elapsedAndEta display

    [
        processingLine display
        fitOverwriteLine (liveProgressLabel "Mutation:" + display.CurrentMutation)
        fitOverwriteLine (sprintf "%s[%s] %d%%" (liveProgressLabel "Progress:") (progressBar progress display.TotalCandidates) percentage)
        fitOverwriteLine (liveProgressLabel "Outcome:" + $"Build failed: {display.Counts.BuildFailed} | Killed: {display.Counts.Killed} | Survived: {display.Counts.Survived} | Timed out: {display.Counts.TimedOut}")
        fitOverwriteLine (liveProgressLabel "Elapsed:" + $"{formatDuration elapsed} | ETA: {eta}")
    ]

let private writeLiveProgress (display: LiveProgressDisplay) =
    let lines = liveProgressLines display

    if Console.IsOutputRedirected then
        lines
        |> List.iteri (fun index line ->
            writeLiveProgressLine display index line
            Console.WriteLine())
    elif overwriteDisplayInitialized then
        Console.Write "\u001b[4A\r"
        lines
        |> List.iteri (fun index line ->
            Console.Write "\u001b[2K"
            writeLiveProgressLine display index line
            if index < lines.Length - 1 then Console.WriteLine())
    else
        lines
        |> List.iteri (fun index line ->
            writeLiveProgressLine display index line
            if index < lines.Length - 1 then Console.WriteLine())

    overwriteDisplayInitialized <- true

let startProgressDashboard (totalCandidates: int) (elapsedBeforeDisplay: TimeSpan) =
    if overwriteOutput && totalCandidates > 0 then
        let display =
            { BuildingCategory = ""
              CurrentFile = ""
              CurrentMutation = "Waiting for mutation"
              CurrentCandidate = 0
              CompletedCandidates = 0
              TotalCandidates = totalCandidates
              Counts = { BuildFailed = 0; Killed = 0; Survived = 0; TimedOut = 0 }
              ElapsedBeforeDisplay = elapsedBeforeDisplay
              Timer = Stopwatch.StartNew() }

        liveProgressDisplay <- Some display
        overwriteDisplayInitialized <- false
        writeLiveProgress display

let setBuildingCategory (category: string) =
    if overwriteOutput then
        match liveProgressDisplay with
        | Some display ->
            display.BuildingCategory <- category
            display.CurrentFile <- ""
            display.CurrentMutation <- "Waiting for mutation"
            display.CurrentCandidate <- display.CompletedCandidates
            writeLiveProgress display
        | None -> ()

let writeBuilding (color: ConsoleColor) (text: string) =
    if overwriteOutput then
        match liveProgressDisplay with
        | Some display -> writeLiveProgress display
        | None -> ()
    else
        printMessage color text

let writeProgressStarting (filePath: string) (category: string) (mutationName: string) (currentCandidate: int) (totalCandidates: int) =
    if overwriteOutput then
        match liveProgressDisplay with
        | Some display ->
            display.CurrentFile <- filePath
            display.CurrentMutation <- mutationName
            display.CurrentCandidate <- min totalCandidates currentCandidate
            writeLiveProgress display
        | None -> ()

let recordCandidateOutcome (completedCandidates: int) (outcome: RunnerOutcome) =
    if overwriteOutput then
        match liveProgressDisplay with
        | Some display ->
            match outcome with
            | RunnerOutcome.OutcomeBuildFailed -> display.Counts.BuildFailed <- display.Counts.BuildFailed + 1
            | RunnerOutcome.OutcomeBuildTimedOut
            | RunnerOutcome.OutcomeTestsTimedOut -> display.Counts.TimedOut <- display.Counts.TimedOut + 1
            | RunnerOutcome.OutcomeTestsFailed -> display.Counts.Killed <- display.Counts.Killed + 1
            | RunnerOutcome.OutcomeTestsPassed -> display.Counts.Survived <- display.Counts.Survived + 1

            display.CompletedCandidates <- completedCandidates
            display.CurrentCandidate <- completedCandidates
            writeLiveProgress display
        | None -> ()

let recordBuildFailedMutations (count: int) (completedCandidates: int) =
    if overwriteOutput then
        match liveProgressDisplay with
        | Some display ->
            display.Counts.BuildFailed <- display.Counts.BuildFailed + count
            display.CompletedCandidates <- completedCandidates
            display.CurrentCandidate <- completedCandidates
            display.CurrentMutation <- "Build failures recorded"
            writeLiveProgress display
        | None -> ()

let internal printProgress (progress: ProgressLine) =

    if overwriteOutput then
        match liveProgressDisplay with
        | Some _ -> recordCandidateOutcome progress.OverallProgress.AnalyzedCandidates progress.Outcome
        | None ->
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