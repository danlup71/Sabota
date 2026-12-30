module Sabota.Infrastructure.Console

open System
open System.Threading
open Sabota.Model.KernelFunctions
open Sabota.Types.AliasTypes
open Sabota.Model.Progress
open Sabota.Types.PerformanceTypes
open Sabota.Types.VisitorTypes
open Sabota.Types.WorkspaceTypes

let private consoleSyncRoot = obj ()
let mutable private overwriteOutput = false
let mutable private previousProgressLineLength = 0
let mutable private dashboardHasStarted = false
let mutable private lastRenderedProgressLines: string list option = None
let mutable private previousCursorVisibility: bool option = None

type private EtaEstimate =
    { CompletedCandidates: Count
      TotalCandidates: Count
      RunStartedAt: DateTimeOffset
      ElapsedBeforeStart: TimeSpan
      Value: string }

let mutable private lastEtaEstimate: EtaEstimate option = None

let private hideCursorUnsafe () =
    if not Console.IsOutputRedirected && previousCursorVisibility.IsNone then
        try
            let cursorWasVisible = Console.CursorVisible
            Console.CursorVisible <- false
            previousCursorVisibility <- Some cursorWasVisible
        with _ -> ()

let private restoreCursorVisibilityUnsafe () =
    match previousCursorVisibility with
    | Some cursorWasVisible ->
        try Console.CursorVisible <- cursorWasVisible with _ -> ()
        previousCursorVisibility <- None
    | None -> ()

let configureOutput (parallelizationEnabled: bool) =
    lock consoleSyncRoot (fun () -> overwriteOutput <- parallelizationEnabled)

let private finishOutputLineUnsafe () =
    if dashboardHasStarted && not Console.IsOutputRedirected then
        Console.WriteLine()

    dashboardHasStarted <- false
    previousProgressLineLength <- 0
    lastRenderedProgressLines <- None
    lastEtaEstimate <- None
    restoreCursorVisibilityUnsafe ()

let finishOutputLine () =
    lock consoleSyncRoot finishOutputLineUnsafe

let printColor (color: ConsoleColor) format =
    Printf.kprintf (fun text ->
        lock consoleSyncRoot (fun () ->
            if not (overwriteOutput && dashboardHasStarted) then
                finishOutputLineUnsafe ()
                Console.ForegroundColor <- color
                Console.WriteLine text
                Console.ResetColor())) format
    
let write (color: ConsoleColor) (text: string) =
    lock consoleSyncRoot (fun () ->
        Console.ForegroundColor <- color
        Console.Write text
        Console.ResetColor())
    
let stdWrite (text: string) =
    lock consoleSyncRoot (fun () -> Console.Write text)
 
let stdPrint format =
    Printf.kprintf (fun text ->
        lock consoleSyncRoot (fun () ->
            if not (overwriteOutput && dashboardHasStarted) then
                finishOutputLineUnsafe ()
                Console.WriteLine text)) format

let printMessage (color: ConsoleColor) (text: string) =
    lock consoleSyncRoot (fun () ->
        if not overwriteOutput then
            previousProgressLineLength <- 0
            write color text
            Console.WriteLine())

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

let private fitOverwriteSegments (segments: (ConsoleColor option * string) list) =
    let lineLength = segments |> List.sumBy (fun (_, text) -> text.Length)
    let maximumLength = maximumOverwriteLineLength ()
    let contentLength = if lineLength <= maximumLength then lineLength else maximumLength - 1
    let mutable remainingLength = contentLength

    let visibleSegments =
        segments
        |> List.choose (fun (color, text) ->
            let visibleLength = min remainingLength text.Length
            remainingLength <- remainingLength - visibleLength
            if visibleLength > 0 then Some(color, text.Substring(0, visibleLength)) else None)

    if lineLength > maximumLength then visibleSegments @ [ None, "…" ] else visibleSegments

let private writeOverwriteSegments (segments: (ConsoleColor option * string) list) =
    fitOverwriteSegments segments
    |> List.iter (fun (color, text) ->
        match color with
        | Some color -> write color text
        | None -> Console.Write text)

let private writeTotalCounts (snapshot: WorkspaceProgressSnapshot) =
    [ None, liveProgressLabel "Outcome:"
      Some ConsoleColor.DarkGray, $"Build failed: {snapshot.OutcomeCounts.BuildFailed}"
      None, " | "
      Some ConsoleColor.DarkGreen, $"Killed: {snapshot.OutcomeCounts.Killed}"
      None, " | "
      Some ConsoleColor.Red, $"Survived: {snapshot.OutcomeCounts.Survived}"
      None, " | "
      Some ConsoleColor.Yellow, $"Timed out: {snapshot.OutcomeCounts.TimedOut}" ]
    |> writeOverwriteSegments

let private formatDuration (duration: TimeSpan) =
    let totalSeconds = max 0 (int duration.TotalSeconds)
    let hours = totalSeconds / 3600
    let minutes = (totalSeconds % 3600) / 60
    let seconds = totalSeconds % 60
    sprintf "%02d:%02d:%02d" hours minutes seconds

let private etaForSnapshot (snapshot: WorkspaceProgressSnapshot) (elapsed: TimeSpan) =
    match lastEtaEstimate with
    | Some estimate
        when estimate.CompletedCandidates = snapshot.CompletedCandidates
             && estimate.TotalCandidates = snapshot.TotalCandidates
             && estimate.RunStartedAt = snapshot.RunStartedAt
             && estimate.ElapsedBeforeStart = snapshot.ElapsedBeforeStart ->
        estimate.Value
    | _ ->
        let eta =
            if snapshot.CompletedCandidates = 0 then
                "calculating"
            elif snapshot.CompletedCandidates >= snapshot.TotalCandidates then
                "complete"
            else
                let remaining = snapshot.TotalCandidates - snapshot.CompletedCandidates
                let remainingSeconds =
                    elapsed.TotalSeconds
                    / double snapshot.CompletedCandidates
                    * double remaining

                humanizeSeconds remainingSeconds

        lastEtaEstimate <-
            Some
                { CompletedCandidates = snapshot.CompletedCandidates
                  TotalCandidates = snapshot.TotalCandidates
                  RunStartedAt = snapshot.RunStartedAt
                  ElapsedBeforeStart = snapshot.ElapsedBeforeStart
                  Value = eta }

        eta

let private elapsedAndEta (snapshot: WorkspaceProgressSnapshot) =
    let elapsed = snapshot.ElapsedBeforeStart + (DateTimeOffset.UtcNow - snapshot.RunStartedAt)
    elapsed, etaForSnapshot snapshot elapsed

let private progressBarSegments (current: Count) (total: Count) =
    let targetLineWidth = int (Math.Round(double (maximumOverwriteLineLength ()) * 0.7))
    let surroundingTextWidth = (liveProgressLabel "Progress:" + "[").Length + "] 100%".Length
    let width = max 1 (targetLineWidth - surroundingTextWidth)
    let progress = if total > 0 then min total (max 0 current) else 0
    let filled =
        if total > 0 then
            int (Math.Round(double progress / double total * double width))
        else
            0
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

let private progressBar (current: Count) (total: Count) =
    progressBarSegments current total
    |> List.map snd
    |> String.concat ""

let private writeProgressBar (snapshot: WorkspaceProgressSnapshot) =
    let progress =
        if snapshot.TotalCandidates > 0 then
            min snapshot.TotalCandidates snapshot.CompletedCandidates
        else
            0

    let percentage =
        if snapshot.TotalCandidates > 0 then
            int (Math.Round(double progress / double snapshot.TotalCandidates * 100.0))
        else
            0

    [ None, (liveProgressLabel "Progress:" + "[") ]
    @ progressBarSegments progress snapshot.TotalCandidates
    @ [ None, sprintf "] %d%%" percentage ]
    |> writeOverwriteSegments

let private writeElapsedAndEta (snapshot: WorkspaceProgressSnapshot) =
    let elapsed, eta = elapsedAndEta snapshot

    [ None, liveProgressLabel "Elapsed:"
      Some ConsoleColor.DarkYellow, formatDuration elapsed
      None, " | ETA: "
      Some ConsoleColor.DarkYellow, eta ]
    |> writeOverwriteSegments

let private processingLine (snapshot: WorkspaceProgressSnapshot) =
    let category =
        if String.IsNullOrWhiteSpace snapshot.Category then
            "Waiting for category"
        else
            snapshot.Category

    let prefix = liveProgressLabel "Processing:" + category

    if String.IsNullOrWhiteSpace snapshot.CurrentFile then
        fitOverwriteLine prefix
    else
        let pathPrefix = $"{prefix} - "
        let pathLength = maximumOverwriteLineLength () - pathPrefix.Length
        let displayedPath =
            if pathLength <= 0 then ""
            elif snapshot.CurrentFile.Length <= pathLength then snapshot.CurrentFile
            elif pathLength = 1 then "…"
            else $"…{snapshot.CurrentFile.Substring(snapshot.CurrentFile.Length - pathLength + 1)}"

        fitOverwriteLine (pathPrefix + displayedPath)

let private writeLiveProgressLine (snapshot: WorkspaceProgressSnapshot) (index: int) (line: string) =
    if index = 0 then
        write ConsoleColor.Cyan line
    elif index = 2 then
        writeProgressBar snapshot
    elif index = 3 then
        writeTotalCounts snapshot
    elif index = 4 then
        writeElapsedAndEta snapshot
    else
        Console.Write line

let private liveProgressLines (snapshot: WorkspaceProgressSnapshot) =
    let progress =
        if snapshot.TotalCandidates > 0 then
            min snapshot.TotalCandidates snapshot.CompletedCandidates
        else
            0

    let percentage =
        if snapshot.TotalCandidates > 0 then
            int (Math.Round(double progress / double snapshot.TotalCandidates * 100.0))
        else
            0

    let elapsed, eta = elapsedAndEta snapshot
    let mutation = if snapshot.IsBuilding then "building" else snapshot.CurrentMutation

    [
        processingLine snapshot
        fitOverwriteLine (liveProgressLabel "Mutation:" + mutation)
        fitOverwriteLine (sprintf "%s[%s] %d%%" (liveProgressLabel "Progress:") (progressBar progress snapshot.TotalCandidates) percentage)
        fitOverwriteLine (liveProgressLabel "Outcome:" + $"Build failed: {snapshot.OutcomeCounts.BuildFailed} | Killed: {snapshot.OutcomeCounts.Killed} | Survived: {snapshot.OutcomeCounts.Survived} | Timed out: {snapshot.OutcomeCounts.TimedOut}")
        fitOverwriteLine (liveProgressLabel "Elapsed:" + $"{formatDuration elapsed} | ETA: {eta}")
    ]

let private aggregateProgressSnapshots (snapshots: WorkspaceProgressSnapshot list) =
    match snapshots with
    | [] -> None
    | _ ->
        let activeSnapshots =
            snapshots
            |> List.filter (fun (snapshot: WorkspaceProgressSnapshot) -> snapshot.IsActive)
        let detailSnapshot =
            match activeSnapshots with
            | [] -> List.maxBy (fun (snapshot: WorkspaceProgressSnapshot) -> snapshot.LastUpdatedAt) snapshots
            | active -> List.maxBy (fun (snapshot: WorkspaceProgressSnapshot) -> snapshot.LastUpdatedAt) active
        let runTiming: WorkspaceProgressSnapshot = List.minBy (fun (snapshot: WorkspaceProgressSnapshot) -> snapshot.RunStartedAt) snapshots
        let latestUpdate: WorkspaceProgressSnapshot = List.maxBy (fun (snapshot: WorkspaceProgressSnapshot) -> snapshot.LastUpdatedAt) snapshots
        let outcomeCounts =
            snapshots
            |> List.fold (fun total snapshot ->
                { BuildFailed = total.BuildFailed + snapshot.OutcomeCounts.BuildFailed
                  Killed = total.Killed + snapshot.OutcomeCounts.Killed
                  Survived = total.Survived + snapshot.OutcomeCounts.Survived
                  TimedOut = total.TimedOut + snapshot.OutcomeCounts.TimedOut })
                (WorkspaceProgressOutcomeCounts.empty())

        Some(
            WorkspaceProgressSnapshot(
                workspaceId = WorkspaceId Guid.Empty,
                category = detailSnapshot.Category,
                isBuilding = detailSnapshot.IsBuilding,
                isActive = detailSnapshot.IsActive,
                currentFile = detailSnapshot.CurrentFile,
                currentMutation = detailSnapshot.CurrentMutation,
                completedCandidates = (snapshots |> List.sumBy (fun snapshot -> snapshot.CompletedCandidates)),
                totalCandidates = (snapshots |> List.sumBy (fun snapshot -> snapshot.TotalCandidates)),
                outcomeCounts = outcomeCounts,
                runStartedAt = runTiming.RunStartedAt,
                elapsedBeforeStart = runTiming.ElapsedBeforeStart,
                lastUpdatedAt = latestUpdate.LastUpdatedAt,
                isComplete = (snapshots |> List.forall (fun snapshot -> snapshot.IsComplete))))

let private renderProgressSnapshot (snapshot: WorkspaceProgressSnapshot) =
    lock consoleSyncRoot (fun () ->
        if snapshot.TotalCandidates > 0 then
            let lines = liveProgressLines snapshot

            if lastRenderedProgressLines <> Some lines then
                if Console.IsOutputRedirected then
                    lines
                    |> List.iteri (fun index line ->
                        writeLiveProgressLine snapshot index line
                        Console.WriteLine())
                elif dashboardHasStarted then
                    let previousLines = lastRenderedProgressLines.Value
                    Console.Write "\u001b[4A\r"
                    lines
                    |> List.iteri (fun index line ->
                        if List.item index previousLines <> line then
                            Console.Write "\u001b[2K"
                            writeLiveProgressLine snapshot index line
                        if index < lines.Length - 1 then Console.WriteLine())
                else
                    hideCursorUnsafe ()
                    lines
                    |> List.iteri (fun index line ->
                        writeLiveProgressLine snapshot index line
                        if index < lines.Length - 1 then Console.WriteLine())

                dashboardHasStarted <- true
                lastRenderedProgressLines <- Some lines)

let startProgressRenderer (progressRegistry: ProgressRegistry) =
    let stopSignal = new ManualResetEventSlim(false)
    let firstPollCompleted = new ManualResetEventSlim(false)
    let rendererThread =
        Thread(ThreadStart(fun () ->
            let mutable firstPoll = true

            try
                while not stopSignal.IsSet do
                    try
                        progressRegistry.ReadSnapshots()
                        |> aggregateProgressSnapshots
                        |> Option.iter renderProgressSnapshot
                    with _ -> ()

                    if firstPoll then
                        firstPollCompleted.Set()
                        firstPoll <- false

                    stopSignal.Wait(TimeSpan.FromMilliseconds 250.0) |> ignore
            finally
                firstPollCompleted.Set()))

    rendererThread.IsBackground <- true
    rendererThread.Name <- "Sabota progress renderer"
    rendererThread.Start()
    firstPollCompleted.Wait()

    let stopLock = obj ()
    let mutable stopped = false

    fun () ->
        lock stopLock (fun () ->
            if not stopped then
                stopSignal.Set()
                rendererThread.Join()
                lock consoleSyncRoot finishOutputLineUnsafe
                stopped <- true
                stopSignal.Dispose()
                firstPollCompleted.Dispose())

let writeBuilding (color: ConsoleColor) (text: string) =
    if not overwriteOutput then
        printMessage color text

let printMutationDiscoverySummary (summary: DiscoverySummary) (categoryDiscoveries: MutationCategoryDiscovery list) =
    printColor ConsoleColor.Gray "**************************************************"
    printColor ConsoleColor.Cyan $"  Discovered {summary.TotalMutations} candidates across {summary.TotalFiles} files..."
    categoryDiscoveries
    |> List.iter (fun categoryDiscovery ->
        let candidateCount = categoryDiscovery.Files |> List.sumBy (fun file -> file.Candidates.Length)
        printColor ConsoleColor.Gray $"    {string categoryDiscovery.Category,-20} {candidateCount}")
    printColor ConsoleColor.Gray "**************************************************"

let private formatTimingDuration (duration: TimeSpan) =
    if duration.TotalSeconds >= 1.0 then
        humanizeSeconds duration.TotalSeconds
    else
        $"%.0f{duration.TotalMilliseconds}ms"

let printTimingSummary (summary: TimingSummary) =
    if List.isEmpty summary.Phases then
        printColor ConsoleColor.Cyan $"\nPerformance: no timing data collected (overall {formatTimingDuration summary.OverallElapsed})"
    else
        printColor ConsoleColor.Cyan "\n===== Performance Summary ====="
        printColor ConsoleColor.Cyan $"Overall time: {formatTimingDuration summary.OverallElapsed}"
        stdPrint ""
        stdPrint "  %-35s %8s %12s %12s" "Phase" "Count" "Total" "Avg"
        stdPrint $"  %s{String('-', 70)}"

        summary.Phases
        |> List.iter (fun phase ->
            stdPrint $"  %-35s{phase.Phase} %8d{phase.Count} %12s{formatTimingDuration phase.Total} %12s{formatTimingDuration phase.Average}")

        stdPrint $"  %s{String('-', 70)}"

        if summary.UnmeasuredOverhead > TimeSpan.Zero then
            stdPrint "  %-25s %12s" "Unmeasured overhead" (formatTimingDuration summary.UnmeasuredOverhead)
        else
            stdPrint "  %-25s %12s" "Unmeasured overhead" "0ms"

        printColor ConsoleColor.Cyan "==============================="

let estdPrint text =
    eprintfn text
    
(*    
1. Overall progress

Few lines per active category, showing:

Building: current category if bulding
File currently being processed: category / mutation
Progress bar percentage filled ( [#index / total] number in the middle )
Total [ x: build failed  y:killed j:survivor z:timeOut] 
Overall elapsed time and ETA

2. One important architectural decision
Workers should never write directly to the console instead:

Workers update their progress state.
One console renderer reads that state.
Only the renderer writes to the terminal.

I'd also support two modes:

Interactive terminal: fixed lines, refreshed in place.
Redirected output / CI: ordinary log lines without cursor manipulation.

.NET provides Console.IsOutputRedirected to distinguish redirected output.

3. About the refresh

Refresh around 4 times per second.
Update the current file or mutation description only when it changes.
Keep the final summary permanently visible when execution finishes.    *)