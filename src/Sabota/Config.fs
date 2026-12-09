module Sabota.Config

open System
open System.IO
open System.Text.Json
open Sabota.MutationTypes



let defaultConfigPath () = Path.Combine(Directory.GetCurrentDirectory(), "sabota.json")

let oldConfigFileName = "sabota_config.json"
let newConfigFileName = "sabota.json"

/// Renames the old config file (sabota_config.json) to the new name (sabota.json)
/// if the old file exists and the new one does not. Returns true if migration happened.
let migrateOldConfig () : bool =
    let configDir = Directory.GetCurrentDirectory()
    let oldPath = Path.Combine(configDir, oldConfigFileName)
    let newPath = Path.Combine(configDir, newConfigFileName)
    if File.Exists oldPath && not (File.Exists newPath) then
        try
            File.Move(oldPath, newPath)
            printfn $"Info: renamed old config file '%s{oldConfigFileName}' to '%s{newConfigFileName}'"
            true
        with
        | :? IOException ->
            printfn $"Warning: could not rename old config file '%s{oldConfigFileName}' to '%s{newConfigFileName}'"
            false
    else
        false

let categoryMap : Map<string, MutationCategory> =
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

let allCategories () : MutationCategory list =
    categoryMap.Values |> Seq.toList

let parseCategoriesElement (categoriesElement : JsonElement) : MutationCategory list =
    if categoriesElement.ValueKind = JsonValueKind.Object then
        categoriesElement.EnumerateObject()
        |> Seq.choose (fun (prop : JsonProperty) ->
            match categoryMap.TryGetValue prop.Name with
            | true, category ->
                let enabled = prop.Value.GetBoolean()
                if enabled then Some category else None
            | _ -> None
        )
        |> Seq.toList
    else
        printfn "Warning: 'categories' is not an object, using all categories"
        allCategories ()

let parseCategoriesString (categoriesStr : string) : MutationCategory list =
    categoriesStr.Split(',')
    |> Array.map (fun s -> s.Trim())
    |> Array.choose (fun name ->
        match categoryMap.TryGetValue name with
        | true, category -> Some category
        | _ ->
            printfn $"Warning: unknown category '{name}'"
            None
    )
    |> Array.toList

let parseCustomMutationsElement (customMutationsElement : JsonElement) : Map<string, MutationDefinition> =
    if customMutationsElement.ValueKind = JsonValueKind.Array then
        customMutationsElement.EnumerateArray()
        |> Seq.choose (fun mutationElement ->
            if mutationElement.ValueKind <> JsonValueKind.Object then
                None
            else
                let mutable enabledElement = Unchecked.defaultof<JsonElement>
                let mutable nameElement = Unchecked.defaultof<JsonElement>
                let mutable originalElement = Unchecked.defaultof<JsonElement>
                let mutable replacementElement = Unchecked.defaultof<JsonElement>
                let mutable descriptionElement = Unchecked.defaultof<JsonElement>
                let mutable survivorInterpretationElement = Unchecked.defaultof<JsonElement>

                let hasEnabled = mutationElement.TryGetProperty("enabled", &enabledElement)
                let hasName = mutationElement.TryGetProperty("name", &nameElement)
                let hasOriginal = mutationElement.TryGetProperty("original", &originalElement)
                let hasReplacement = mutationElement.TryGetProperty("replacement", &replacementElement)
                let hasDescription = mutationElement.TryGetProperty("description", &descriptionElement)
                let hasSurvivorInterpretation = mutationElement.TryGetProperty("survivorInterpretation", &survivorInterpretationElement)

                if hasEnabled && enabledElement.ValueKind = JsonValueKind.True
                   && hasName && nameElement.ValueKind = JsonValueKind.String
                   && hasOriginal && originalElement.ValueKind = JsonValueKind.String
                   && hasReplacement && replacementElement.ValueKind = JsonValueKind.String
                   && hasDescription && descriptionElement.ValueKind = JsonValueKind.String
                   && hasSurvivorInterpretation && survivorInterpretationElement.ValueKind = JsonValueKind.String then
                    let name = nameElement.GetString()
                    Some (
                        name,
                        { Original = originalElement.GetString()
                          Replacement = replacementElement.GetString()
                          Description = descriptionElement.GetString()
                          SurvivorInterpretation = survivorInterpretationElement.GetString() }
                    )
                else
                    None
        )
        |> Map.ofSeq
    else
        printfn "Warning: 'customMutations' is not an array, using no custom mutations"
        Map.empty


let resolvePathRelativeToConfig (configPath : string) (path : string) : string =
    let configDir =
        match Path.GetDirectoryName configPath with
        | null -> Environment.CurrentDirectory
        | dir -> dir
    path.Split(',')
    |> Array.map _.Trim()
    |> Array.map (fun p ->
        // If the path contains a rooted path (e.g., "-d C:\path"), extract it
        let separators : char array = [|' '; '\t'|]
        let parts = p.Split(separators, StringSplitOptions.RemoveEmptyEntries)
        let rootedPart =
            parts
            |> Array.tryFind (fun (part : string) -> Path.IsPathRooted part)
        match rootedPart with
        | Some rooted -> Path.GetFullPath rooted
        | None ->
            if Path.IsPathRooted p then
                Path.GetFullPath p
            else
                Path.GetFullPath (Path.Combine(configDir, p))
    )
    |> String.concat ","

/// Creates a sabota.json config file in the current directory if it does not already exist.
/// The file has all categories enabled and placeholder paths for testProject and solutionRoot.
/// Returns true if the file was created, false if it already existed.
let initConfig () : bool =
    let path = defaultConfigPath ()
    if File.Exists path then
        printfn $"Config file already exists at '%s{path}'"
        false
    else
        let categoriesJson =
            categoryMap
            |> Map.toList
            |> List.map (fun (name, _) -> $"""        "%s{name}": true""")
            |> String.concat ",\n"
        let json =
            """{
                "testProject": "Path_To_UnitTest.fsproj",
                "solutionRoot": "Path_To_Solution_Folder",
                "file": "",
                "directory": "",
                "categories":
                {
            """ + categoriesJson + """
                },
                "customMutations": []
            }"""
        File.WriteAllText(path, json)
        printfn $"Created config file at '%s{path}'"
        true

let loadConfig (configPath : string) : ConfigDefaults =
    if not (File.Exists configPath) then
        printfn $"Warning: config file not found at {configPath}, using defaults"
        {
            TestProject = ""
            SolutionRoot = ""
            File = None
            Directory = None
            Categories = allCategories ()
            CustomMutations = Map.empty
        }
    else
        let json = File.ReadAllText configPath
        use doc = JsonDocument.Parse(json)
        let root = doc.RootElement

        let getStringOpt (key : string) : string option =
            let mutable elem : JsonElement = Unchecked.defaultof<JsonElement>
            if root.TryGetProperty(key, &elem) then
                match elem.GetString() with
                | null -> None
                | value ->
                    if String.IsNullOrEmpty value then None else Some (resolvePathRelativeToConfig configPath value)
            else
                None

        let testProject = getStringOpt "testProject"
        let solutionRoot = getStringOpt "solutionRoot"
        let file = getStringOpt "file"
        let directory = getStringOpt "directory"

        let categories =
            let mutable elem : JsonElement = Unchecked.defaultof<JsonElement>
            if root.TryGetProperty("categories", &elem) then
                parseCategoriesElement elem
            else
                printfn "Warning: 'categories' key not found in config, using all categories"
                allCategories ()

        let customMutations =
            let mutable elem : JsonElement = Unchecked.defaultof<JsonElement>
            if root.TryGetProperty("customMutations", &elem) then
                parseCustomMutationsElement elem
            else
                Map.empty

        {
            TestProject = Option.defaultValue "" testProject
            SolutionRoot = Option.defaultValue "" solutionRoot
            File = file
            Directory = directory
            Categories = categories
            CustomMutations = customMutations
        }


