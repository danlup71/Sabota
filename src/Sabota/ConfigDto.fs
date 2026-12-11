module Sabota.ConfigDto

open System.Collections.Generic
open System.Text.Json
open Sabota.MutationTypes

[<CLIMutable>]
type CustomMutationDto = {
    Enabled : bool
    Original : string
    Replacement : string
    Description : string
    SurvivorInterpretation : string
}

[<CLIMutable>]
type SabotaConfig = {
    TestProject : string
    SolutionRoot : string
    Timeout : int
    File : string
    Directory : string
    Categories : Dictionary<string, bool>
    CustomMutations : CustomMutationDto array
}

let stringToCategory: Map<string, MutationCategory> =
    Map.ofList [
        "Equality", MutationCategory.Equality
        "RelationalBoundary", MutationCategory.RelationalBoundary
        "RelationalReversal", MutationCategory.RelationalReversal
        "Boolean", MutationCategory.Boolean
        "Arithmetic", MutationCategory.Arithmetic
        "Conditional", MutationCategory.Conditional
        "Option", MutationCategory.Option
        "ReturnListValue", MutationCategory.ReturnListValue
        "ControlFlow", MutationCategory.ControlFlow
    ]

let stringDictionaryToCategoryList (categories : Dictionary<string, bool>) : MutationCategory list =
    categories
    |> Seq.choose (fun (KeyValue (name, enabled)) ->
        match stringToCategory.TryGetValue name with
        | true, category when enabled -> Some category
        | _ -> None
    )
    |> Seq.toList

let CsvStringToCategoryList (categoriesCsv: string) : MutationCategory list =
    categoriesCsv.Split(',')
    |> Array.map (fun s -> s.Trim())
    |> Array.choose (fun name ->
        match stringToCategory.TryGetValue name with
        | true, category -> Some category
        | _ ->
            printfn $"Warning: unknown category '{name}'"
            None
    )
    |> Array.toList

let categoryMapToJson (categories : Map<string, MutationCategory>) : string =
    categories
    |> Map.toList
    |> List.map (fun (name, _) -> $"""        "%s{name}": true""")
    |> String.concat ",\n"

let serializeString (value : string) : string = JsonSerializer.Serialize(value)

let customMutationsToJson (serializeString : string -> string) (discoveredMutations : MutationDefinition list) : string =
    discoveredMutations
    |> List.map (fun mutation ->
        $"""        {{
            "enabled": false,
            "original": {serializeString mutation.Original},
            "replacement": {serializeString mutation.Replacement},
            "description": {serializeString mutation.Description},
            "survivorInterpretation": {serializeString mutation.SurvivorInterpretation}
        }}""")
    |> String.concat ",\n"

let createJsonConfg (testProject : string) (solutionRoot : string) (timeout : int) (categoriesJson : string) (customMutationsJson : string) : string =
    """{
                "testProject": """ + serializeString testProject + """,
                "solutionRoot": """ + serializeString solutionRoot + """,
                "timeout": """ + string timeout + """,
                "file": "",
                "directory": "",
                "categories":
                {
            """ + categoriesJson + """
                },
                "customMutations": [
            """ + customMutationsJson + """
                ]
            }"""