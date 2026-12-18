module Sabota.Discovery

open System.IO
open Sabota.MuationDefinitions
open Sabota.MutationCandidates
open Sabota.MutationTypes
open Sabota.MutatorTypes
open Sabota.Types.AliasTypes
open Sabota.Visitor
open Sabota.VisitorTypes
open Sabota.Types.IO
open Sabota.WorkspaceTypes

let private discoverMutationFileFromParsedInputWithIO (io: IO) (allowedCustomMutations: Map<string, MutationDefinition>)
                                                (discoveredUnionCases: DiscoveredUnionCase list)
                                                (file: FileSystemPath)
                                                (allowedBuiltInCategories: MutationCategory list)
                                                (source: SourceCode) parsedInput :
    SourceFileWithDiscoveredCandidates =
    let checkResults = CompilerDiagnostics.tryTypeCheckSourceForMutationDiscoveryWithIO io file source

    let candidates =
        findMutationCandidatesWithSemanticCheck discoveredUnionCases allowedCustomMutations allowedBuiltInCategories file source parsedInput checkResults
        |> List.map (enrich allowedCustomMutations)

    { File = file
      Source = source
      Candidates = candidates }

/// Parse a single file and retain its original source with the enriched candidates.
let discoverMutationFileWithUnionCasesWithIO (io: IO) (allowedCustomMutations: Map<string, MutationDefinition>)
                                       (discoveredUnionCases: DiscoveredUnionCase list)
                                       (file: FileSystemPath)
                                       (allowedBuiltInCategories: MutationCategory list) :
    SourceFileWithDiscoveredCandidates =
    let source = io.File.ReadAllText file
    let parseResult = CompilerDiagnostics.parseFile file source
    discoverMutationFileFromParsedInputWithIO io allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories source parseResult.ParseTree

let discoverMutationFileWithUnionCases (allowedCustomMutations: Map<string, MutationDefinition>)
                                       (discoveredUnionCases: DiscoveredUnionCase list)
                                       (file: FileSystemPath)
                                       (allowedBuiltInCategories: MutationCategory list) :
    SourceFileWithDiscoveredCandidates =
    discoverMutationFileWithUnionCasesWithIO system allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories

/// Parse a single file and return all mutation candidates enriched with definitions.
let getUnionCasesCandidatesWithIO io allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories :
    Mutation list =
    (discoverMutationFileWithUnionCasesWithIO io allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories).Candidates

let getUnionCasesCandidates allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories : Mutation list =
    getUnionCasesCandidatesWithIO system allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories

/// Discover candidates from all target files while retaining source for later reporting.
let discoverMutationFilesWithUnionCasesWithIO io allowedCustomMutations discoveredUnionCases files allowedBuiltInCategories :
    SourceFileWithDiscoveredCandidates list =
    files
    |> List.map (fun file ->
        discoverMutationFileWithUnionCasesWithIO io allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories)

let discoverMutationFilesWithUnionCases allowedCustomMutations discoveredUnionCases files allowedBuiltInCategories :
    SourceFileWithDiscoveredCandidates list =
    discoverMutationFilesWithUnionCasesWithIO system allowedCustomMutations discoveredUnionCases files allowedBuiltInCategories

let discoverMutationsForFileWithIO (io: IO) (allowedCustomMutations: Map<string, MutationDefinition>) (file: string) (allowedBuiltInCategories: MutationCategory list) :
    Mutation list =
    let source = io.File.ReadAllText file
    let parseResult = CompilerDiagnostics.parseFile file source
    let discoveredUnionCases = UnionDiscovery.discoverUnionCasesInParsedInput source parseResult.ParseTree

    (discoverMutationFileFromParsedInputWithIO io
        allowedCustomMutations
        discoveredUnionCases
        file
        allowedBuiltInCategories
        source
        parseResult.ParseTree)
        .Candidates

let discoverMutationsForFile (allowedCustomMutations: Map<string, MutationDefinition>) (file: string) (allowedBuiltInCategories: MutationCategory list) :
    Mutation list =
    discoverMutationsForFileWithIO system allowedCustomMutations file allowedBuiltInCategories

/// Summarize candidates discovered from the retained per-file source data.
let summarizeMutationsFiles (files: string list) (discoveries: SourceFileWithDiscoveredCandidates list) : DiscoverySummary =
    let fileSummaries =
        discoveries
        |> List.map (fun discovery ->
            { File = discovery.File
              MutationCount = List.length discovery.Candidates })

    let allCandidates = discoveries |> List.collect _.Candidates
    let categories =
        allCandidates
        |> List.map (fun c -> getCategory c.Kind)
        |> List.countBy id
        |> List.map (fun (cat, count) -> { Category = cat; Count = count })
        |> List.sortByDescending (fun c -> c.Count)

    {
        TotalFiles = List.length files
        TotalMutations = List.length allCandidates
        Files = fileSummaries
        Categories = categories
    }

/// Scan all target files and return a summary of discovered mutations per file.
let discoverAllMutationsWithUnionCasesWithIO (io: IO) (allowedCustomMutations: Map<string, MutationDefinition>) (discoveredUnionCases: DiscoveredUnionCase list) (files: string list) (allowedBuiltInCategories: MutationCategory list) : DiscoverySummary =
    discoverMutationFilesWithUnionCasesWithIO io allowedCustomMutations discoveredUnionCases files allowedBuiltInCategories
    |> summarizeMutationsFiles files

let discoverAllMutationsWithUnionCases (allowedCustomMutations: Map<string, MutationDefinition>) (discoveredUnionCases: DiscoveredUnionCase list) (files: string list) (allowedBuiltInCategories: MutationCategory list) : DiscoverySummary =
    discoverAllMutationsWithUnionCasesWithIO system allowedCustomMutations discoveredUnionCases files allowedBuiltInCategories

let discoverAllMutationsWithIO (io: IO) (allowedCustomMutations: Map<string, MutationDefinition>) (files: string list) (allowedBuiltInCategories: MutationCategory list) : DiscoverySummary =
    let parsedFiles =
        files
        |> List.map (fun file ->
            let source = io.File.ReadAllText file
            let parseResult = CompilerDiagnostics.parseFile file source
            file, source, parseResult.ParseTree)

    let discoveredUnionCases =
        parsedFiles
        |> List.collect (fun (_, source, parsedInput) -> UnionDiscovery.discoverUnionCasesInParsedInput source parsedInput)
        |> List.distinctBy _.Name

    let discoveries =
        parsedFiles
        |> List.map (fun (file, source, parsedInput) ->
            discoverMutationFileFromParsedInputWithIO io allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories source parsedInput)

    summarizeMutationsFiles files discoveries

let discoverAllMutations (allowedCustomMutations: Map<string, MutationDefinition>) (files: string list) (allowedBuiltInCategories: MutationCategory list) : DiscoverySummary =
    discoverAllMutationsWithIO system allowedCustomMutations files allowedBuiltInCategories