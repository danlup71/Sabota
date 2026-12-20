module Sabota.Files

open System
open System.Diagnostics
open System.IO
open System.Xml.Linq
open Sabota.ArgsTypes
open Sabota.CompilerDiagnostics
open Sabota.CompilerDiagnosticsTypes
open Sabota.MutationCandidates
open Sabota.MutatorTypes
open Sabota.MutationTypes
open Sabota.Performance
open Sabota.FilesTypes
open Sabota.Console
open Sabota.KernelFunctions
open Sabota.PerformanceTypes
open Sabota.Types.AliasTypes
open Sabota.Types.IO
open Sabota.WorkspaceTypes

let outputBuildError = false

/// Copy all files from a source directory to a target directory, overwriting existing files.
let copyFilesWithIO (io: IO) (sourceDir: string) (targetDir: string) : unit =
    io.Directory.GetFiles sourceDir "*" SearchOption.TopDirectoryOnly
    |> Array.iter (fun file ->
        let fileName = io.Path.GetFileName file
        let targetFile = io.Path.Combine targetDir fileName
        io.File.Copy file targetFile true
    )

let copyFiles (sourceDir: string) (targetDir: string) : unit =
    copyFilesWithIO system sourceDir targetDir

/// Recursively copy a directory tree, skipping build artifacts, IDE metadata, and other excluded directories.
let rec copyDirectoryRecursiveWithIO (io: IO) (sourceDir: string) (targetDir: string) : unit =
    io.Directory.Create targetDir

    // Copy all files from source directory to target
    copyFilesWithIO io sourceDir targetDir

    // Recursively copy subdirectories, excluding build artifacts and IDE folders
    let excludedDirs = Set.ofList ["bin"; "obj"; ".git"; ".vs"; "sabota"; "CoverageResults"; "docs"; "legacy"; "debug"; "release"]
    io.Directory.GetDirectories sourceDir
    |> Array.filter (fun dir ->
        let dirName = io.Path.GetFileName dir
        not (excludedDirs.Contains dirName || dirName.StartsWith('.'))
    )
    |> Array.iter (fun dir ->
        let dirName = io.Path.GetFileName dir
        let targetSubDir = io.Path.Combine targetDir dirName
        copyDirectoryRecursiveWithIO io dir targetSubDir
    )

let copyDirectoryRecursive (sourceDir: string) (targetDir: string) : unit =
    copyDirectoryRecursiveWithIO system sourceDir targetDir

/// Copy a single file to the work folder, preserving its directory structure relative to a base directory.
/// If the file is outside the base directory, it is copied using its full path structure.
let copyFileToWorkFolderWithIO (io: IO) (originalFile: string) (baseDir: string) (workDir: string) : string =
    let relativePath = io.Path.GetRelativePath baseDir originalFile
    let workFile = io.Path.Combine workDir relativePath

    // Ensure the target directory exists
    let workFileDir =
        match io.Path.GetDirectoryName workFile with
        | None -> io.Directory.GetCurrentDirectory()
        | Some dir -> dir
    if not (io.Directory.Exists workFileDir) then
        io.Directory.Create workFileDir

    // Copy the file
    io.File.Copy originalFile workFile true
    workFile

let copyFileToWorkFolder (originalFile: string) (baseDir: string) (workDir: string) : string =
    copyFileToWorkFolderWithIO system originalFile baseDir workDir

let mapFileToWorkFolderWithIO (io: IO) (originalFile: string) (sourceDir: string) (workDir: string) : string =
    let relativePath = io.Path.GetRelativePath sourceDir originalFile
    io.Path.Combine workDir relativePath

let mapFileToWorkFolder (originalFile: string) (sourceDir: string) (workDir: string) : string =
    mapFileToWorkFolderWithIO system originalFile sourceDir workDir

/// Write generated text to the work folder, preserving the file's relative path.
let writeTextToWorkFolderWithIO (io: IO) (originalFile: string) (sourceDir: string) (workDir: string) (content: string) : string =
    let workFile = mapFileToWorkFolderWithIO io originalFile sourceDir workDir
    match io.Path.GetDirectoryName workFile with
    | Some workFileDirectory when not (String.IsNullOrEmpty workFileDirectory) ->
        io.Directory.Create workFileDirectory
    | _ -> ()
    io.File.WriteAllText workFile content
    workFile

let writeTextToWorkFolder (originalFile: string) (sourceDir: string) (workDir: string) (content: string) : string =
    writeTextToWorkFolderWithIO system originalFile sourceDir workDir content

/// Generate and write each built-in mutation batch file to the work folder.
let writeBuiltInMutationBatchToWorkFolderWithIO (io: IO) (batchFiles: SourceFileWithMutationCandidates list) (sourceDir: string) (workDir: string) (contentForBatchFile:
        SourceFileWithMutationCandidates -> string) collector : unit =
    let instrumentSw = instrumentStartTracking()
    
    batchFiles
    |> List.iter (fun batchFile ->
        let content = contentForBatchFile batchFile
        writeTextToWorkFolderWithIO io batchFile.File sourceDir workDir content |> ignore)
    
    instrumentStopAndRecord collector "instrument mutation batch" instrumentSw |> ignore

let writeBuiltInMutationBatchToWorkFolder (batchFiles: SourceFileWithMutationCandidates list) (sourceDir: string) (workDir: string) (contentForBatchFile:
        SourceFileWithMutationCandidates -> string) collector : unit =
    writeBuiltInMutationBatchToWorkFolderWithIO system batchFiles sourceDir workDir contentForBatchFile collector

/// Check if a file path contains an excluded build directory name (debug, release, bin, obj).
let isExcludedFile (file: string) : bool =
    let excludedBuildDirs = Set.ofList ["debug"; "release"; "bin"; "obj"]
    let parts = file.Split([|'\\'; '/'|], StringSplitOptions.RemoveEmptyEntries)
    parts |> Array.exists (fun part -> excludedBuildDirs.Contains(part.ToLower()))

/// Derive a FileTarget from ConfigDefaults, parsing comma-separated file or directory paths.
/// Defaults to the solution root directory if neither file nor directory is specified.
let deriveFileTarget (config: ConfigDefaults) : FileTarget =
    match config.File, config.Directory with
    | Some files, _ ->
        let file_list = files.Split(',') |> Array.map _.Trim() |> Array.toList
        Files file_list
    | _, Some dirs ->
        let dir_list = dirs.Split(',') |> Array.map _.Trim() |> Array.toList
        Directories dir_list
    | _, _ ->
        Directories [config.SolutionRoot]

/// Discover all .fs files from a FileTarget, excluding build artifact directories.
/// For File targets, returns the files as-is.
/// For Directory targets, recursively scans for *.fs files, filtering out excluded directories.
let discoverFilesWithIO (io: IO) (target: FileTarget) : string list =
    match target with
    | Files fs -> fs
    | Directories dirs ->
        dirs
        |> List.collect (fun d ->
            io.Directory.GetFiles d "*.fs" SearchOption.AllDirectories
            |> Array.filter (fun f -> not (isExcludedFile f))
            |> Array.toList
        )

let discoverFiles (target: FileTarget) : string list = discoverFilesWithIO system target

let discoverFilesWithInstrumentationWithIO (io: IO) target collector : string list =
    let timer = instrumentStartTracking()
    let files = discoverFilesWithIO io target |> List.sort
    instrumentStopAndRecord collector "file discovery" timer |> ignore
    files

let discoverFilesWithInstrumentation target collector : string list =
    discoverFilesWithInstrumentationWithIO system target collector


/// Discover the source files selected by an init command's explicit paths.
/// When no file or directory target is specified, the solution root is used; with no paths, no files are returned.
let discoverInitFilesWithIO (io: IO) (args: ParsedArgs) : string list =
    let target =
        match args.Target with
        | Some (Files files) -> Files (List.map io.Path.GetFullPath files)
        | Some (Directories dirs) -> Directories (List.map io.Path.GetFullPath dirs)
        | None ->
            match args.SolutionRoot with
            | Some solutionRoot -> Directories [io.Path.GetFullPath solutionRoot]
            | None -> Files []

    discoverFilesWithIO io target

let discoverInitFiles (args: ParsedArgs) : string list = discoverInitFilesWithIO system args

/// Clean up the work folder after all files are processed
let deleteWorkFolderWithIO (io: IO) (workFolder: string) : unit =
    if io.Directory.Exists workFolder then
        io.Directory.Delete workFolder true
        printMessage ConsoleColor.Cyan $"Work folder deleted: {workFolder}"

let deleteWorkFolder (workFolder: string) : unit = deleteWorkFolderWithIO system workFolder

/// Restore the original file in the work folder for the next mutation
let restoreFileWithIO (io: IO) (originalFile: string) (workFile: string) : unit =
    if io.File.Exists originalFile && io.File.Exists workFile then
        io.File.Copy originalFile workFile true

let restoreFile (originalFile: string) (workFile: string) : unit = restoreFileWithIO system originalFile workFile

/// Copy a subdirectory (e.g., obj/ or bin/) from source to target, overwriting existing files.
let rec copyArtifactDirectoryWithIO (io: IO) (source: string) (target: string) : unit =
    if not (io.Directory.Exists source) then
        ()
    else
        io.Directory.Create target
        copyFilesWithIO io source target
        io.Directory.GetDirectories source
        |> Array.iter (fun dir ->
            let dirName = io.Path.GetFileName dir
            copyArtifactDirectoryWithIO io dir (io.Path.Combine target dirName)
        )

let copyArtifactDirectory (source: string) (target: string) : unit =
    copyArtifactDirectoryWithIO system source target

/// Cache build artifacts (obj/ and bin/) from a project directory to a cache location.
let cacheBuildArtifactsWithIO (io: IO) (projectDir: string) (cacheDir: string) : unit =
    io.Directory.Create cacheDir
    ["obj"; "bin"]
    |> List.iter (fun subDir ->
        let sourcePath = io.Path.Combine projectDir subDir
        let targetPath = io.Path.Combine cacheDir subDir
        if io.Directory.Exists sourcePath then
            copyArtifactDirectoryWithIO io sourcePath targetPath
            printColor ConsoleColor.Cyan $"Cached {subDir}/ artifacts from {projectDir}"
    )

let cacheBuildArtifacts (projectDir: string) (cacheDir: string) : unit =
    cacheBuildArtifactsWithIO system projectDir cacheDir

/// Restore build artifacts (obj/ and bin/) from a cache location back to a project directory.
let restoreBuildArtifactsWithIO (io: IO) (cacheDir: string) (projectDir: string) : unit =
    if not (io.Directory.Exists cacheDir) then
        ()
    ["obj"; "bin"]
    |> List.iter (fun subDir ->
        let cachePath = io.Path.Combine cacheDir subDir
        let targetPath = io.Path.Combine projectDir subDir
        if io.Directory.Exists cachePath then
            // Delete the current artifacts first to ensure a clean restore
            if io.Directory.Exists targetPath then
                io.Directory.Delete targetPath true
            copyArtifactDirectoryWithIO io cachePath targetPath
    )

let restoreBuildArtifacts (cacheDir: string) (projectDir: string) : unit =
    restoreBuildArtifactsWithIO system cacheDir projectDir

/// Extract the inner expression from a "not (X)" text
let stripNot (text: string) : string =
    let trimmed = text.Trim()
    if trimmed.StartsWith("not (") && trimmed.EndsWith(")") then
        trimmed.Substring(5, trimmed.Length - 6)
    else
        trimmed

let applyMutationWithIO (io: IO) (mutation: Mutation) : unit =
    let filePath = mutation.File
    let r = mutation.Range
    let mutable replacement = mutation.Replacement


    if not (io.File.Exists filePath) then
        invalidArg (nameof filePath) $"Source file not found: {filePath}"

    let text = io.File.ReadAllText filePath
    let lines = text.Split('\n')

    // FSharp.Compiler.Text range: lines are 1-based, columns are 0-based,
    // and the end column is exclusive.
    let startLine = r.StartLine - 1
    let startCol = r.StartColumn
    let endLine = r.EndLine - 1
    let endCol = r.EndColumn

    if startLine < 0 || startLine >= lines.Length || endLine < 0 || endLine >= lines.Length then
        invalidArg (nameof r) "Range is out of file bounds."

    let sb = System.Text.StringBuilder()

    // lines before the range
    for i in 0 .. startLine - 1 do
        sb.Append(lines[i]).Append('\n') |> ignore

    // start line: keep text before startCol, then append replacement
    if startLine = endLine then
        // single-line replacement
        let line = lines[startLine]
        // Extract the text covered by the range
        let rangeLen = min (endCol - startCol) (line.Length - startCol)
        let rangeText =
            if startCol < line.Length && rangeLen > 0 then
                line.Substring(startCol, rangeLen)
            else
                ""

        // The F# compiler range may include surrounding whitespace.
        // Find the actual non-whitespace content within the range and replace only that.
        let trimmedStart = rangeText.Length - rangeText.TrimStart().Length // chars trimmed from start
        let trimmedEnd = rangeText.Length - rangeText.TrimEnd().Length     // chars trimmed from end
        let innerText = rangeText.Trim()

        let leadingWhitespace =
            if trimmedStart > 0 then rangeText.Substring(0, trimmedStart)
            else ""
        let trailingWhitespace =
            if trimmedEnd > 0 then rangeText.Substring(rangeText.Length - trimmedEnd, trimmedEnd)
            else ""

        // For ReturnListValueToEmpty, the F# compiler range may include a leading character
        // before the '[' (e.g., in "returnCollection[0]", the range may start at 'n' instead of '[').
        // Find the actual '[' within the innerText and adjust the leading text accordingly.
        let leadingExtra, actualInner =
            if mutation.Kind = BuiltIn BuiltInMutation.ReturnListValueToEmpty && innerText <> "" then
                let bracketIndex = innerText.IndexOf('[')
                if bracketIndex > 0 then
                    let extra = innerText.Substring(0, bracketIndex)
                    let actual = innerText.Substring(bracketIndex)
                    (extra, actual)
                else
                    ("", innerText)
            else
                ("", innerText)

        // For ControlFlow mutations, construct the replacement from the actual source text
        if actualInner <> "" then
            match mutation.Kind with
            | BuiltIn BuiltInMutation.ConditionToNotCondition ->
                replacement <- $"not ({actualInner})"
            | BuiltIn BuiltInMutation.NotConditionToCondition ->
                replacement <- stripNot actualInner
            | _ -> ()

        // Keep text before the range, then leading whitespace, leading extra, replacement, trailing whitespace, then after
        let before = if startCol > 0 then line.Substring(0, startCol) else ""
        let after = if endCol < line.Length then line.Substring(endCol) else ""

        if actualInner <> "" then
            sb.Append(before).Append(leadingWhitespace).Append(leadingExtra).Append(replacement).Append(trailingWhitespace).Append(after).Append('\n') |> ignore
        else
            // Range is all whitespace, just keep it as-is
            sb.Append(line).Append('\n') |> ignore
    else
        // multi-line replacement
        let startLineText = lines[startLine]
        let before = if startCol > 0 then startLineText.Substring(0, startCol) else ""
        
        // For ReturnListValueToEmpty, preserve leading characters before '[' in multi-line case too
        let multiLineLeadingExtra =
            if mutation.Kind = BuiltIn BuiltInMutation.ReturnListValueToEmpty then
                let rangeText =
                    let rangeLen = min (endCol - startCol) (startLineText.Length - startCol)
                    if startCol < startLineText.Length && rangeLen > 0 then
                        startLineText.Substring(startCol, rangeLen)
                    else
                        ""
                let trimmed = rangeText.TrimStart()
                let leadingLen = rangeText.Length - trimmed.Length
                let bracketIndex = trimmed.IndexOf('[')
                if bracketIndex > 0 then
                    rangeText.Substring(0, leadingLen + bracketIndex)
                elif leadingLen > 0 then
                    rangeText.Substring(0, leadingLen)
                else
                    ""
            else
                ""
        
        sb.Append(before).Append(multiLineLeadingExtra).Append(replacement).Append('\n') |> ignore

    // lines after the range
    for i in endLine + 1 .. lines.Length - 1 do
        sb.Append(lines[i]).Append('\n') |> ignore

    // Remove trailing newline if original didn't have one
    let result = sb.ToString()
    let finalText =
        if text.EndsWith('\n') && result.EndsWith('\n') then
            result
        elif not (text.EndsWith('\n')) && result.EndsWith('\n') then
            result.Substring(0, result.Length - 1)
        else
            result

    // stdPrint $"\n{finalText}\n"
    io.File.WriteAllText filePath finalText

let applyMutation (mutation: Mutation) : unit = applyMutationWithIO system mutation


let runProcessWithTimeout (timeoutSeconds: int) (startInfo: ProcessStartInfo) : ProcessExecutionOutcome =
    if timeoutSeconds <= 0 then
        invalidArg (nameof timeoutSeconds) "Timeout must be a positive number of seconds"

    startInfo.UseShellExecute <- false
    startInfo.RedirectStandardOutput <- true
    startInfo.RedirectStandardError <- true

    use proc = Process.Start(startInfo)
    let outputTask = proc.StandardOutput.ReadToEndAsync()
    let errorTask = proc.StandardError.ReadToEndAsync()
    let timeoutMilliseconds = int (min (int64 Int32.MaxValue) (int64 timeoutSeconds * 1000L))
    let exited = proc.WaitForExit(timeoutMilliseconds)

    if not exited then
        try
            proc.Kill(true)
        with
        | :? InvalidOperationException -> ()
        proc.WaitForExit()

    let output = outputTask.GetAwaiter().GetResult()
    let error = errorTask.GetAwaiter().GetResult()

    if exited then
        ProcessExited(proc.ExitCode, output, error)
    else
        ProcessTimedOut(output, error)

let parseCompilerDiagnostics (output: string) : CompilerDiagnostic list =
    parseCompilerDiagnostics output

let classifyTestProcessOutcome (processOutcome: ProcessExecutionOutcome) : RunnerOutcome =
    match processOutcome with
    | ProcessTimedOut _ -> OutcomeTestsTimedOut
    | ProcessExited(0, _, _) -> OutcomeTestsPassed
    | ProcessExited(_, output, _) when output.Contains("Build FAILED") || output.Contains("error") -> RunnerOutcome.
                                                                                                          OutcomeBuildFailed
    | ProcessExited _ -> OutcomeTestsFailed

let classifyNoBuildTestProcessOutcome (processOutcome: ProcessExecutionOutcome) : RunnerOutcome =
    match processOutcome with
    | ProcessTimedOut _ -> OutcomeTestsTimedOut
    | ProcessExited(0, _, _) -> OutcomeTestsPassed
    | ProcessExited _ -> OutcomeTestsFailed

let classifyBuildProcessOutcome (processOutcome: ProcessExecutionOutcome) : RunnerOutcome option =
    match processOutcome with
    | ProcessTimedOut _ -> Some OutcomeBuildTimedOut
    | ProcessExited(0, _, _) -> None
    | ProcessExited _ -> Some RunnerOutcome.OutcomeBuildFailed

let runBuildWithTimeout (timeoutSeconds: int) (startInfo: ProcessStartInfo) : RunnerOutcome option =
    runProcessWithTimeout timeoutSeconds startInfo
    |> classifyBuildProcessOutcome

let runProcessWithMutationIndex (timeoutSeconds: int) (selectorEnvironmentVariable: string) (runtimeIndex: ActivationId) (startInfo: ProcessStartInfo) : ProcessExecutionOutcome =
    if runtimeIndex <= 0 then
        invalidArg (nameof runtimeIndex) "Mutation runtime index must be a positive number"

    if String.IsNullOrWhiteSpace selectorEnvironmentVariable then
        invalidArg (nameof selectorEnvironmentVariable) "Mutation selector environment-variable name must not be empty"

    startInfo.Environment[selectorEnvironmentVariable] <- string runtimeIndex
    runProcessWithTimeout timeoutSeconds startInfo

/// Build the test project containing rewritten mutation source and retain output needed to diagnose failed candidates.
let buildMutationBatchWithIO (io: IO) (filePath: string) (workingDirectory: string) (timeoutSeconds: int) (collector: TimingCollector) :
    RunnerBatchResult =
    if not (io.File.Exists filePath) then
        invalidArg (nameof filePath) $"File not found: {filePath}"

    writeBuilding ConsoleColor.Cyan $"Building rewritten mutation test project: {filePath} {timestamp ()}"
    let startInfo = ProcessStartInfo()
    startInfo.FileName <- "dotnet"
    startInfo.Arguments <- $"build \"{filePath}\""
    startInfo.WorkingDirectory <- workingDirectory

    let buildSw = Stopwatch.StartNew()
    let processOutcome = runProcessWithTimeout timeoutSeconds startInfo
    buildSw.Stop()
    record collector "build" buildSw.Elapsed

    let failure, output, error =
        match processOutcome with
        | ProcessExited(0, output, error) ->
            writeBuilding ConsoleColor.DarkGreen $"  -> Rewritten mutation build succeeded {timestamp ()}"
            None, output, error
        | ProcessTimedOut(output, error) ->
            writeBuilding ConsoleColor.Yellow $"  -> Rewritten mutation build timed out {timestamp ()}"
            if not (String.IsNullOrWhiteSpace output) then stdPrint $"%s{output}"
            if not (String.IsNullOrWhiteSpace error) then stdPrint $"%s{error}"
            Some OutcomeBuildTimedOut, output, error
        | ProcessExited(_, output, error) ->
            writeBuilding ConsoleColor.Red $"  -> Rewritten mutation build failed {timestamp ()}"
            Some RunnerOutcome.OutcomeBuildFailed, output, error

    { Failure = failure
      StandardOutput = output
      StandardError = error
      Diagnostics = parseCompilerDiagnostics (output + Environment.NewLine + error) }

let buildMutationBatch (filePath: string) (workingDirectory: string) (timeoutSeconds: int) (collector: TimingCollector) :
    RunnerBatchResult = buildMutationBatchWithIO system filePath workingDirectory timeoutSeconds collector

let private testRunnerFromGlobalJsonWithIO (io: IO) (workingDirectory: string) : TestRunner option =
    let globalJsonPath = io.Path.Combine workingDirectory "global.json"

    if not (io.File.Exists globalJsonPath) then
        Some VSTest
    else
        try
            use document = System.Text.Json.JsonDocument.Parse(io.File.ReadAllText globalJsonPath)
            let root = document.RootElement
            let mutable testConfiguration = Unchecked.defaultof<System.Text.Json.JsonElement>
            let mutable runnerElement = Unchecked.defaultof<System.Text.Json.JsonElement>

            if not (root.TryGetProperty("test", &testConfiguration))
               || not (testConfiguration.TryGetProperty("runner", &runnerElement)) then
                Some VSTest
            else
                match runnerElement.GetString() with
                | "VSTest" -> Some VSTest
                | "Microsoft.Testing.Platform" -> Some MicrosoftTestingPlatform
                | _ -> None
        with _ ->
            None

let private tryGetDotnetSdkVersion (runProcess: int -> ProcessStartInfo -> ProcessExecutionOutcome) (workingDirectory: string) (timeoutSeconds: int) :
    Version option =
    try
        let startInfo = ProcessStartInfo()
        startInfo.FileName <- "dotnet"
        startInfo.Arguments <- "--version"
        startInfo.WorkingDirectory <- workingDirectory

        match runProcess timeoutSeconds startInfo with
        | ProcessExited(0, output, _) ->
            let versionText = output.Trim()
            if versionText.Contains("-", StringComparison.Ordinal) then
                None
            else
                match Version.TryParse versionText with
                | true, version -> Some version
                | _ -> None
        | _ -> None
    with _ ->
        None

let private tryGetResolvedPackageVersionWithIO (io: IO) (filePath: string) (packageName: string) : Version option =
    try
        match io.Path.GetDirectoryName filePath with
        | None -> None
        | Some projectDirectory when String.IsNullOrWhiteSpace projectDirectory -> None
        | Some projectDirectory ->
            let assetsPath = io.Path.Combine (io.Path.Combine projectDirectory "obj") "project.assets.json"
            if not (io.File.Exists assetsPath) then
                None
            else
                use document = System.Text.Json.JsonDocument.Parse(io.File.ReadAllText assetsPath)
                let mutable libraries = Unchecked.defaultof<System.Text.Json.JsonElement>

                if not (document.RootElement.TryGetProperty("libraries", &libraries)) then
                    None
                else
                    libraries.EnumerateObject()
                    |> Seq.tryPick (fun library ->
                        let separatorIndex = library.Name.LastIndexOf('/')
                        if separatorIndex < 0
                           || not (String.Equals(library.Name.Substring(0, separatorIndex), packageName, StringComparison.OrdinalIgnoreCase)) then
                            None
                        else
                            let versionText = library.Name.Substring(separatorIndex + 1)
                            if versionText.Contains("-", StringComparison.Ordinal) then
                                None
                            else
                                match Version.TryParse versionText with
                                | true, version -> Some version
                                | _ -> None)
    with _ ->
        None

let private packageVersionIsAtLeast (version: Version) (minimumVersion: int * int * int) : bool =
    let minimumMajor, minimumMinor, minimumBuild = minimumVersion
    (version.Major, version.Minor, version.Build) >= (minimumMajor, minimumMinor, minimumBuild)

let private supportsXunitVSTestFailFastWithIO (io: IO) (filePath: string) : bool =
    tryGetResolvedPackageVersionWithIO io filePath "xunit.runner.visualstudio"
    |> Option.exists (fun version -> packageVersionIsAtLeast version (2, 5, 1))

let private supportsMtpMaximumFailedTestsWithIO (io: IO) (filePath: string) : bool =
    tryGetResolvedPackageVersionWithIO io filePath "Microsoft.Testing.Platform"
    |> Option.exists (fun version -> packageVersionIsAtLeast version (2, 4, 0))

let private parseTestRunnerOverride (value: string) : TestRunner option =
    match value.Trim() with
    | value when String.Equals(value, "VSTest", StringComparison.OrdinalIgnoreCase) -> Some VSTest
    | value when String.Equals(value, "Microsoft.Testing.Platform", StringComparison.OrdinalIgnoreCase) -> Some MicrosoftTestingPlatform
    | _ -> None

/// Select fail-fast arguments from the configured runner, resolved SDK, and test adapter.
let resolveTestExecutionConfigurationWithIO
    (io: IO)
    (runProcess: int -> ProcessStartInfo -> ProcessExecutionOutcome)
    (getEnvironmentVariable: string -> string option)
    (filePath: string)
    (workingDirectory: string)
    (timeoutSeconds: int)
    : TestExecutionConfiguration option =
    if not (io.File.Exists filePath) then
        invalidArg (nameof filePath) $"File not found: {filePath}"

    let sdkVersion = lazy (tryGetDotnetSdkVersion runProcess workingDirectory timeoutSeconds)
    let runnerOverride = getEnvironmentVariable "DOTNET_TEST_RUNNER" |> Option.filter (String.IsNullOrWhiteSpace >> not)

    let selectedRunner =
        match runnerOverride with
        | Some value ->
            match sdkVersion.Value with
            | Some version when version.Major >= 11 ->
                parseTestRunnerOverride value
                |> Option.orElseWith (fun () -> testRunnerFromGlobalJsonWithIO io workingDirectory)
            | Some _ -> testRunnerFromGlobalJsonWithIO io workingDirectory
            | None -> None
        | None -> testRunnerFromGlobalJsonWithIO io workingDirectory

    match selectedRunner with
    | Some VSTest when supportsXunitVSTestFailFastWithIO io filePath ->
        Some
            { DotnetTestArguments = []
              TestRunnerArguments = [ "xUnit.StopOnFail=true" ] }
    | Some MicrosoftTestingPlatform when supportsMtpMaximumFailedTestsWithIO io filePath ->
        match sdkVersion.Value with
        | Some version when version.Major >= 11 ->
            Some
                { DotnetTestArguments = [ "--maximum-failed-tests"; "1" ]
                  TestRunnerArguments = [] }
        | _ -> None
    | _ -> None

let resolveTestExecutionConfigurationWith
    (runProcess: int -> ProcessStartInfo -> ProcessExecutionOutcome)
    (getEnvironmentVariable: string -> string option)
    (filePath: string)
    (workingDirectory: string)
    (timeoutSeconds: int)
    : TestExecutionConfiguration option =
    resolveTestExecutionConfigurationWithIO system runProcess getEnvironmentVariable filePath workingDirectory timeoutSeconds

let resolveTestExecutionConfiguration (filePath: string) (workingDirectory: string) (timeoutSeconds: int) :
    TestExecutionConfiguration option =
    resolveTestExecutionConfigurationWithIO system runProcessWithTimeout (fun name -> Environment.GetEnvironmentVariable(name) |> Option.ofObj) filePath workingDirectory timeoutSeconds

/// Run one selected candidate against the already-built project containing rewritten mutation source.
let testMutationWithoutBuildWithIO (io: IO) (executionConfiguration: TestExecutionConfiguration option) (runProcess: int -> string -> ActivationId -> ProcessStartInfo -> ProcessExecutionOutcome) (filePath: string) (workingDirectory: string) (timeoutSeconds: int) (selectorEnvironmentVariable: string) (runtimeIndex: ActivationId) (collector: TimingCollector) :
    RunnerOutcome =
    if not (io.File.Exists filePath) then
        invalidArg (nameof filePath) $"File not found: {filePath}"

    let startInfo = ProcessStartInfo()
    startInfo.FileName <- "dotnet"
    let dotnetTestArguments, testRunnerArguments =
        executionConfiguration
        |> Option.map (fun configuration -> configuration.DotnetTestArguments, configuration.TestRunnerArguments)
        |> Option.defaultValue ([], [])
    let argumentParts =
        [ $"test \"{filePath}\""; "--no-build"; "--no-restore" ]
        @ dotnetTestArguments
        @ (if List.isEmpty testRunnerArguments then [] else "--" :: testRunnerArguments)
    startInfo.Arguments <- String.concat " " argumentParts
    startInfo.WorkingDirectory <- workingDirectory

    let testSw = Stopwatch.StartNew()
    let processOutcome = runProcess timeoutSeconds selectorEnvironmentVariable runtimeIndex startInfo
    testSw.Stop()
    record collector "test" testSw.Elapsed

    classifyNoBuildTestProcessOutcome processOutcome

let testMutationWithoutBuildWith (executionConfiguration: TestExecutionConfiguration option) (runProcess: int -> string -> ActivationId -> ProcessStartInfo -> ProcessExecutionOutcome) (filePath: string) (workingDirectory: string) (timeoutSeconds: int) (selectorEnvironmentVariable: string) (runtimeIndex: ActivationId) (collector: TimingCollector) :
    RunnerOutcome =
    testMutationWithoutBuildWithIO system executionConfiguration runProcess filePath workingDirectory timeoutSeconds selectorEnvironmentVariable runtimeIndex collector

let testMutationWithoutBuild (executionConfiguration: TestExecutionConfiguration option) (filePath: string) (workingDirectory: string) (timeoutSeconds: int) (selectorEnvironmentVariable: string) (runtimeIndex: ActivationId) (collector: TimingCollector) :
    RunnerOutcome =
    testMutationWithoutBuildWith executionConfiguration runProcessWithMutationIndex filePath workingDirectory timeoutSeconds selectorEnvironmentVariable runtimeIndex collector

/// Build the test project only once after copying the working tree.
/// This allows using --no-restore during mutation iterations for better performance
let buildWithIO (io: IO) (filePath: string) : unit =
    writeBuilding ConsoleColor.Cyan $"Building test project: {filePath} {timestamp ()}"
    if not (io.File.Exists filePath) then
        invalidArg (nameof filePath) $"File not found: {filePath}"

    let startInfo = ProcessStartInfo()
    startInfo.FileName <- "dotnet"
    startInfo.Arguments <- $"build {filePath}"
    startInfo.UseShellExecute <- false
    startInfo.RedirectStandardOutput <- true
    startInfo.RedirectStandardError <- true

    use proc = Process.Start(startInfo)
    proc.WaitForExit()

    let output = proc.StandardOutput.ReadToEnd()
    let error = proc.StandardError.ReadToEnd()

    match proc.ExitCode with
    | 0 ->
        writeBuilding ConsoleColor.DarkGreen $"  -> Build succeeded {timestamp ()}"
    | _ ->
        writeBuilding ConsoleColor.Red $"  -> Build failed {timestamp ()}"
        if outputBuildError then
            stdPrint $"{output}"
            stdPrint $"{error}"
        invalidArg (nameof filePath) "Initial build of test project failed"

let build (filePath: string) : unit = buildWithIO system filePath

let testWithIO (io: IO) (filePath: string) (solutionRoot: string) (timeoutSeconds: int) (splitMode: bool) (collector: TimingCollector option) :
    RunnerOutcome =
    if not (io.File.Exists filePath) then
        invalidArg (nameof filePath) $"File not found: {filePath}"

    if splitMode && collector.IsSome then
        let col = Option.defaultValue (instrumentCreateTimeCollector ()) collector
        // Split mode: run build and test separately
        let buildSw = Stopwatch.StartNew()
        let startInfo = ProcessStartInfo()
        startInfo.FileName <- "dotnet"
        startInfo.Arguments <- $"build {filePath} --no-restore"
        startInfo.WorkingDirectory <- solutionRoot
        let buildOutcome = runBuildWithTimeout timeoutSeconds startInfo
        buildSw.Stop()
        record col "build" buildSw.Elapsed

        match buildOutcome with
        | Some buildOutcome -> buildOutcome
        | None ->
            let testSw = Stopwatch.StartNew()
            let startInfo = ProcessStartInfo()
            startInfo.FileName <- "dotnet"
            startInfo.Arguments <- $"test {filePath} --no-build --no-restore"
            startInfo.WorkingDirectory <- solutionRoot
            let outcome = runProcessWithTimeout timeoutSeconds startInfo
            testSw.Stop()
            record col "test" testSw.Elapsed
            classifyNoBuildTestProcessOutcome outcome

    else
        // Default mode: single test command
        let sw = Stopwatch.StartNew()
        let startInfo = ProcessStartInfo()
        startInfo.FileName <- "dotnet"
        startInfo.Arguments <- $"test {filePath} --no-restore"
        startInfo.WorkingDirectory <- solutionRoot
        let outcome = runProcessWithTimeout timeoutSeconds startInfo
        sw.Stop()
        match collector with
        | Some col -> record col "test" sw.Elapsed
        | None -> ()
        classifyTestProcessOutcome outcome

let test (filePath: string) (solutionRoot: string) (timeoutSeconds: int) (splitMode: bool) (collector: TimingCollector option) :
    RunnerOutcome = testWithIO system filePath solutionRoot timeoutSeconds splitMode collector
        
/// Copy the solution's global.json so worktree commands use the same SDK and test runner selection.
let copyGlobalJsonWithIO (io: IO) (solutionRoot: string) (workFolder: string) : unit =
    let targetGlobalJson = io.Path.Combine workFolder "global.json"
    let sourceGlobalJson = io.Path.Combine solutionRoot "global.json"

    if not (io.File.Exists targetGlobalJson) && io.File.Exists sourceGlobalJson then
        io.File.Copy sourceGlobalJson targetGlobalJson false
        printMessage ConsoleColor.Cyan $"global.json copied to work folder: {targetGlobalJson}"

let copyGlobalJson (solutionRoot: string) (workFolder: string) : unit =
    copyGlobalJsonWithIO system solutionRoot workFolder

let normalizePathWithIO (io: IO) (workingDirectory: string) (path: string) =
    try
        let fullPath =
            if io.Path.IsPathRooted path then path
            else io.Path.Combine workingDirectory path
        io.Path.GetFullPath fullPath
    with
    | :? ArgumentException
    | :? NotSupportedException -> ""

let normalizePath (workingDirectory: string) (path: string) =
    normalizePathWithIO system workingDirectory path

/// Fix ProjectReference paths in a copied .fsproj file so they point to the correct
/// locations inside the work folder's solution directory.
/// The test project is copied to workFolder/<testDirName>/ but the solution is at
/// workFolder/<solutionDirName>/. We need to rewrite relative ProjectReference paths
/// so they resolve correctly from the test project's new location.
let fixProjectReferencesWithIO (io: IO) (originalTestPrj: string) (workTestPrj: string) (solutionRoot: string) (workFolder: string) : unit =
    let solutionDirName = io.Path.GetFileName solutionRoot
    let workSolutionDir = io.Path.Combine workFolder solutionDirName
    
    if not (io.File.Exists workTestPrj) then
        invalidArg (nameof workTestPrj) $"Project file not found: {workTestPrj}"

    let originalTestDir =
        match io.Path.GetDirectoryName originalTestPrj with
        | None -> io.Directory.GetCurrentDirectory()
        | Some dir -> dir
    let doc = io.File.LoadXmlDocument workTestPrj
    
    // SDK-style .fsproj files don't use the MSBuild XML namespace
    let references = doc.Descendants(XName.Get("ProjectReference"))
    
    references
    |> Seq.iter (fun refElem ->
        let includeAttr = refElem.Attribute "Include"
        match includeAttr with
        | null -> ()
        | attr ->
            let originalRelativePath = attr.Value
            // The original path is relative to the original test project's directory.
            // Resolve it to an absolute path in the original solution.
            let originalProjectPath = io.Path.GetFullPath(io.Path.Combine originalTestDir originalRelativePath)
            
            // Now find where this project should be in the work folder.
            // The project is inside the solution, so we compute its path relative to the solution root
            // and then place it under workSolutionDir.
            let relativeToSolution = io.Path.GetRelativePath solutionRoot originalProjectPath
            let workProjectPath = io.Path.Combine workSolutionDir relativeToSolution
            
            // Finally, compute the new relative path from the copied test project to the work project.
            let copiedTestDir =
                match io.Path.GetDirectoryName workTestPrj with
                | None -> io.Directory.GetCurrentDirectory()
                | Some dir -> dir
            let newRelativePath = io.Path.GetRelativePath copiedTestDir workProjectPath
            
            attr.Value <- newRelativePath
    )

    io.File.SaveXmlDocument workTestPrj doc

let fixProjectReferences (originalTestPrj: string) (workTestPrj: string) (solutionRoot: string) (workFolder: string) : unit =
    fixProjectReferencesWithIO system originalTestPrj workTestPrj solutionRoot workFolder

/// Create the parent folder for this analysis run's isolated category worktrees.
let createWorkFolderWithIO (io: IO) : string =
    let tempDir = io.Path.GetTempPath()
    let sabotaDir = io.Path.Combine tempDir "sabota"
    io.Directory.Create sabotaDir

    let timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-ff")
    let workFolder = io.Path.Combine sabotaDir $"run-{timestamp}"
    io.Directory.Create workFolder

    printMessage ConsoleColor.Cyan $"Work folder created: {workFolder}"
    workFolder

let createWorkFolder () : string = createWorkFolderWithIO system

let copySolutionToWorkFolderWithIO (io: IO) (solutionRoot: string) (workFolder: string) : string =
    let solutionDirName = io.Path.GetFileName solutionRoot

    let targetSolutionDir = io.Path.Combine workFolder solutionDirName
    copyDirectoryRecursiveWithIO io solutionRoot targetSolutionDir

    printMessage ConsoleColor.Cyan $"Solution copied to work folder: {targetSolutionDir}"
    targetSolutionDir

let copySolutionToWorkFolder (solutionRoot: string) (workFolder: string) : string =
    copySolutionToWorkFolderWithIO system solutionRoot workFolder

/// Copy the test project's directory tree to the work folder (it may be outside the solution root)
let copyProjectToWorkFolderWithIO (io: IO) (sourceProjectPath: string) (workFolder: string) : string =
    let sourceDir =
        match io.Path.GetDirectoryName sourceProjectPath with
        | None -> io.Directory.GetCurrentDirectory()
        | Some dir -> dir
    let sourceDirName = io.Path.GetFileName sourceDir

    let targetDir = io.Path.Combine workFolder sourceDirName
    copyDirectoryRecursiveWithIO io sourceDir targetDir

    let targetProjectPath = io.Path.Combine targetDir (io.Path.GetFileName sourceProjectPath)
    printMessage ConsoleColor.Cyan $"Project copied to work folder: {targetProjectPath}"
    targetProjectPath

let copyProjectToWorkFolder (sourceProjectPath: string) (workFolder: string) : string =
    copyProjectToWorkFolderWithIO system sourceProjectPath workFolder

let prepareCategoryWorktreeWithIO (io: IO) (workspace: Workspace) (workFolder: string) : CategoryWorktree =
    io.Directory.Create workFolder

    let workSolutionDir = copySolutionToWorkFolderWithIO io workspace.Config.SolutionRoot workFolder
    let workTestProject = copyProjectToWorkFolderWithIO io workspace.Config.TestProject workFolder

    fixProjectReferencesWithIO io workspace.Config.TestProject workTestProject workspace.Config.SolutionRoot workFolder
    copyGlobalJsonWithIO io workspace.Config.SolutionRoot workFolder

    { Folder = workFolder
      SolutionDir = workSolutionDir
      TestProject = workTestProject }

let prepareCategoryWorktree (workspace: Workspace) (workFolder: string) : CategoryWorktree =
    prepareCategoryWorktreeWithIO system workspace workFolder