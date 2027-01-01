module Sabota.Application.Config

open System
open System.Collections.Generic
open System.IO // TODO danlup is for IOException
open Sabota.Types.ConfigDtoTypes
open Sabota.Types.MultiError
open Sabota.Types.MutationTypes
open Sabota.Types.IoTypes
open Sabota.Model.KernelFunctions
open Sabota.Infrastructure.ConfigDto
open Sabota.Infrastructure.ConfigJson
open Sabota.Infrastructure.Console


let oldConfigFileName = "sabota_config.json"
let newConfigFileName = "sabota.json"

let defaultConfigPath (io: IOS) = io.Path.Combine (io.Directory.GetCurrentDirectory()) newConfigFileName

/// Renames the old config file (sabota_config.json) to the new name (sabota.json)
let migrateOldConfig (io: IOS)  =
    let configDir = io.Directory.GetCurrentDirectory()
    let oldPath = io.Path.Combine configDir oldConfigFileName
    let newPath = io.Path.Combine configDir newConfigFileName
    if io.File.Exists oldPath && not (io.File.Exists newPath) then
        try
            io.File.Move oldPath newPath
            stdPrint $"Info: renamed old config file '%s{oldConfigFileName}' to '%s{newConfigFileName}'"
        with
        | :? IOException ->
            stdPrint $"Warning: could not rename old config file '%s{oldConfigFileName}' to '%s{newConfigFileName}'"



/// Returns a function that picks [Name] instead of [Original] when [Original] is duplicated
let private buildMutationNameResolver (cases: DiscoveredUnionCase list) =
    let counts =
        cases
        |> List.countBy _.Original
        |> Map.ofList

    fun (unionCase: DiscoveredUnionCase) ->
        match Map.tryFind unionCase.Original counts with
        | Some count when count > 1 -> unionCase.Name
        | _ -> unionCase.Original

/// Builds one MutationDefinition pair with original and replacement
let private createMutationPair
    (getMutationName: DiscoveredUnionCase -> string)
    (originalCase: DiscoveredUnionCase)
    (replacementCase: DiscoveredUnionCase)
    : MutationDefinition =
    { Description = $"{originalCase.Original}To{replacementCase.Original}"
      Original = getMutationName originalCase
      Replacement = getMutationName replacementCase
      SurvivorInterpretation =
        $"The tests did not detect that a successful {originalCase.Original} became an {replacementCase.Original}." }

let private getCompatibleCustomMutations
    (getMutationName: DiscoveredUnionCase -> string)
    (unionCases: DiscoveredUnionCase list)
    : MutationDefinition list =
    [ for originalCase in unionCases do
          for replacementCase in unionCases do
              if originalCase.Name <> replacementCase.Name
                 && originalCase.PayloadTypes = replacementCase.PayloadTypes then
                  yield createMutationPair getMutationName originalCase replacementCase ]

let private ensureSuffixedUniqueDescriptions (mutations: MutationDefinition list) : MutationDefinition list =
    let usedDescriptions = HashSet<string>(StringComparer.Ordinal)

    mutations
    |> List.map (fun mutation ->
        let mutable candidate = mutation.Description
        let mutable suffix = 1

        while not (usedDescriptions.Add(candidate)) do
            candidate <- $"{mutation.Description}_{suffix}"
            suffix <- suffix + 1

        { mutation with Description = candidate })

let discoverCustomMutations (discoveredUnionCases: DiscoveredUnionCase list) : MutationDefinition list =
    let getMutationName = buildMutationNameResolver discoveredUnionCases

    discoveredUnionCases
    |> List.groupBy _.UnionTypeName
    |> List.collect (snd >> getCompatibleCustomMutations getMutationName)
    |> ensureSuffixedUniqueDescriptions

let createOrUpdateConfig (io: IOS) (discoveredMutations: MutationDefinition list) : bool =
    let configurationFile = defaultConfigPath io
    if io.File.Exists configurationFile then
        updateCustomMutations io configurationFile discoveredMutations

        stdPrint $"Updated existing config file at '%s{configurationFile}'"
        false
    else
        let categoriesJson = categoryMapToJson stringToCategory
        let customMutationsJson = customMutationsToJson serializeString discoveredMutations
        let json =
            createJsonConfg
                "Path_To_UnitTest.fsproj"
                "Path_To_Solution_Folder"
                defaultTestTimeoutSeconds
                defaultParallelization
                defaultParallelCores
                categoriesJson
                customMutationsJson
        io.File.WriteAllText configurationFile json
        stdPrint $"Created config file at '%s{configurationFile}'"
        true



let private parseCategories (categories : Dictionary<string, bool>) : MutationCategory list =
    categories
    |> stringDictionaryToCategoryList

let private createMutationTupleOpt (index:int) (mutation:CustomMutationDto) =
    if isNull (box mutation) then
        failConfigLoad $"Invalid config value for 'customMutations[{index}]': a value is required."

    let validateField fieldName value =
        if String.IsNullOrWhiteSpace value then
            failConfigLoad $"Invalid config value for 'customMutations[{index}].{fieldName}': a value is required."
        value

    let description = validateField "description" mutation.Description

    if mutation.Enabled then
        Some (
            description,
            { Original = validateField "original" mutation.Original
              Replacement = validateField "replacement" mutation.Replacement
              Description = description
              SurvivorInterpretation = validateField "survivorInterpretation" mutation.SurvivorInterpretation }
        )
    else
        None  

let private parseCustomMutations (customMutations : CustomMutationDto array) : Map<string, MutationDefinition> =
    if isNull customMutations then
        Map.empty
    else
        customMutations
        |> Array.mapi (fun index mutation -> createMutationTupleOpt index mutation )
        |> Seq.choose id
        |> Map.ofSeq

let private validateAndConvert (configDto : SabotaConfig) : ConfigDefaults =
    if String.IsNullOrEmpty configDto.TestProject then
        failConfigLoad "Invalid config value for 'testProject': a value is required."

    if String.IsNullOrEmpty configDto.SolutionRoot then
        failConfigLoad "Invalid config value for 'solutionRoot': a value is required."

    if configDto.Timeout <= 0 then
        failConfigLoad "Invalid config value for 'timeout': expected a positive integer number of seconds."

    let parallelization =
        if configDto.Parallelization.HasValue then configDto.Parallelization.Value
        else defaultParallelization

    let cores =
        if configDto.Cores.HasValue then configDto.Cores.Value
        else defaultParallelCores

    if cores <= 0 then
        failConfigLoad "Invalid config value for 'cores': expected a positive integer."

    if isNull configDto.Categories then
        failConfigLoad "Invalid config value for 'categories': a value is required."

    {
        TestProject = configDto.TestProject
        SolutionRoot = configDto.SolutionRoot
        TimeoutSeconds = configDto.Timeout
        Parallelization = parallelization
        Cores = cores
        File = stringToOption configDto.File
        Directory = stringToOption configDto.Directory
        Categories = parseCategories configDto.Categories
        CustomMutations = parseCustomMutations configDto.CustomMutations
    }

let loadConfig (io: IOS) (configPath : string)  =
    try
        deserializeConfigurationFile io configPath
        |> validateAndConvert
        |> Ok
    with
    | :? ConfigLoadException as ex ->
        Error (ValidationError ex.Message)
