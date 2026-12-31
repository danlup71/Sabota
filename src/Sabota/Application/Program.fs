module Sabota.Application.Program

open Sabota.Application.Args
open Sabota.Types.ArgsTypes
open Sabota.Application.Config
open Sabota.Infrastructure.Console
open Sabota.Infrastructure.Files
open Sabota.Model.Progress
open Sabota.Application.Report
open Sabota.Discovery.UnionDiscovery
open Sabota.Execution.Workspace
open Sabota.Infrastructure.IO


let run (progressRegistry: ProgressRegistry) =
    loadSettings io
    |> Result.bind (fun config ->
        let target = deriveFileTarget config
        validatePaths io config.TestProject config.SolutionRoot target
        |> Result.map (fun _ -> createWorkspace io config target))
    |> Result.bind (fun workspace ->
        let stopProgressRenderer = startProgressRenderer progressRegistry

        let analysisExecution =
            try
                Sabota.Execution.WorkspaceOrchestrator.run io progressRegistry workspace
            finally
                stopProgressRenderer ()

        let completion = finishMutationAnalysis io workspace analysisExecution.AnalysisRun analysisExecution.MutationResults
        printTimingSummary completion.PerformanceSummary
        completion.MutationResults)

match parseArgs (System.Environment.GetCommandLineArgs()) with
| Help ->
    printUsage()
    exit 0

| Version ->
    printVersion()
    exit 0

| Init args ->
    let filesToDiscover = discoverInitFiles io args
    let discoveredUnionCases = discoverUnionCases io filesToDiscover
    discoveredUnionCases
    |> discoverCustomMutations
    |> createOrUpdateConfig io
    |> ignore
    exit 0

| _ ->
    let progressRegistry = ProgressRegistry()

    try
        match run progressRegistry with
        | Result.Ok runResult ->
            reportResults io runResult
            exit 0

        | Result.Error err ->
            printError err
            exit 1
    with
    | Sabota.Infrastructure.ConfigJson.ConfigLoadException _ -> exit 1
    
