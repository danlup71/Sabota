module Sabota.Execution.Workspace

open System
open System.Diagnostics

open Sabota.Model.Conversions
open Sabota.Types.CompilerDiagnosticsTypes
open Sabota.Types.CustomMutationBuildTypes
open Sabota.Types.DiagnosticTypes
open Sabota.Types.FilesTypes
open Sabota.Types.MultiError
open Sabota.Types.MutationCandidates
open Sabota.Types.MutationTypes
open Sabota.Types.MutatorTypes
open Sabota.Types.PerformanceTypes
open Sabota.Types.AliasTypes
open Sabota.Types.IoTypes
open Sabota.Types.WorkspaceTypes

open Sabota.Model.KernelFunctions
open Sabota.Model.Performance
open Sabota.Model.Progress

open Sabota.Infrastructure.Console
open Sabota.Infrastructure.Files

open Sabota.Discovery.UnionDiscovery
open Sabota.Mutation.Mutator

open Sabota.Execution.Diagnostic

type TestExecutionConfigurationState =
    | NotResolved
    | Resolved of TestExecutionConfiguration option

type MutationAnalysisRun =
    { Collector: TimingCollector
      Timer: Stopwatch
      RunStartedAt: DateTimeOffset
      Discoveries: WorkspaceDiscovery }

type MutationAnalysisExecution =
    { AnalysisRun: MutationAnalysisRun
      MutationResults: Result<MutationResult list, MultiError> }

type MutationAnalysisCompletion =
    { MutationResults: Result<RunResult, MultiError>
      PerformanceSummary: TimingSummary }

type BuiltCategoryBatch =
    { WorkspaceId: WorkspaceId
      CategoryWorktree: CategoryWorktree
      MutationSelector: string
      ActiveBatchFiles: SourceFileWithMutationCandidates list
      BuildFailedResults: MutationResult list
      Collector: TimingCollector }

let createMutationResult (candidate: Mutation) (outcome: MutationOutcome) : MutationResult =
    { MutationId = candidate.Id
      MutationType = candidate.Kind
      File = candidate.File
      Range = candidate.Range
      Original = candidate.Original
      Mutated = candidate.Replacement
      Outcome = outcome }

let partitionMutationFilesByCategory (discoveries: SourceFileWithDiscoveredCandidates list) : MutationCategoryDiscovery list =
    let categories =
        discoveries
        |> List.collect (fun discovery ->
            discovery.Candidates
            |> List.map (fun candidate -> getCategory candidate.Kind))
        |> List.distinct

    categories
    |> List.map (fun category ->
        let files =
            discoveries
            |> List.choose (fun discovery ->
                let candidates =
                    discovery.Candidates
                    |> List.filter (fun candidate -> getCategory candidate.Kind = category)

                if List.isEmpty candidates then
                    None
                else
                    Some { discovery with Candidates = candidates })

        { Category = category
          Files = files })

let createWorkspace (io: IOS) (config: ConfigDefaults) (target: FileTarget) : Workspace =
    configureOutput config.Parallelization
    { Folder = createWorkFolder io
      Config = config
      Target = target }


let private capturedBuildOutput (buildResult: RunnerBatchResult) =
    [ buildResult.StandardOutput; buildResult.StandardError ]
    |> List.filter (String.IsNullOrWhiteSpace >> not)
    |> String.concat Environment.NewLine

let private validateCustomCompilerFailure (io: IOS) (workFolder: string) (activeRuntimeIndexes: ActivationId list) (sourceMaps: RewrittenMutationSourceMap list) (buildResult:
        RunnerBatchResult) =
    let compilerErrors =
        buildResult.Diagnostics
        |> List.filter (fun diagnostic -> String.Equals(diagnostic.Severity, "error", StringComparison.OrdinalIgnoreCase))

    if List.isEmpty compilerErrors then
        let output = capturedBuildOutput buildResult
        Result.Error $"Custom mutation batch build failed without an attributable compiler diagnostic; no candidates were removed.{Environment.NewLine}{output}"
    else
        let attributions =
            compilerErrors
            |> List.map (fun diagnostic ->
                diagnostic,
                attributeCompilerDiagnostic io workFolder sourceMaps diagnostic)

        let unresolvedDiagnostics =
            attributions
            |> List.filter (fun (_, attribution) ->
                match attribution with
                | AttributedToCandidate _ -> false
                | UnmappedDiagnostic
                | AmbiguousDiagnostic _ -> true)

        if not (List.isEmpty unresolvedDiagnostics) then
            let reasons =
                unresolvedDiagnostics
                |> List.map (fun (diagnostic, attribution) ->
                    let reason =
                        match attribution with
                        | AmbiguousDiagnostic message -> message
                        | UnmappedDiagnostic -> "No unique candidate source location matched."
                        | AttributedToCandidate _ -> ""
                    $"{diagnostic.RawText}{Environment.NewLine}{reason}")
                |> String.concat Environment.NewLine
            let output = capturedBuildOutput buildResult
            Result.Error $"Custom mutation build diagnostics could not be attributed safely; no candidates from this attempt were removed.{Environment.NewLine}{reasons}{Environment.NewLine}{output}"
        else
            let mappedRuntimeIndexes =
                attributions
                |> List.choose (fun (_, attribution) ->
                    match attribution with
                    | AttributedToCandidate runtimeIndex -> Some runtimeIndex
                    | _ -> None)
                |> List.distinct

            let outsideActiveBatch =
                mappedRuntimeIndexes
                |> List.exists (fun runtimeIndex -> not (List.contains runtimeIndex activeRuntimeIndexes))

            if outsideActiveBatch then
                let output = capturedBuildOutput buildResult
                Result.Error $"A compiler diagnostic mapped outside the active custom batch; no candidates from this attempt were removed.{Environment.NewLine}{output}"
            else
                Result.Ok attributions

let private buildCustomMutationAttemptWith (io: IOS) (buildBatch: string -> string -> int -> TimingCollector -> RunnerBatchResult) (solutionRoot: string) (workFolder: string) (solutionDir: string) (testProject: string) (timeoutSeconds: int) (originalBatchFiles:
        SourceFileWithMutationCandidates list) (activeBatchFiles: SourceFileWithMutationCandidates list) (buildReason: string) (collector: TimingCollector) =
    let instrumentSw = instrumentStartTracking()

    // Restore every original source first so excluded candidates cannot linger from an earlier attempt.
    originalBatchFiles
    |> List.iter (fun batchFile ->
        writeTextToWorkFolder io batchFile.File solutionRoot solutionDir batchFile.Source |> ignore)

    let sourceMaps: RewrittenMutationSourceMap list =
        activeBatchFiles
        |> List.map (fun batchFile ->
            let rewrittenFile = applyCustomMutations batchFile
            let workFile = writeTextToWorkFolder io batchFile.File solutionRoot solutionDir rewrittenFile.Source
            { File = workFile
              RewrittenSource = rewrittenFile })

    instrumentStopAndRecord collector "instrument custom mutation batch" instrumentSw |> ignore

    writeBuilding ConsoleColor.Cyan $"Custom build purpose: {buildReason}"
    activeBatchFiles, sourceMaps, buildBatch testProject workFolder timeoutSeconds collector

let private activeCustomMutationBatchFiles (batchFiles: SourceFileWithMutationCandidates list) (activeRuntimeIndexes: ActivationId list) =
    batchFiles
    |> List.choose (fun batchFile ->
        let activeCandidates =
            batchFile.Candidates
            |> List.filter (fun indexed -> List.contains indexed.ActivationId activeRuntimeIndexes)
        if List.isEmpty activeCandidates then None
        else Some { batchFile with Candidates = activeCandidates })

let private makeCustomMutationBuildState (context: CustomMutationBuildContext) (failedRuntimeIndexes: ActivationId list) (failedResults: MutationResult list) =
    let failedRuntimeIndexes = failedRuntimeIndexes |> List.distinct |> List.sort
    { ActiveBatchFiles = activeCustomMutationBatchFiles context.BatchFiles (context.AllRuntimeIndexes |> List.filter (fun index -> not (List.contains index failedRuntimeIndexes)))
      FailedRuntimeIndexes = failedRuntimeIndexes
      FailedResults = failedResults |> List.sortBy _.MutationId }

let private diagnosticTextForRuntimeIndex runtimeIndex attributions =
    attributions
    |> List.choose (fun (diagnostic, attribution) ->
        match attribution with
        | AttributedToCandidate mappedIndex when mappedIndex = runtimeIndex -> Some diagnostic.RawText
        | _ -> None)
    |> List.distinct
    |> String.concat Environment.NewLine

let private createCustomMutationBuildFailureResult (context: CustomMutationBuildContext) (failure: CustomMutationBuildFailure) =
    let outcome: MutationOutcome =
        { Status = MutationStatus.BuildFailed
          Interpretation = $"Custom mutation failed to compile:{Environment.NewLine}{failure.DiagnosticText}" }

    context.BatchFiles
    |> List.tryPick (fun batchFile ->
        batchFile.Candidates
        |> List.tryPick (fun indexed ->
            if indexed.ActivationId = failure.RuntimeIndex then
                Some(createMutationResult indexed.Candidate outcome)
            else
                None))

let private resolveCustomMutationBuildFailures
    (context: CustomMutationBuildContext)
    (activeRuntimeIndexes: ActivationId list)
    attributions : Result<ResolvedCustomMutationBuildFailures, string> =
    let mappedRuntimeIndexes =
        attributions
        |> List.choose (fun (_, attribution) ->
            match attribution with
            | AttributedToCandidate runtimeIndex -> Some runtimeIndex
            | _ -> None)
        |> List.distinct

    let mappedCandidates =
        context.IndexedCustomCandidates
        |> List.filter (fun indexed -> List.contains indexed.ActivationId mappedRuntimeIndexes)

    let unresolvedRuntimeIndexes =
        mappedRuntimeIndexes
        |> List.filter (fun runtimeIndex ->
            not (mappedCandidates |> List.exists (fun indexed -> indexed.ActivationId = runtimeIndex)))

    let inactiveRuntimeIndexes =
        mappedRuntimeIndexes
        |> List.filter (fun runtimeIndex -> not (List.contains runtimeIndex activeRuntimeIndexes))

    if List.isEmpty mappedRuntimeIndexes then
        Result.Error "No compiler diagnostic mapped to a candidate."
    elif not (List.isEmpty unresolvedRuntimeIndexes) then
        let runtimeIndexes = String.Join(", ", unresolvedRuntimeIndexes)
        Result.Error $"Custom mutation build failures mapped to unknown runtime indexes {runtimeIndexes}."
    elif not (List.isEmpty inactiveRuntimeIndexes) then
        let runtimeIndexes = String.Join(", ", inactiveRuntimeIndexes)
        Result.Error $"Custom mutation build failures mapped to runtime indexes that were already excluded [{runtimeIndexes}]."
    else
        let failures =
            mappedRuntimeIndexes
            |> List.map (fun runtimeIndex ->
                { RuntimeIndex = runtimeIndex
                  DiagnosticText = diagnosticTextForRuntimeIndex runtimeIndex attributions })

        Result.Ok
            { ExcludedRuntimeIndexes = mappedRuntimeIndexes
              Failures = failures }

let private applyCustomMutationBuildFailuresToRecovery
    (context: CustomMutationBuildContext)
    (progress: CustomRecoveryProgress)
    (resolvedFailures: ResolvedCustomMutationBuildFailures) =
    let failures =
        resolvedFailures.Failures
        |> List.filter (fun failure -> not (List.contains failure.RuntimeIndex progress.FailedRuntimeIndexes))
    let newFailedResults = failures |> List.choose (createCustomMutationBuildFailureResult context)

    { progress with
        ActiveRuntimeIndexes =
            progress.ActiveRuntimeIndexes
            |> List.filter (fun index -> not (List.contains index resolvedFailures.ExcludedRuntimeIndexes))
        FailedRuntimeIndexes = progress.FailedRuntimeIndexes @ (failures |> List.map _.RuntimeIndex)
        FailedResults = progress.FailedResults @ newFailedResults }

let rec private recoverCustomMutationBuild (io: IOS) (context: CustomMutationBuildContext) (progress: CustomRecoveryProgress) sourceMaps (buildResult:
        RunnerBatchResult) : Result<CustomMutationBuildState, string> =
    match buildResult.Failure with
    | None ->
        Result.Ok(makeCustomMutationBuildState context progress.FailedRuntimeIndexes progress.FailedResults)
    | Some RunnerOutcome.OutcomeBuildTimedOut ->
        let output = capturedBuildOutput buildResult
        Result.Error $"Custom mutation batch build timed out; no candidates were attributed or tested.{Environment.NewLine}{output}"
    | Some RunnerOutcome.OutcomeBuildFailed ->
        handleCustomMutationBuildFailure io context progress sourceMaps buildResult
    | Some otherOutcome ->
        let output = capturedBuildOutput buildResult
        Result.Error $"Custom mutation batch stopped with outcome {otherOutcome}.{Environment.NewLine}{output}"

and private handleCustomMutationBuildFailure (io: IOS) (context: CustomMutationBuildContext) (progress: CustomRecoveryProgress) sourceMaps (buildResult:
        RunnerBatchResult) : Result<CustomMutationBuildState, string> =
    match validateCustomCompilerFailure io context.WorkFolder progress.ActiveRuntimeIndexes sourceMaps buildResult with
    | Result.Error error -> Result.Error error
    | Result.Ok attributions ->
        match resolveCustomMutationBuildFailures context progress.ActiveRuntimeIndexes attributions with
        | Result.Error reason ->
            let output = capturedBuildOutput buildResult
            Result.Error $"Custom mutation build failures could not be safely associated with candidates: {reason}{Environment.NewLine}{output}"
        | Result.Ok resolvedFailures ->
            let nextProgress = applyCustomMutationBuildFailuresToRecovery context progress resolvedFailures
            if nextProgress.ActiveRuntimeIndexes = progress.ActiveRuntimeIndexes then
                Result.Error "Custom mutation diagnostics did not exclude any active candidate; stopping to avoid a repeated build."
            else
                rebuildCustomMutationBatchAndContinueRecovery io context nextProgress

and private rebuildCustomMutationBatchAndContinueRecovery (io: IOS) (context: CustomMutationBuildContext) (progress: CustomRecoveryProgress) : Result<CustomMutationBuildState, string> =
    let currentBatchFiles = activeCustomMutationBatchFiles context.BatchFiles progress.ActiveRuntimeIndexes
    let excludedRuntimeIndexes =
        context.AllRuntimeIndexes
        |> List.filter (fun index -> not (List.contains index progress.ActiveRuntimeIndexes))
    let buildReason =
        $"Combined custom rebuild after excluding diagnostic-mapped runtime indexes [{createCsv excludedRuntimeIndexes}], which now use their original source values; active candidates: {progress.ActiveRuntimeIndexes.Length}."
    let _, nextSourceMaps, nextBuildResult =
        buildCustomMutationAttemptWith io context.BuildBatch context.SolutionRoot context.WorkFolder context.SolutionDir context.TestProject context.TimeoutSeconds context.BatchFiles currentBatchFiles buildReason context.Collector
    recoverCustomMutationBuild io context progress nextSourceMaps nextBuildResult

let buildCustomMutationBatchUntilCompiles (io: IOS) (buildBatch: string -> string -> int -> TimingCollector ->
                                                                     RunnerBatchResult) (solutionRoot: string) (workFolder: string) (solutionDir: string) (testProject: string) (timeoutSeconds: int) (batchFiles:
        SourceFileWithMutationCandidates list) (collector: TimingCollector) : Result<CustomMutationBuildState, string> =
    let indexedCandidates = batchFiles |> List.collect _.Candidates

    if List.isEmpty indexedCandidates then
        Result.Ok ( CustomMutationBuildState.Empty() )
    else
        try
            let allRuntimeIndexes = indexedCandidates |> List.map _.ActivationId
            let context =
                { BuildBatch = buildBatch
                  SolutionRoot = solutionRoot
                  WorkFolder = workFolder
                  SolutionDir = solutionDir
                  TestProject = testProject
                  TimeoutSeconds = timeoutSeconds
                  BatchFiles = batchFiles
                  IndexedCustomCandidates = indexedCandidates
                  AllRuntimeIndexes = allRuntimeIndexes
                  Collector = collector }
            let initialProgress =
                { ActiveRuntimeIndexes = allRuntimeIndexes
                  FailedRuntimeIndexes = []
                  FailedResults = [] }
            let buildReason =
                $"Initial custom batch with {allRuntimeIndexes.Length} runtime-selected candidates."
            let _, initialSourceMaps, initialBuild =
                buildCustomMutationAttemptWith io buildBatch solutionRoot workFolder solutionDir testProject timeoutSeconds batchFiles batchFiles buildReason collector

            recoverCustomMutationBuild io context initialProgress initialSourceMaps initialBuild
        with
        | :? ArgumentException as error ->
            Result.Error $"Custom mutation batch could not be applied safely: {error.Message}"

let categoryWorkspaceFolderName category =
    let environmentVariableName = getMutationSelectorEnvironmentVariableName category
    let categoryName = environmentVariableName.Substring("SABOTA_".Length)
    $"category-{categoryName}"

let private runTestsForMutationCandidates (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (io: IOS) (categoryWorktree: CategoryWorktree) (testExecutionConfiguration: TestExecutionConfiguration option) (timeoutSeconds: int) (selectorEnvironmentVariable: string) (collector: TimingCollector) (batchFiles:
        SourceFileWithMutationCandidates list) : MutationResult list =
    batchFiles
    |> List.collect (fun batchFile ->
        batchFile.Candidates
        |> List.map (fun indexedCandidate ->
            let candidate = indexedCandidate.Candidate
            let mutationName =
                match candidate.Kind with
                | BuiltIn builtInKind -> string builtInKind
                | Custom name -> name

            progressRegistry.Update(workspaceId, fun snapshot ->
                snapshot.With(
                    ?category = Some(getCategory candidate.Kind |> string),
                    ?isBuilding = Some false,
                    ?currentFile = Some batchFile.File,
                    ?currentMutation = Some mutationName))

            let testOutcome =
                testMutationWithoutBuild
                    io
                    testExecutionConfiguration
                    runProcessWithMutationIndex
                    categoryWorktree.TestProject
                    categoryWorktree.Folder
                    timeoutSeconds
                    selectorEnvironmentVariable
                    indexedCandidate.ActivationId
                    candidate.Id
                    (getCategory candidate.Kind |> string)
                    collector

            progressRegistry.RecordCandidateOutcome(workspaceId, testOutcome)
            let outcome = mutationOutcomeFromRunnerOutcome candidate.SurvivorInterpretation testOutcome
            createMutationResult candidate outcome))

/// Assign one-based activation IDs in file discovery order and candidate source order.
let assignActivationIds (discoveries: SourceFileWithDiscoveredCandidates list) : SourceFileWithMutationCandidates list =
    let mutable nextActivationId = 1

    discoveries
    |> List.map (fun discovery ->
        let candidates =
            discovery.Candidates
            |> List.map (fun candidate ->
                let indexedCandidate =
                    { ActivationId = nextActivationId
                      Candidate = candidate }
                nextActivationId <- nextActivationId + 1
                indexedCandidate)

        { File = discovery.File
          Source = discovery.Source
          Candidates = candidates })

let private testExecutionConfigurationForWorktree (io: IOS) (categoryWorktree: CategoryWorktree) (timeoutSeconds: int) (existingConfiguration: TestExecutionConfigurationState) =
    match existingConfiguration with
    | Resolved configuration -> configuration, existingConfiguration
    | NotResolved ->
        let configuration =
            resolveTestExecutionConfiguration
                io
                runProcessWithTimeout
                (fun name -> Environment.GetEnvironmentVariable(name) |> Option.ofObj)
                categoryWorktree.TestProject
                categoryWorktree.Folder
                timeoutSeconds
        if Option.isNone configuration then
            printColor ConsoleColor.Yellow "No supported fail-fast option was detected; mutation tests will run normally."
        configuration, Resolved configuration

let buildCategoryBatch (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (io: IOS) (workspace: Workspace) (collector: TimingCollector) (categoryDiscovery: MutationCategoryDiscovery) =
    let category = string categoryDiscovery.Category
    let categoryFolder = io.Path.Combine workspace.Folder (categoryWorkspaceFolderName categoryDiscovery.Category)
    let mutationSelector = getMutationSelectorEnvironmentVariableName categoryDiscovery.Category

    progressRegistry.Update(workspaceId, fun snapshot ->
        snapshot.With(
            ?category = Some category,
            ?isBuilding = Some true,
            ?isActive = Some true,
            ?currentFile = Some "",
            ?currentMutation = Some ""))

    let categoryWorktree = prepareCategoryWorktree io workspace categoryFolder
    let batchFiles = assignActivationIds categoryDiscovery.Files

    writeBuilding ConsoleColor.Cyan $"Preparing isolated batch for category {categoryDiscovery.Category}"

    let buildResult =
        if categoryDiscovery.Category = MutationCategory.Custom then
            buildCustomMutationBatchUntilCompiles
                io
                (buildMutationBatch io)
                workspace.Config.SolutionRoot
                categoryWorktree.Folder
                categoryWorktree.SolutionDir
                categoryWorktree.TestProject
                workspace.Config.TimeoutSeconds
                batchFiles
                collector
            |> Result.mapError GenericError
            |> Result.map (fun buildState -> buildState.ActiveBatchFiles, buildState.FailedResults)
        else
            let instrumentSw = instrumentStartTracking()
            writeBuiltInMutationBatchToWorkFolder io batchFiles workspace.Config.SolutionRoot categoryWorktree.SolutionDir applyBuiltInMutations
            instrumentStopAndRecord collector "instrument mutation batch" instrumentSw |> ignore

            let buildResult = buildMutationBatch io categoryWorktree.TestProject categoryWorktree.Folder workspace.Config.TimeoutSeconds collector

            match buildResult.Failure with
            | Some buildOutcome ->
                let output = capturedBuildOutput buildResult
                Result.Error (GenericError $"Mutation rewrite build failed for category '{categoryDiscovery.Category}' ({buildOutcome}); no candidate tests were run for this category.{Environment.NewLine}{output}")
            | None -> Result.Ok(batchFiles, [])

    progressRegistry.Update(workspaceId, fun snapshot -> snapshot.With(?isBuilding = Some false, ?isActive = Some false))

    buildResult
    |> Result.map (fun (activeBatchFiles, buildFailedResults) ->
        let failedMutationCount = buildFailedResults.Length

        if failedMutationCount > 0 then
            progressRegistry.RecordBuildFailedMutations(workspaceId, failedMutationCount)
            let totals = progressRegistry.ReadTotals()
            printMessage ConsoleColor.Yellow $"  -> Build failed; detected {failedMutationCount} Build Failed Mutation(s), added to analyzed candidates ({totals.CompletedCandidates}/{totals.TotalCandidates})."

        { WorkspaceId = workspaceId
          CategoryWorktree = categoryWorktree
          MutationSelector = mutationSelector
          ActiveBatchFiles = activeBatchFiles
          BuildFailedResults = buildFailedResults
          Collector = collector })

let runTestsForBuiltCategory (progressRegistry: ProgressRegistry) (io: IOS) (workspace: Workspace) (existingTestExecutionConfiguration: TestExecutionConfigurationState) (builtBatch: BuiltCategoryBatch) =
    try
        progressRegistry.Update(builtBatch.WorkspaceId, fun snapshot -> snapshot.With(?isActive = Some true, ?isBuilding = Some false))

        let testExecutionConfiguration, configurationState =
            testExecutionConfigurationForWorktree io builtBatch.CategoryWorktree workspace.Config.TimeoutSeconds existingTestExecutionConfiguration
        let testResults =
            runTestsForMutationCandidates
                progressRegistry
                builtBatch.WorkspaceId
                io
                builtBatch.CategoryWorktree
                testExecutionConfiguration
                workspace.Config.TimeoutSeconds
                builtBatch.MutationSelector
                builtBatch.Collector
                builtBatch.ActiveBatchFiles

        Result.Ok(List.append builtBatch.BuildFailedResults testResults, configurationState)
    with
    | :? ProcessCleanupException as error -> Result.Error(ProcessCleanupFailed error.Message)

let runCategoryBatch (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (io: IOS) (workspace: Workspace) (collector: TimingCollector) (categoryDiscovery: MutationCategoryDiscovery) (existingTestExecutionConfiguration: TestExecutionConfigurationState) =
    let categoryFolder = io.Path.Combine workspace.Folder (categoryWorkspaceFolderName categoryDiscovery.Category)
    let mutable retainCategoryFolder = false

    try
        try
            let builtBatchResult = buildCategoryBatch progressRegistry workspaceId io workspace collector categoryDiscovery
            match builtBatchResult with
            | Result.Error (ProcessCleanupFailed _) -> retainCategoryFolder <- true
            | _ -> ()

            builtBatchResult
            |> Result.bind (fun builtBatch ->
                let result = runTestsForBuiltCategory progressRegistry io workspace existingTestExecutionConfiguration builtBatch
                match result with
                | Result.Error (ProcessCleanupFailed _) -> retainCategoryFolder <- true
                | _ -> ()
                result)
        with
        | :? ProcessCleanupException as error ->
            retainCategoryFolder <- true
            Result.Error(ProcessCleanupFailed error.Message)
    finally
        progressRegistry.Update(workspaceId, fun snapshot ->
            snapshot.With(?isBuilding = Some false, ?isActive = Some false))
        if not retainCategoryFolder then
            deleteWorkFolder io categoryFolder

let discoverUnionCasesForWorkspace (io: IOS) (workspace: Workspace) (files: string list) =
    let solutionSourceFiles = discoverFiles io (Directories [ workspace.Config.SolutionRoot ])
    let unionCaseFiles = List.append files solutionSourceFiles |> List.distinct
    discoverUnionCases io unionCaseFiles

let private runCategoryBatches (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (io: IOS) (workspace: Workspace) (collector: TimingCollector) (discoveries: WorkspaceDiscovery) =
    let initialResults = Result.Ok([], NotResolved)
    let categoryCollectors = ResizeArray<TimingCollector>()

    let categoryResults =
        discoveries.CategoryDiscoveries
        |> List.fold (fun accumulatedResults categoryDiscovery ->
            match accumulatedResults with
            | Result.Error _ -> accumulatedResults
            | Result.Ok(priorResults, existingTestExecutionConfiguration) ->
                let categoryCollector = instrumentCreateTimeCollector ()
                categoryCollectors.Add categoryCollector
                runCategoryBatch progressRegistry workspaceId io workspace categoryCollector categoryDiscovery existingTestExecutionConfiguration
                |> Result.map (fun (categoryResults, configurationState) ->
                    List.append priorResults categoryResults, configurationState)
        ) initialResults

    let mergedCategoryTimings = instrumentMergeTimingCollectors (List.ofSeq categoryCollectors)
    collector.entries.AddRange mergedCategoryTimings.entries
    categoryResults |> Result.map fst


/// Discover candidates once and retain their original source for mutation rewriting and reporting.
let findDiscoveriesWithInstrumentation (io: IOS) config discoveredUnionCases files collector =
    let timer = instrumentStartTracking()
    let discoveries = Sabota.Discovery.Discovery.discoverMutationFilesWithUnionCases io config.CustomMutations discoveredUnionCases files config.Categories
    let summary = Sabota.Discovery.Discovery.summarizeMutationsFiles files discoveries
    let categoryDiscoveries = partitionMutationFilesByCategory discoveries
    instrumentStopAndRecord collector "mutation discovery" timer |> ignore
    {
        Summary = summary
        CategoryDiscoveries = categoryDiscoveries
    }

let beginMutationAnalysis (io: IOS) (workspace: Workspace) =
    configureOutput workspace.Config.Parallelization
    let collector = instrumentCreateTimeCollector ()
    let runStartedAt = DateTimeOffset.UtcNow
    let overallTimer = instrumentStartTracking()

    let fileDiscoveryTimer = instrumentStartTracking()
    let files = discoverFiles io workspace.Target |> List.sort
    instrumentStopAndRecord collector "file discovery" fileDiscoveryTimer |> ignore
    
    let discoveredUnionCases = discoverUnionCasesForWorkspace io workspace files
    let discoveries = findDiscoveriesWithInstrumentation io workspace.Config discoveredUnionCases files collector

    printMutationDiscoverySummary discoveries.Summary discoveries.CategoryDiscoveries

    { Collector = collector
      Timer = overallTimer
      RunStartedAt = runStartedAt
      Discoveries = discoveries }

let finishMutationAnalysis (io: IOS) (workspace: Workspace) (analysisRun: MutationAnalysisRun) (mutationResults: Result<MutationResult list, MultiError>) =
    try
        let overallExecutionTime = instrumentStopAndRecord analysisRun.Collector "overall" analysisRun.Timer

        match mutationResults with
        | Result.Error (ProcessCleanupFailed _) -> ()
        | _ -> deleteWorkFolder io workspace.Folder
        let performanceSummary = createTimingSummary analysisRun.Collector overallExecutionTime
        let completedResults =
            mutationResults
            |> Result.map (fun results ->
                { runResult = results
                  executionTime = overallExecutionTime })

        { MutationResults = completedResults
          PerformanceSummary = performanceSummary }
    with _ ->
        deleteWorkFolder io workspace.Folder
        reraise ()

let runMutationAnalysis (io: IOS) (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (workspace: Workspace) : MutationAnalysisExecution =
    let analysisRun = beginMutationAnalysis io workspace
    progressRegistry.Register(workspaceId, analysisRun.Discoveries.Summary.TotalMutations, analysisRun.RunStartedAt, TimeSpan.Zero)

    let mutationResults =
        try
            runCategoryBatches progressRegistry workspaceId io workspace analysisRun.Collector analysisRun.Discoveries
        finally
            progressRegistry.MarkCompleted workspaceId

    { AnalysisRun = analysisRun
      MutationResults = mutationResults }
    