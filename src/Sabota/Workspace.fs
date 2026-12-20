module Sabota.Workspace

open System
open System.Diagnostics
open Sabota.Args
open Sabota.CompilerDiagnosticsTypes
open Sabota.CustomMutationBuildTypes
open Sabota.Diagnostic
open Sabota.DiagnosticTypes
open Sabota.Console
open Sabota.KernelFunctions
open Sabota.Files
open Sabota.FilesTypes
open Sabota.MultiError
open Sabota.MutationTypes
open Sabota.Mutator
open Sabota.MutatorTypes
open Sabota.Performance
open Sabota.PerformanceTypes
open Sabota.Progress
open Sabota.Types.AliasTypes
open Sabota.Types.IO
open Sabota.UnionDiscovery
open Sabota.WorkspaceTypes

type internal TestExecutionConfigurationState =
    | NotResolved
    | Resolved of TestExecutionConfiguration option

type internal MutationAnalysisRun =
    { Collector: TimingCollector
      Timer: Stopwatch
      RunStartedAt: DateTimeOffset
      Discoveries: WorkspaceDiscovery }

type internal BuiltCategoryBatch =
    { WorkspaceId: WorkspaceId
      CategoryWorktree: CategoryWorktree
      MutationSelector: string
      ActiveBatchFiles: SourceFileWithMutationCandidates list
      BuildFailedResults: MutationResult list
      Collector: TimingCollector
      Progress: MutationAnalysisProgress
      OverallProgress: MutationAnalysisOverallProgress }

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

let createWorkspaceWithIO (io: IO) (config:ConfigDefaults) =
    let target = deriveFileTarget config
    validatePathsWithIO io config.TestProject config.SolutionRoot target
    |> Result.map (fun _ ->
        configureOutput (config.TimeoutSeconds >= defaultTestTimeoutSeconds)
        { Folder = createWorkFolderWithIO io
          Config = config
          Target = target })

let createWorkspace (config:ConfigDefaults) = createWorkspaceWithIO system config


let private capturedBuildOutput (buildResult: RunnerBatchResult) =
    [ buildResult.StandardOutput; buildResult.StandardError ]
    |> List.filter (String.IsNullOrWhiteSpace >> not)
    |> String.concat Environment.NewLine

let private validateCustomCompilerFailure (io: IO) (workFolder: string) (activeRuntimeIndexes: ActivationId list) (sourceMaps: RewrittenMutationSourceMap list) (buildResult:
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
                attributeCompilerDiagnosticWithIO io workFolder sourceMaps diagnostic)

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

let private buildCustomMutationAttemptWith (io: IO) (buildBatch: string -> string -> int -> TimingCollector -> RunnerBatchResult) (solutionRoot: string) (workFolder: string) (solutionDir: string) (testProject: string) (timeoutSeconds: int) (originalBatchFiles:
        SourceFileWithMutationCandidates list) (activeBatchFiles: SourceFileWithMutationCandidates list) (buildReason: string) (collector: TimingCollector) =
    let instrumentSw = instrumentStartTracking()

    // Restore every original source first so excluded candidates cannot linger from an earlier attempt.
    originalBatchFiles
    |> List.iter (fun batchFile ->
        writeTextToWorkFolderWithIO io batchFile.File solutionRoot solutionDir batchFile.Source |> ignore)

    let sourceMaps: RewrittenMutationSourceMap list =
        activeBatchFiles
        |> List.map (fun batchFile ->
            let rewrittenFile = applyCustomMutations batchFile
            let workFile = writeTextToWorkFolderWithIO io batchFile.File solutionRoot solutionDir rewrittenFile.Source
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
                Some(Report.createMutationResult indexed.Candidate batchFile.Source outcome)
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

let rec private recoverCustomMutationBuild (io: IO) (context: CustomMutationBuildContext) (progress: CustomRecoveryProgress) sourceMaps (buildResult:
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

and private handleCustomMutationBuildFailure (io: IO) (context: CustomMutationBuildContext) (progress: CustomRecoveryProgress) sourceMaps (buildResult:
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

and private rebuildCustomMutationBatchAndContinueRecovery (io: IO) (context: CustomMutationBuildContext) (progress: CustomRecoveryProgress) : Result<CustomMutationBuildState, string> =
    let currentBatchFiles = activeCustomMutationBatchFiles context.BatchFiles progress.ActiveRuntimeIndexes
    let excludedRuntimeIndexes =
        context.AllRuntimeIndexes
        |> List.filter (fun index -> not (List.contains index progress.ActiveRuntimeIndexes))
    let buildReason =
        $"Combined custom rebuild after excluding diagnostic-mapped runtime indexes [{createCsv excludedRuntimeIndexes}], which now use their original source values; active candidates: {progress.ActiveRuntimeIndexes.Length}."
    let _, nextSourceMaps, nextBuildResult =
        buildCustomMutationAttemptWith io context.BuildBatch context.SolutionRoot context.WorkFolder context.SolutionDir context.TestProject context.TimeoutSeconds context.BatchFiles currentBatchFiles buildReason context.Collector
    recoverCustomMutationBuild io context progress nextSourceMaps nextBuildResult

let buildCustomMutationBatchUntilCompilesWithIO (io: IO) (buildBatch: string -> string -> int -> TimingCollector ->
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

let buildCustomMutationBatchUntilCompilesWith (buildBatch: string -> string -> int -> TimingCollector ->
                                                               RunnerBatchResult) (solutionRoot: string) (workFolder: string) (solutionDir: string) (testProject: string) (timeoutSeconds: int) (batchFiles:
        SourceFileWithMutationCandidates list) (collector: TimingCollector) : Result<CustomMutationBuildState, string> =
    buildCustomMutationBatchUntilCompilesWithIO system buildBatch solutionRoot workFolder solutionDir testProject timeoutSeconds batchFiles collector

let buildCustomMutationBatchUntilCompiles (solutionRoot: string) (workFolder: string) (solutionDir: string) (testProject: string) (timeoutSeconds: int) (batchFiles:
        SourceFileWithMutationCandidates list) (collector: TimingCollector) : Result<CustomMutationBuildState, string> =
    buildCustomMutationBatchUntilCompilesWith buildMutationBatch solutionRoot workFolder solutionDir testProject timeoutSeconds batchFiles collector

let internal categoryWorkspaceFolderName category =
    let environmentVariableName = getMutationSelectorEnvironmentVariableName category
    let categoryName = environmentVariableName.Substring("SABOTA_".Length)
    $"category-{categoryName}"

let private initializeMutationAnalysisProgress totalTests =
    { TotalTests = totalTests
      TestsCompleted = 0
      TotalTestTime = TimeSpan.Zero }

let internal initializeMutationAnalysisOverallProgress totalCandidates =
    { TotalCandidates = totalCandidates
      AnalyzedCandidates = 0 }

let private runTestsForMutationCandidates (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (io: IO) (categoryWorktree: CategoryWorktree) (testExecutionConfiguration: TestExecutionConfiguration option) (timeoutSeconds: int) (selectorEnvironmentVariable: string) (collector: TimingCollector) (progress: MutationAnalysisProgress) (overallProgress: MutationAnalysisOverallProgress) (batchFiles:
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
                { snapshot with
                    Category = getCategory candidate.Kind |> string
                    IsBuilding = false
                    CurrentFile = batchFile.File
                    CurrentMutation = mutationName })

            let testSw = instrumentStartTracking()
            let testOutcome =
                testMutationWithoutBuildWithIO io testExecutionConfiguration runProcessWithMutationIndex categoryWorktree.TestProject categoryWorktree.Folder timeoutSeconds selectorEnvironmentVariable indexedCandidate.
                                                                                                                                             ActivationId
                    collector
            testSw.Stop()

            instrumentPrintProgress progressRegistry workspaceId progress overallProgress (candidate.Range.StartLine, candidate.Kind) (testOutcome, testSw)
            let outcome = Sabota.Report.mutationOutcomeFromRunnerOutcome candidate.SurvivorInterpretation testOutcome
            Sabota.Report.createMutationResult candidate batchFile.Source outcome))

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

let private testExecutionConfigurationForWorktree (io: IO) (categoryWorktree: CategoryWorktree) (timeoutSeconds: int) (existingConfiguration: TestExecutionConfigurationState) =
    match existingConfiguration with
    | Resolved configuration -> configuration, existingConfiguration
    | NotResolved ->
        let configuration =
            resolveTestExecutionConfigurationWithIO
                io
                runProcessWithTimeout
                (fun name -> Environment.GetEnvironmentVariable(name) |> Option.ofObj)
                categoryWorktree.TestProject
                categoryWorktree.Folder
                timeoutSeconds
        if Option.isNone configuration then
            printColor ConsoleColor.Yellow "No supported fail-fast option was detected; mutation tests will run normally."
        configuration, Resolved configuration

let internal buildCategoryBatch (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (io: IO) (workspace: Workspace) (collector: TimingCollector) (overallProgress: MutationAnalysisOverallProgress) (categoryDiscovery: MutationCategoryDiscovery) =
    let category = string categoryDiscovery.Category
    let categoryFolder = io.Path.Combine workspace.Folder (categoryWorkspaceFolderName categoryDiscovery.Category)
    let mutationSelector = getMutationSelectorEnvironmentVariableName categoryDiscovery.Category

    progressRegistry.Update(workspaceId, fun snapshot ->
        { snapshot with
            Category = category
            IsBuilding = true
            IsActive = true
            CurrentFile = ""
            CurrentMutation = "" })

    let categoryWorktree = prepareCategoryWorktreeWithIO io workspace categoryFolder
    let batchFiles = assignActivationIds categoryDiscovery.Files

    writeBuilding ConsoleColor.Cyan $"Preparing isolated batch for category {categoryDiscovery.Category}"

    let buildResult =
        if categoryDiscovery.Category = MutationCategory.Custom then
            buildCustomMutationBatchUntilCompilesWithIO
                io
                (buildMutationBatchWithIO io)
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
            writeBuiltInMutationBatchToWorkFolderWithIO io batchFiles workspace.Config.SolutionRoot categoryWorktree.SolutionDir applyBuiltInMutations collector
            let buildResult = buildMutationBatchWithIO io categoryWorktree.TestProject categoryWorktree.Folder workspace.Config.TimeoutSeconds collector

            match buildResult.Failure with
            | Some buildOutcome ->
                let output = capturedBuildOutput buildResult
                Result.Error (GenericError $"Mutation rewrite build failed for category '{categoryDiscovery.Category}' ({buildOutcome}); no candidate tests were run for this category.{Environment.NewLine}{output}")
            | None -> Result.Ok(batchFiles, [])

    progressRegistry.Update(workspaceId, fun snapshot -> { snapshot with IsBuilding = false; IsActive = false })

    buildResult
    |> Result.map (fun (activeBatchFiles, buildFailedResults) ->
        let failedMutationCount = buildFailedResults.Length
        overallProgress.AnalyzedCandidates <- overallProgress.AnalyzedCandidates + failedMutationCount

        if failedMutationCount > 0 then
            progressRegistry.RecordBuildFailedMutations(workspaceId, failedMutationCount)
            let totals = progressRegistry.ReadTotals()
            printMessage ConsoleColor.Yellow $"  -> Build failed; detected {failedMutationCount} Build Failed Mutation(s), added to analyzed candidates ({totals.CompletedCandidates}/{totals.TotalCandidates})."

        { WorkspaceId = workspaceId
          CategoryWorktree = categoryWorktree
          MutationSelector = mutationSelector
          ActiveBatchFiles = activeBatchFiles
          BuildFailedResults = buildFailedResults
          Collector = collector
          Progress = initializeMutationAnalysisProgress (activeBatchFiles |> List.sumBy (fun batchFile -> batchFile.Candidates.Length))
          OverallProgress = overallProgress })

let internal runTestsForBuiltCategory (progressRegistry: ProgressRegistry) (io: IO) (workspace: Workspace) (existingTestExecutionConfiguration: TestExecutionConfigurationState) (builtBatch: BuiltCategoryBatch) =
    progressRegistry.Update(builtBatch.WorkspaceId, fun snapshot -> { snapshot with IsActive = true; IsBuilding = false })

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
            builtBatch.Progress
            builtBatch.OverallProgress
            builtBatch.ActiveBatchFiles

    Result.Ok(List.append builtBatch.BuildFailedResults testResults, configurationState)

let internal runCategoryBatch (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (io: IO) (workspace: Workspace) (collector: TimingCollector) (overallProgress: MutationAnalysisOverallProgress) (categoryDiscovery: MutationCategoryDiscovery) (existingTestExecutionConfiguration: TestExecutionConfigurationState) =
    let categoryFolder = io.Path.Combine workspace.Folder (categoryWorkspaceFolderName categoryDiscovery.Category)

    try
        match buildCategoryBatch progressRegistry workspaceId io workspace collector overallProgress categoryDiscovery with
        | Result.Error error -> Result.Error error
        | Result.Ok builtBatch ->
            runTestsForBuiltCategory progressRegistry io workspace existingTestExecutionConfiguration builtBatch
    finally
        progressRegistry.Update(workspaceId, fun snapshot ->
            { snapshot with
                IsBuilding = false
                IsActive = false })
        deleteWorkFolderWithIO io categoryFolder

let internal discoverUnionCasesForWorkspace (io: IO) (workspace: Workspace) (files: string list) =
    let solutionSourceFiles = discoverFilesWithIO io (Directories [ workspace.Config.SolutionRoot ])
    let unionCaseFiles = List.append files solutionSourceFiles |> List.distinct
    discoverUnionCasesWithIO io unionCaseFiles

let private runCategoryBatches (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (io: IO) (workspace: Workspace) (collector: TimingCollector) (overallProgress: MutationAnalysisOverallProgress) (discoveries: WorkspaceDiscovery) =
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
                runCategoryBatch progressRegistry workspaceId io workspace categoryCollector overallProgress categoryDiscovery existingTestExecutionConfiguration
                |> Result.map (fun (categoryResults, configurationState) ->
                    List.append priorResults categoryResults, configurationState)
        ) initialResults

    let mergedCategoryTimings = instrumentMergeTimingCollectors (List.ofSeq categoryCollectors)
    collector.entries.AddRange mergedCategoryTimings.entries
    categoryResults |> Result.map fst


/// Discover candidates once and retain their original source for mutation rewriting and reporting.
let internal findDiscoveriesWithInstrumentation (io: IO) config discoveredUnionCases files collector =
    let timer = instrumentStartTracking()
    let discoveries = Discovery.discoverMutationFilesWithUnionCasesWithIO io config.CustomMutations discoveredUnionCases files config.Categories
    let summary = Discovery.summarizeMutationsFiles files discoveries
    let categoryDiscoveries = partitionMutationFilesByCategory discoveries
    instrumentStopAndRecord collector "mutation discovery" timer |> ignore
    {
        Summary = summary
        CategoryDiscoveries = categoryDiscoveries
    }

let internal beginMutationAnalysisWithIO (io: IO) (workspace: Workspace) =
    configureOutput (workspace.Config.TimeoutSeconds >= defaultTestTimeoutSeconds)
    let collector = instrumentCreateTimeCollector ()
    let timer = instrumentStartTracking()
    let runStartedAt = DateTimeOffset.UtcNow

    let files = discoverFilesWithInstrumentationWithIO io workspace.Target collector
    let discoveredUnionCases = discoverUnionCasesForWorkspace io workspace files
    let discoveries = findDiscoveriesWithInstrumentation io workspace.Config discoveredUnionCases files collector

    instrumentPrintMutationDiscoverySummary discoveries.Summary discoveries.CategoryDiscoveries

    { Collector = collector
      Timer = timer
      RunStartedAt = runStartedAt
      Discoveries = discoveries }

let internal finishMutationAnalysisWithIO (io: IO) (workspace: Workspace) (analysisRun: MutationAnalysisRun) (mutationResults: Result<MutationResult list, MultiError>) =
    let overallExecutionTime = instrumentStopAndRecord analysisRun.Collector "overall" analysisRun.Timer

    deleteWorkFolderWithIO io workspace.Folder
    instrumentPrintTimingSummary analysisRun.Collector overallExecutionTime

    mutationResults
    |> Result.map (fun results ->
        { runResult = results
          executionTime = overallExecutionTime })

let runMutationAnalysisWithIO (io: IO) (progressRegistry: ProgressRegistry) (workspaceId: WorkspaceId) (stopProgressRenderer: unit -> unit) workspace :Result<RunResult,MultiError> =
    let analysisRun = beginMutationAnalysisWithIO io workspace
    let overallProgress = initializeMutationAnalysisOverallProgress analysisRun.Discoveries.Summary.TotalMutations
    progressRegistry.Register(workspaceId, analysisRun.Discoveries.Summary.TotalMutations, analysisRun.RunStartedAt, TimeSpan.Zero)

    let mutationResults =
        try
            runCategoryBatches progressRegistry workspaceId io workspace analysisRun.Collector overallProgress analysisRun.Discoveries
        finally
            try
                progressRegistry.MarkCompleted workspaceId
            finally
                stopProgressRenderer ()

    finishMutationAnalysisWithIO io workspace analysisRun mutationResults

let runMutationAnalysis workspace :Result<RunResult,MultiError> =
    let progressRegistry = ProgressRegistry()
    let workspaceId = WorkspaceId(Guid.NewGuid())
    configureOutput (workspace.Config.TimeoutSeconds >= defaultTestTimeoutSeconds)
    let stopProgressRenderer = startProgressRenderer progressRegistry

    try
        runMutationAnalysisWithIO system progressRegistry workspaceId stopProgressRenderer workspace
    finally
        stopProgressRenderer ()
    