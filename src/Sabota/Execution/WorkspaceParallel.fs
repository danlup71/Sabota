module Sabota.Execution.WorkspaceParallel

open System
open System.Runtime.ExceptionServices
open System.Threading
open System.Threading.Tasks

open Sabota.Types.PerformanceTypes
open Sabota.Types.AliasTypes
open Sabota.Types.IoTypes
open Sabota.Types.MultiError
open Sabota.Types.WorkspaceTypes

open Sabota.Model.Performance
open Sabota.Model.Progress
open Sabota.Infrastructure.Files

open Sabota.Execution.Workspace

let maxParallelFor (cores: Count) (categoryCount: Count) : Count =
    let categoryCount = Count.create categoryCount

    if cores < 1 then
        invalidArg "cores" "Configured core count must be at least one."

    if categoryCount = 0 then
        0
    else
        min cores categoryCount

let private rethrow<'T> (error: exn) : 'T =
    ExceptionDispatchInfo.Capture(error).Throw()
    Unchecked.defaultof<'T>

let runBoundedWork (maxParallel: Count) (workItems: 'Item list) (execute: 'Item -> Result<'Result, 'Error>) =
    let maxParallel = Count.create maxParallel
    let items = List.toArray workItems

    if items.Length > 0 && maxParallel < 1 then
        invalidArg "maxParallel" "At least one worker is required when work items are present."

    let workerCount = min maxParallel items.Length
    let resultSlots: Result<'Result, 'Error> option array = Array.create items.Length None
    let exceptions: exn option array = Array.create items.Length None
    let schedulerLock = obj ()
    let mutable nextWorkIndex = 0
    let mutable stopScheduling = false

    let takeNextWorkItem () =
        lock schedulerLock (fun () ->
            if stopScheduling || nextWorkIndex >= items.Length then
                None
            else
                let index = nextWorkIndex
                nextWorkIndex <- nextWorkIndex + 1
                Some index)

    let stopWorkersFromTakingMoreWork () =
        lock schedulerLock (fun () -> stopScheduling <- true)

    let workerLoop () =
        let mutable keepWorking = true

        while keepWorking do
            match takeNextWorkItem () with
            | None -> keepWorking <- false
            | Some index ->
                try
                    let result = execute items[index]
                    resultSlots[index] <- Some result

                    match result with
                    | Result.Ok _ -> ()
                    | Result.Error _ -> stopWorkersFromTakingMoreWork ()
                with error ->
                    exceptions[index] <- Some error
                    stopWorkersFromTakingMoreWork ()

    let workers =
        Array.init workerCount (fun _ ->
            Task.Factory.StartNew(
                Action workerLoop,
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default))

    Task.WaitAll workers

    match exceptions |> Array.tryPick id with
    | Some error -> rethrow error
    | None ->
        match resultSlots |> Array.tryPick (function Some(Result.Error error) -> Some error | _ -> None) with
        | Some error -> Result.Error error
        | None ->
            if resultSlots |> Array.exists Option.isNone then
                invalidOp "Category workers stopped without recording a result or error."

            resultSlots
            |> Array.choose (function Some(Result.Ok result) -> Some result | _ -> None)
            |> Array.toList
            |> Result.Ok

let runBuildThenTestStages (buildParallelism: Count) (testParallelism: Count) (categories: 'Category list) (buildCategory: 'Category -> Result<'BuiltCategory, 'Error>) (testCategory: 'BuiltCategory -> Result<'TestResult, 'Error>) =
    match runBoundedWork buildParallelism categories buildCategory with
    | Result.Error error -> Result.Error error
    | Result.Ok builtCategories -> runBoundedWork testParallelism builtCategories testCategory

let prioritizeByWorkload (workload: 'Item -> Count) (items: 'Item list) =
    let workloadCount item = workload item |> Count.create

    items
    |> List.mapi (fun index item -> index, item)
    |> List.sortWith (fun (leftIndex, leftItem) (rightIndex, rightItem) ->
        let workloadOrder = compare (workloadCount rightItem) (workloadCount leftItem)
        if workloadOrder = 0 then compare leftIndex rightIndex else workloadOrder)
    |> List.map snd

let private candidateCount (categoryDiscovery: MutationCategoryDiscovery) : Count =
    categoryDiscovery.Files |> List.sumBy (fun file -> file.Candidates.Length)

let private runCategoryWorkers (io: IOS) (progressRegistry: ProgressRegistry) (workspace: Workspace) (analysisRun: MutationAnalysisRun) =
    let categories = analysisRun.Discoveries.CategoryDiscoveries |> List.toArray
    let workerIds = Array.init categories.Length (fun _ -> WorkspaceId(Guid.NewGuid()))
    let categoryCollectors: TimingCollector option array = Array.create categories.Length None

    categories
    |> Array.iteri (fun index category ->
        progressRegistry.RegisterCategory(
            workerIds[index],
            string category.Category,
            candidateCount category,
            analysisRun.RunStartedAt,
            TimeSpan.Zero))

    let buildCategory (index, categoryDiscovery) =
        try
            let collector = instrumentCreateTimeCollector ()
            categoryCollectors[index] <- Some collector
            buildCategoryBatch progressRegistry workerIds[index] io workspace collector categoryDiscovery
            |> Result.map (fun builtBatch -> index, builtBatch)
        with
        | :? ProcessCleanupException as error -> Result.Error(ProcessCleanupFailed error.Message)

    let testCategory (index, builtBatch) =
        try
            runTestsForBuiltCategory progressRegistry io workspace NotResolved builtBatch
            |> Result.map (fun (results, _) -> index, results)
        finally
            progressRegistry.MarkCompleted builtBatch.WorkspaceId

    let workItems =
        categories
        |> Array.mapi (fun index category -> index, category)
        |> Array.toList
        |> prioritizeByWorkload (fun (_, category) -> candidateCount category)
    let buildWorkerCount = if categories.Length = 0 then 0 else 1
    let testWorkerCount = maxParallelFor workspace.Config.Cores categories.Length
    let categoryFolders =
        categories
        |> Array.map (fun category -> io.Path.Combine workspace.Folder (categoryWorkspaceFolderName category.Category))

    let workerResults =
        try
            runBuildThenTestStages buildWorkerCount testWorkerCount workItems buildCategory testCategory
        with error ->
            match error with
            | :? ProcessCleanupException as cleanupError -> Result.Error(ProcessCleanupFailed cleanupError.Message)
            | _ ->
                categoryFolders |> Array.iter (deleteWorkFolder io)
                let completedCollectors = categoryCollectors |> Array.choose id |> Array.toList
                let mergedCollectors = instrumentMergeTimingCollectors completedCollectors
                analysisRun.Collector.entries.AddRange mergedCollectors.entries
                reraise ()

    match workerResults with
    | Result.Error (ProcessCleanupFailed _) -> ()
    | _ -> categoryFolders |> Array.iter (deleteWorkFolder io)

    let completedCollectors = categoryCollectors |> Array.choose id |> Array.toList
    let mergedCollectors = instrumentMergeTimingCollectors completedCollectors
    analysisRun.Collector.entries.AddRange mergedCollectors.entries

    workerResults
    |> Result.map (fun resultsByDiscoveryIndex ->
        resultsByDiscoveryIndex
        |> List.sortBy fst
        |> List.collect snd)

let runMutationAnalysis (io: IOS) (progressRegistry: ProgressRegistry) (workspace: Workspace) : MutationAnalysisExecution =
    let analysisRun = beginMutationAnalysis io workspace

    try
        let mutationResults =
            try
                runCategoryWorkers io progressRegistry workspace analysisRun
            finally
                progressRegistry.ReadSnapshots()
                |> List.iter (fun snapshot -> progressRegistry.MarkCompleted snapshot.WorkspaceId)

        { AnalysisRun = analysisRun
          MutationResults = mutationResults }
    with _ ->
        deleteWorkFolder io workspace.Folder

        reraise ()