module Sabota.Config

open System
open System.Collections.Generic
open System.IO
open Sabota.ConfigDto
open Sabota.ConfigDtoTypes
open Sabota.ConfigJson
open Sabota.Console
open Sabota.KernelFunctions
open Sabota.MutationTypes


let defaultConfigPath () = Path.Combine(Directory.GetCurrentDirectory(), "sabota.json")

let oldConfigFileName = "sabota_config.json"
let newConfigFileName = "sabota.json"

/// Renames the old config file (sabota_config.json) to the new name (sabota.json)
let migrateOldConfig () : bool =
    let configDir = Directory.GetCurrentDirectory()
    let oldPath = Path.Combine(configDir, oldConfigFileName)
    let newPath = Path.Combine(configDir, newConfigFileName)
    if File.Exists oldPath && not (File.Exists newPath) then
        try
            File.Move(oldPath, newPath)
            stdPrint $"Info: renamed old config file '%s{oldConfigFileName}' to '%s{newConfigFileName}'"
            true
        with
        | :? IOException ->
            stdPrint $"Warning: could not rename old config file '%s{oldConfigFileName}' to '%s{newConfigFileName}'"
            false
    else
        false

/// Generates custom mutations from discovered union cases.
let private buildMutationNameLookup (cases: DiscoveredUnionCase list) =
    let counts =
        cases
        |> List.countBy _.Original
        |> Map.ofList

    fun (unionCase: DiscoveredUnionCase) ->
        match Map.tryFind unionCase.Original counts with
        | Some count when count > 1 -> unionCase.Name
        | _ -> unionCase.Original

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

let private mutationsForUnionGroup
    (getMutationName: DiscoveredUnionCase -> string)
    (unionCases: DiscoveredUnionCase list)
    : MutationDefinition list =
    [ for originalCase in unionCases do
          for replacementCase in unionCases do
              if originalCase.Name <> replacementCase.Name
                 && originalCase.PayloadTypes = replacementCase.PayloadTypes then
                  yield createMutationPair getMutationName originalCase replacementCase ]

let private ensureUniqueDescriptions (mutations: MutationDefinition list) : MutationDefinition list =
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
    let getMutationName = buildMutationNameLookup discoveredUnionCases

    discoveredUnionCases
    |> List.groupBy _.UnionTypeName
    |> List.collect (snd >> mutationsForUnionGroup getMutationName)
    |> ensureUniqueDescriptions

let createOrUpdateConfig (discoveredMutations: MutationDefinition list) : bool =
    let configurationFile = defaultConfigPath ()
    if File.Exists configurationFile then
        updateCustomMutations configurationFile discoveredMutations

        stdPrint $"Updated existing config file at '%s{configurationFile}'"
        false
    else
        let categoriesJson = categoryMapToJson stringToCategory
        let customMutationsJson = customMutationsToJson serializeString discoveredMutations
        let json = createJsonConfg "Path_To_UnitTest.fsproj" "Path_To_Solution_Folder" defaultTestTimeoutSeconds categoriesJson customMutationsJson
        File.WriteAllText(configurationFile, json)
        stdPrint $"Created config file at '%s{configurationFile}'"
        true

let parseCategories (categories : Dictionary<string, bool>) : MutationCategory list =
    categories
    |> stringDictionaryToCategoryList

let parseCustomMutations (customMutations : CustomMutationDto array) : Map<string, MutationDefinition> =
    if isNull customMutations then
        Map.empty
    else
        customMutations
        |> Array.mapi (fun index mutation ->
            if isNull (box mutation) then
                failConfigLoad $"Invalid config value for 'customMutations[{index}]': a value is required."

            let validateField fieldName value =
                if String.IsNullOrWhiteSpace value then
                    failConfigLoad $"Invalid config value for 'customMutations[{index}].{fieldName}': a value is required."
                value

            let original = validateField "original" mutation.Original
            let replacement = validateField "replacement" mutation.Replacement
            let description = validateField "description" mutation.Description
            let survivorInterpretation = validateField "survivorInterpretation" mutation.SurvivorInterpretation

            if mutation.Enabled then
                Some (
                    description,
                    { Original = original
                      Replacement = replacement
                      Description = description
                      SurvivorInterpretation = survivorInterpretation }
                )
            else
                None
        )
        |> Seq.choose id
        |> Map.ofSeq

let private validateAndConvert (configDto : SabotaConfig) : ConfigDefaults =
    if String.IsNullOrEmpty configDto.TestProject then
        failConfigLoad "Invalid config value for 'testProject': a value is required."

    if String.IsNullOrEmpty configDto.SolutionRoot then
        failConfigLoad "Invalid config value for 'solutionRoot': a value is required."

    if configDto.Timeout <= 0 then
        failConfigLoad "Invalid config value for 'timeout': expected a positive integer number of seconds."

    if isNull configDto.Categories then
        failConfigLoad "Invalid config value for 'categories': a value is required."

    {
        TestProject = configDto.TestProject
        SolutionRoot = configDto.SolutionRoot
        TimeoutSeconds = configDto.Timeout
        File = stringToOption configDto.File
        Directory = stringToOption configDto.Directory
        Categories = parseCategories configDto.Categories
        CustomMutations = parseCustomMutations configDto.CustomMutations
    }

let loadConfig (configPath : string) : ConfigDefaults =
    deserializeConfigurationFile configPath
    |> validateAndConvert
