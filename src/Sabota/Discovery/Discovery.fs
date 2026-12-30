module Sabota.Discovery.Discovery

open Sabota.Types.MutationDefinitions
open Sabota.Types.MutationCandidates
open Sabota.Types.MutationTypes
open Sabota.Types.MutatorTypes
open Sabota.Types.AliasTypes
open Sabota.Types.IoTypes
open Sabota.Types.VisitorTypes

open Sabota.Infrastructure.Console
open Sabota.Model
open Sabota.Discovery.Visitor



/// parse again to get the type of the arguments of an operation i.e. to distinguish sum and concatenation 
let private tryTypeCheckSourceForMutationDiscovery (io: IOS) (file: FileSystemPath) (source: SourceCode) =
    try
        let scriptFile = io.Path.ChangeExtension file ".fsx"
        match CompilerDiagnostics.typeCheckScript scriptFile source with
        | CompilerDiagnostics.SourceTypeCheckSucceeded checkResults -> Some checkResults
        | CompilerDiagnostics.SourceTypeCheckAborted ->
            estdPrint $"Unable to type-check %s{file}; arithmetic mutation candidates are excluded."
            None
        | CompilerDiagnostics.SourceTypeCheckFailed error ->
            estdPrint $"Unable to type-check %s{file}: %s{error.Message}; arithmetic mutation candidates are excluded."
            None
    with error ->
        estdPrint $"Unable to type-check %s{file}: %s{error.Message}; arithmetic mutation candidates are excluded."
        None


let private discoverMutationFileFromParsedInput (io: IOS) (allowedCustomMutations: Map<string, MutationDefinition>)
                                                (discoveredUnionCases: DiscoveredUnionCase list)
                                                (file: FileSystemPath)
                                                (allowedBuiltInCategories: MutationCategory list)
                                                (source: SourceCode) parsedInput :
    SourceFileWithDiscoveredCandidates =
    let checkResults = tryTypeCheckSourceForMutationDiscovery io file source

    let candidates =
        findMutationCandidatesWithSemanticCheck discoveredUnionCases allowedCustomMutations allowedBuiltInCategories file source parsedInput checkResults
        |> List.map (enrich allowedCustomMutations)

    { File = file
      Source = source
      Candidates = candidates }

/// Parse a single file and retain its original source with the enriched candidates.
let discoverMutationFileWithUnionCases (io: IOS) (allowedCustomMutations: Map<string, MutationDefinition>)
                                       (discoveredUnionCases: DiscoveredUnionCase list)
                                       (file: FileSystemPath)
                                       (allowedBuiltInCategories: MutationCategory list) :
    SourceFileWithDiscoveredCandidates =
    let source = io.File.ReadAllText file
    let parseResult = CompilerDiagnostics.parseFile file source
    discoverMutationFileFromParsedInput io allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories source parseResult.ParseTree

/// Parse a single file and return all mutation candidates enriched with definitions.
let getUnionCasesCandidates io allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories :
    Mutation list =
    (discoverMutationFileWithUnionCases io allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories).Candidates

/// Discover candidates from all target files while retaining source for later reporting.
let discoverMutationFilesWithUnionCases io allowedCustomMutations discoveredUnionCases files allowedBuiltInCategories :
    SourceFileWithDiscoveredCandidates list =
    files
    |> List.map (fun file ->
        discoverMutationFileWithUnionCases io allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories)

let discoverMutationsForFile (io: IOS) (allowedCustomMutations: Map<string, MutationDefinition>) (file: string) (allowedBuiltInCategories: MutationCategory list) :
    Mutation list =
    let source = io.File.ReadAllText file
    let parseResult = CompilerDiagnostics.parseFile file source
    let discoveredUnionCases = Sabota.Discovery.UnionDiscovery.discoverUnionCasesInParsedInput source parseResult.ParseTree

    (discoverMutationFileFromParsedInput io
        allowedCustomMutations
        discoveredUnionCases
        file
        allowedBuiltInCategories
        source
        parseResult.ParseTree)
        .Candidates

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
let discoverAllMutationsWithUnionCases (io: IOS) (allowedCustomMutations: Map<string, MutationDefinition>) (discoveredUnionCases: DiscoveredUnionCase list) (files: string list) (allowedBuiltInCategories: MutationCategory list) : DiscoverySummary =
    discoverMutationFilesWithUnionCases io allowedCustomMutations discoveredUnionCases files allowedBuiltInCategories
    |> summarizeMutationsFiles files

let discoverAllMutations (io: IOS) (allowedCustomMutations: Map<string, MutationDefinition>) (files: string list) (allowedBuiltInCategories: MutationCategory list) : DiscoverySummary =
    let parsedFiles =
        files
        |> List.map (fun file ->
            let source = io.File.ReadAllText file
            let parseResult = CompilerDiagnostics.parseFile file source
            file, source, parseResult.ParseTree)

    let discoveredUnionCases =
        parsedFiles
        |> List.collect (fun (_, source, parsedInput) -> Sabota.Discovery.UnionDiscovery.discoverUnionCasesInParsedInput source parsedInput)
        |> List.distinctBy _.Name

    let discoveries =
        parsedFiles
        |> List.map (fun (file, source, parsedInput) ->
            discoverMutationFileFromParsedInput io allowedCustomMutations discoveredUnionCases file allowedBuiltInCategories source parsedInput)

    summarizeMutationsFiles files discoveries
