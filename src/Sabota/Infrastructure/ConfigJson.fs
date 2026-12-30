module Sabota.Infrastructure.ConfigJson

open System.IO
open System.Text.Json
open System.Text.Json.Nodes
open Sabota.Types.ConfigDtoTypes
open Sabota.Infrastructure.Console
open Sabota.Types.MutationTypes
open Sabota.Types.IoTypes

exception ConfigLoadException of string

let createJsonSerializerOptions () =
    JsonSerializerOptions(PropertyNameCaseInsensitive = true)

let failConfigLoad (message : string) : 'a =
    stdPrint $"%s{message}"
    raise (ConfigLoadException message)

let deserializeConfigurationFile (io: IOS) (path : string) : SabotaConfig =
    if not (io.File.Exists path) then
        failConfigLoad $"Config file not found at '{path}'. Please run 'sabota init' to create it."
    else
        try
            let json = io.File.ReadAllText path
            match JsonSerializer.Deserialize<SabotaConfig>(json, createJsonSerializerOptions()) |> Option.ofObj with
            | Some config -> config
            | None -> failConfigLoad $"Malformed config file at '{path}': The configuration root must be a JSON object."
        with
        | :? JsonException as error ->
            let location =
                if error.LineNumber.HasValue then
                    let line = error.LineNumber.Value + 1L
                    if error.BytePositionInLine.HasValue then
                        let column = error.BytePositionInLine.Value + 1L
                        $" at line {line}, column {column}"
                    else
                        $" at line {line}"
                else
                    ""
            failConfigLoad $"Malformed config file at '{path}': Malformed JSON{location}: {error.Message}"
        | :? IOException as error ->
            failConfigLoad $"Could not read config file at '{path}': {error.Message}"

let updateCustomMutations (io: IOS) (path : string) (mutations : MutationDefinition list) : unit =
    let config = JsonNode.Parse(io.File.ReadAllText path).AsObject()
    let customMutations = JsonArray()
    config["customMutations"] <- customMutations

    for mutationDefinition in mutations do
        let mutation = JsonObject()
        mutation["enabled"] <- JsonValue.Create(false)
        mutation["original"] <- JsonValue.Create(mutationDefinition.Original)
        mutation["replacement"] <- JsonValue.Create(mutationDefinition.Replacement)
        mutation["description"] <- JsonValue.Create(mutationDefinition.Description)
        mutation["survivorInterpretation"] <- JsonValue.Create(mutationDefinition.SurvivorInterpretation)
        customMutations.Add(mutation)

    let options = JsonSerializerOptions(WriteIndented = true)
    io.File.WriteAllText path (JsonSerializer.Serialize(config, options))
