module Sabota.Application.Args

open System
open System.IO // TODO danlup is for PathTooLongException
open Sabota.Model.KernelFunctions
open Sabota.Types.MultiError
open Sabota.Types.MutationTypes
open Sabota.Types.ArgsTypes
open Sabota.Types.AliasTypes
open Sabota.Types.IoTypes
open Sabota.Infrastructure.ConfigDto
open Sabota.Infrastructure.Console
open Sabota.Application.Config

exception SettingsValidationException of MultiError

let invalidPath (error : exn) =
    Result.Error (ValidationError $"Invalid path in config or command line: {error.Message}")

let getConfigurationDirectory io configPath=
    match io.Path.GetDirectoryName configPath with
    | None -> io.Directory.GetCurrentDirectory()
    | Some dir -> dir

let resolvePathRelativeToConfig (io: IOS) (configPath : FileSystemPath) (p: FileSystemPath) : string =
    // If the path contains a rooted path (e.g., "-d C:\path"), extract it
    let separators : char array = [|' '; '\t'|]
    let parts = p.Split(separators, StringSplitOptions.RemoveEmptyEntries)
    let rootedPart =
        parts
        |> Array.tryFind (fun (part : string) -> io.Path.IsPathRooted part)
    match rootedPart with
    | Some rooted -> io.Path.GetFullPath rooted
    | None ->
        if io.Path.IsPathRooted p then
            io.Path.GetFullPath p
        else
            let configDir = getConfigurationDirectory io configPath
            io.Path.GetFullPath (io.Path.Combine configDir p)

let resolvePaths (io: IOS) (configPath : FileSystemPath) (paths: string) : string =
    paths.Split(',')
    |> Array.map _.Trim()
    |> Array.map (resolvePathRelativeToConfig io configPath)
    |> String.concat ","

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

let getPath io configPath fromCommandLine path =
    if fromCommandLine then io.Path.GetFullPath path
    else resolvePaths io configPath path

let getFilesAndDirectories io configPath cli (config:ConfigDefaults) solutionRoot=
    
    match cli.Target with
    | Some (Files files) ->
        Some (files |> List.map io.Path.GetFullPath |> String.concat ","), None
    | Some (Directories directories) ->
        None, Some (directories |> List.map io.Path.GetFullPath |> String.concat ",")
    | None ->
        match config.File, config.Directory with
        | Some file, _ -> Some (getPath io configPath false file), None
        | _, Some directory -> None, Some (getPath io configPath false directory)
        | None, None ->
            stdPrint "Neither -f nor -d provided; using solution root (-s) as directory target."
            None, Some solutionRoot

let getCategories cli (config: ConfigDefaults)=
    match cli.Categories with
    | Some value ->
        stdPrint $"Using categories from CLI argument: %s{value}"
        CsvStringToCategoryList value
    | None -> config.Categories

    
let tryValidateSettings (io: IOS) (configPath : string) (cli : ParsedArgs) (config : ConfigDefaults) : Result<ConfigDefaults, MultiError> =
    try
        let testProject = defaultArg cli.TestProject config.TestProject
        if String.IsNullOrWhiteSpace testProject then
            raise (SettingsValidationException (MissingTestProject  "Missing required argument: -t (test project). Set it via CLI or in sabota.json."))
        let testProject = getPath io configPath cli.TestProject.IsSome testProject
        
        let solutionRoot = defaultArg cli.SolutionRoot config.SolutionRoot
        if String.IsNullOrWhiteSpace solutionRoot then
            raise (SettingsValidationException (MissingSolutionRoot "Missing required argument: -s (solution root). Set it via CLI or in sabota.json."))
        let solutionRoot = getPath io configPath cli.SolutionRoot.IsSome solutionRoot

        let fileOpt, directoryOpt = getFilesAndDirectories io configPath cli config solutionRoot

        let categories = getCategories cli config

        Result.Ok {
            TestProject = testProject
            SolutionRoot = solutionRoot
            TimeoutSeconds = config.TimeoutSeconds
            Parallelization = config.Parallelization
            Cores = config.Cores
            File = fileOpt
            Directory = directoryOpt
            Categories = categories
            CustomMutations = config.CustomMutations
        }
    with
    | SettingsValidationException error -> Result.Error error
    | :? ArgumentException as error -> invalidPath error
    | :? NotSupportedException as error -> invalidPath error
    | :? PathTooLongException as error -> invalidPath error

let private cliResult lineArgs : Result<ParsedArgs, MultiError> =
    match parseArgs lineArgs with
    | Ok args -> Result.Ok args
    | Error msg -> Result.Error (ParseError msg)
    | Init _ -> Result.Error (ParseError "Unexpected 'init' argument in loadSettings")
    | Help -> Result.Error (ParseError "Unexpected 'help' argument in loadSettings")
    | Version -> Result.Error (ParseError "Unexpected '--version' argument in loadSettings")

let loadSettings (io: IOS) : Result<ConfigDefaults, MultiError> =
    migrateOldConfig io |> ignore

    result {
        let! cli = cliResult (Environment.GetCommandLineArgs())

        let configPath = defaultArg cli.ConfigPath (defaultConfigPath io)
        let config = loadConfig io configPath

        return! tryValidateSettings io configPath cli config
    }

let private checkPaths io (testProject : string) solutionRoot target =
    [
        if not (testProject.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)) then
            $"Test project must be an F# project file (.fsproj): {testProject}"
        if not (io.File.Exists testProject) then
            $"Test project not found: {testProject}"
        if not (io.Directory.Exists solutionRoot) then
            $"Solution root not found: {solutionRoot}"
        match target with
        | Files files ->
            for f in files do
                if not (io.File.Exists f) then
                    $"File not found: {f}"
                elif not (f.EndsWith(".fs", StringComparison.OrdinalIgnoreCase)) then
                    $"File must be an F# source file (.fs): {f}"
        | Directories dirs ->
            for d in dirs do
                if not (io.Directory.Exists d) then
                    $"Directory not found: {d}"
    ]

/// Check that all resolved paths exist on disk and have the correct extensions.
let validatePaths (io: IOS) (testProject : string) (solutionRoot : string) (target : FileTarget) : Result<ParsedArgs, MultiError> =
    let errors = checkPaths io testProject solutionRoot target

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

let printVersion() =
    let version =
        System.Reflection.Assembly.GetExecutingAssembly().GetName().Version
        |> Option.ofObj
        |> function
            | Some v -> $"%d{v.Major}.%d{v.Minor}.%d{v.Build}"
            | None -> "0.0.0"

    stdPrint $"Sabota %s{version}"

let printUsage() =
    stdPrint "Usage: Sabota [command] [options]"
    stdPrint ""
    stdPrint "Commands:"
    stdPrint "  init          Create a sabota.json config file in the current directory (if not present)."
    stdPrint "  help          Show this help message."
    stdPrint "  --help        Show this help message."
    stdPrint "  --version     Show version information."
    stdPrint ""
    stdPrint "Options:"
    stdPrint "  -t <project>  Path to the unit test project (.fsproj)."
    stdPrint "  -s <root>     Path to the solution root directory."
    stdPrint "  -f <files>    Comma-separated list of F# source files to mutate."
    stdPrint "  -d <dirs>     Comma-separated list of directories to scan for files."
    stdPrint "  -c <cats>     Comma-separated mutation categories to enable."
    stdPrint "  -config <p>   Path to a custom config file (default: sabota.json in current directory)."
    stdPrint ""
    stdPrint "Configuration:"
    stdPrint "  Settings can be stored in sabota.json. CLI arguments always take precedence."
    stdPrint "  Use 'sabota init' to create a config file with all categories enabled."
    stdPrint ""
    stdPrint "Target:"
    stdPrint "  If neither -f nor -d is provided, the solution root (-s) is used as the directory target."

let printError err =
    match err with
    | ParseError msg
    | ValidationError msg
    | GenericError msg 
    | ProcessCleanupFailed msg ->
        estdPrint $"Error: %s{msg}"
    | MissingTestProject msg
    | MissingSolutionRoot msg ->
        estdPrint $"Error: %s{msg}"
        printUsage()
