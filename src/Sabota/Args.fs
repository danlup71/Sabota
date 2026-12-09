module Sabota.Args

open System
open System.IO
open Sabota.Config
open Sabota.MultiError
open Sabota.MutationTypes

type ParsedArgs = {
    TestProject : string option
    SolutionRoot : string option
    Target : FileTarget option
    Categories : string option
    ConfigPath : string option
}

type ParseResult =
    | Ok of ParsedArgs
    | Init of ParsedArgs
    | Help
    | Version
    | Error of string

let hasInitParameters (args : ParsedArgs) : bool =
    args.TestProject.IsSome
    || args.SolutionRoot.IsSome
    || args.Target.IsSome
    || args.Categories.IsSome
    || args.ConfigPath.IsSome

let parseArgs (args : string[]) : ParseResult =
    let mutable testProject = None
    let mutable solutionRoot = None
    let mutable filePath = None
    let mutable directoryPath = None
    let mutable categories = None
    let mutable configPath = None
    let mutable isInit = false
    let mutable isHelp = false
    let mutable isVersion = false

    let rec loop i =
        if i >= args.Length then ()
        else
            match args[i] with
            | "init" ->
                isInit <- true
                loop (i + 1)
            | "help" | "--help" ->
                isHelp <- true
                loop (i + 1)
            | "--version" ->
                isVersion <- true
                loop (i + 1)
            | "-t" when i + 1 < args.Length ->
                testProject <- Some args[i + 1]
                loop (i + 2)
            | "-s" when i + 1 < args.Length ->
                solutionRoot <- Some args[i + 1]
                loop (i + 2)
            | "-f" when i + 1 < args.Length ->
                let files = args[i + 1].Split(',') |> Array.map (fun s -> s.Trim()) |> Array.toList
                filePath <- Some files
                loop (i + 2)
            | "-d" when i + 1 < args.Length ->
                let dirs = args[i + 1].Split(',') |> Array.map (fun s -> s.Trim()) |> Array.toList
                directoryPath <- Some dirs
                loop (i + 2)
            | "-c" when i + 1 < args.Length ->
                categories <- Some args[i + 1]
                loop (i + 2)
            | "-config" when i + 1 < args.Length ->
                configPath <- Some args[i + 1]
                loop (i + 2)
            | _ ->
                loop (i + 1)

    loop 0

    let target =
        match filePath, directoryPath with
        | Some fs, None -> Some (Files fs)
        | None, Some ds -> Some (Directories ds)
        | None, None -> None
        | _, _ -> None

    let parsedArgs = {
        TestProject = testProject
        SolutionRoot = solutionRoot
        Target = target
        Categories = categories
        ConfigPath = configPath
    }

    if isHelp then
        Help
    elif isVersion then
        Version
    elif filePath.IsSome && directoryPath.IsSome then
        Error "-f and -d are mutually exclusive; specify only one"
    elif isInit then
        Init parsedArgs
    else
        Ok parsedArgs

let loadSettings () : Result<ConfigDefaults, MultiError> =
    migrateOldConfig () |> ignore

    let cliResult : Result<ParsedArgs, MultiError> =
        match parseArgs (Environment.GetCommandLineArgs()) with
        | Ok args -> Result.Ok args
        | Error msg -> Result.Error (ParseError msg)
        | Init _ -> Result.Error (ParseError "Unexpected 'init' argument in loadSettings")
        | Help -> Result.Error (ParseError "Unexpected 'help' argument in loadSettings")
        | Version -> Result.Error (ParseError "Unexpected '--version' argument in loadSettings")

    let configPath =
        cliResult
        |> Result.map (fun args -> defaultArg args.ConfigPath (defaultConfigPath ()))
        |> Result.defaultWith (fun _ -> defaultConfigPath ())

    let config = loadConfig configPath

    cliResult
    |> Result.bind (fun cli ->
        let testProjectOpt =
            match cli.TestProject with
            | Some v -> Some v
            | None -> Some config.TestProject
        match testProjectOpt with
        | None -> Result.Error (MissingTestProject "Missing required argument: -t (test project). Set it via CLI or in sabota.json.")
        | Some _ -> Result.Ok (cli, testProjectOpt)
    )
    |> Result.bind (fun (cli, testProjectOpt) ->
        let solutionRootOpt =
            match cli.SolutionRoot with
            | Some v -> Some v
            | None -> Some config.SolutionRoot
        match solutionRootOpt with
        | None -> Result.Error (MissingSolutionRoot "Missing required argument: -s (solution root). Set it via CLI or in sabota.json.")
        | Some _ -> Result.Ok (cli, testProjectOpt, solutionRootOpt)
    )
    |> Result.bind (fun (cli, testProjectOpt, solutionRootOpt) ->
        let testProject = defaultArg testProjectOpt "impossible"
        let solutionRoot = defaultArg solutionRootOpt "impossible"

        // Resolve target: CLI takes precedence, then config, then fallback to solution root
        let fileOpt, directoryOpt =
            match cli.Target with
            | Some (Files files) ->
                let abs_files = List.map Path.GetFullPath files
                Some (String.concat "," abs_files), None
            | Some (Directories dirs) ->
                let abs_dirs = List.map Path.GetFullPath dirs
                None, Some (String.concat "," abs_dirs)
            | None ->
                match config.File, config.Directory with
                | Some f, _ -> Some f, None
                | _, Some d -> None, Some d
                | None, None ->
                    printfn "Neither -f nor -d provided; using solution root (-s) as directory target."
                    None, Some solutionRoot

        let mutationCategories =
            match cli.Categories with
            | Some cats ->
                printfn $"Using categories from CLI argument: %s{cats}"
                parseCategoriesString cats
            | None -> config.Categories

        // Build merged ConfigDefaults with all resolved values
        let mergedConfig =
            {
                TestProject = Path.GetFullPath testProject
                SolutionRoot = Path.GetFullPath solutionRoot
                TimeoutSeconds = config.TimeoutSeconds
                File = fileOpt
                Directory = directoryOpt
                Categories = mutationCategories
                CustomMutations = config.CustomMutations
            }

        Result.Ok mergedConfig
    )


/// Check that all resolved paths exist on disk and have the correct extensions.
let validatePaths (testProject : string) (solutionRoot : string) (target : FileTarget) : Result<ParsedArgs, MultiError> =
    let errors =
        [
            if not (testProject.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)) then
                $"Test project must be an F# project file (.fsproj): {testProject}"
            if not (File.Exists testProject) then
                $"Test project not found: {testProject}"
            if not (Directory.Exists solutionRoot) then
                $"Solution root not found: {solutionRoot}"
            match target with
            | Files files ->
                for f in files do
                    if not (File.Exists f) then
                        $"File not found: {f}"
                    elif not (f.EndsWith(".fs", StringComparison.OrdinalIgnoreCase)) then
                        $"File must be an F# source file (.fs): {f}"
            | Directories dirs ->
                for d in dirs do
                    if not (Directory.Exists d) then
                        $"Directory not found: {d}"
        ]

    if List.isEmpty errors then
        Result.Ok {
            TestProject = Some testProject
            SolutionRoot = Some solutionRoot
            Target = Some target
            Categories = None
            ConfigPath = None
        }
    else
        Result.Error (ValidationError (String.Join("\n", errors)))
