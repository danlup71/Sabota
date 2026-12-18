open Sabota.Args
open Sabota.ArgsTypes
open Sabota.Config
open Sabota.Files
open Sabota.Report
open Sabota.UnionDiscovery
open Sabota.Workspace
open Sabota.Types.IO

let io = system

// src/Sabota/bin/Debug/net10.0/Sabota.exe -t resources/Test1/Test1.fsproj -p resources/Sample1/Sample1.fsproj -f resources/Sample1/Sample3.fs

let run() =
    loadSettingsWithIO io
    |> Result.bind (createWorkspaceWithIO io)
    |> Result.bind (runMutationAnalysisWithIO io)

match parseArgs (System.Environment.GetCommandLineArgs()) with
| Help ->
    Sabota.Args.printUsage()
    exit 0

| Version ->
    Sabota.Args.printVersion()
    exit 0

| Init args ->
    let filesToDiscover = discoverInitFilesWithIO io args
    let discoveredUnionCases = discoverUnionCasesWithIO io filesToDiscover
    discoveredUnionCases
    |> discoverCustomMutations
    |> createOrUpdateConfigWithIO io
    |> ignore
    exit 0

| _ ->
    try
        match run() with
        | Result.Ok runResult ->
            reportResultsWithIO io runResult
            exit 0

        | Result.Error err ->
            Sabota.Args.printError err
            exit 1
    with
    | Sabota.ConfigJson.ConfigLoadException _ -> exit 1
    
