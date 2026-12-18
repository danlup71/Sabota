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
open Sabota.WorkspaceTypes

let outputBuildError = false

/// Copy all files from a source directory to a target directory, overwriting existing files.
let copyFiles (sourceDir: string) (targetDir: string) : unit =
    Directory.GetFiles(sourceDir)
    |> Array.iter (fun file ->
        let fileName = Path.GetFileName file
        let targetFile = Path.Combine(targetDir, fileName)
        File.Copy(file, targetFile, overwrite = true)
    )


/// Recursively copy a directory tree, skipping build artifacts, IDE metadata, and other excluded directories.
let rec copyDirectoryRecursive (sourceDir: string) (targetDir: string) : unit =
    Directory.CreateDirectory(targetDir) |> ignore

    // Copy all files from source directory to target
    copyFiles sourceDir targetDir

    // Recursively copy subdirectories, excluding build artifacts and IDE folders
    let excludedDirs = Set.ofList ["bin"; "obj"; ".git"; ".vs"; "sabota"; "CoverageResults"; "docs"; "legacy"; "debug"; "release"]
    Directory.GetDirectories(sourceDir)
    |> Array.filter (fun dir ->
        let dirName = Path.GetFileName dir
        not (excludedDirs.Contains dirName || dirName.StartsWith('.'))
    )
    |> Array.iter (fun dir ->
        let dirName = Path.GetFileName dir
        let targetSubDir = Path.Combine(targetDir, dirName)
        copyDirectoryRecursive dir targetSubDir
    )


/// Copy a single file to the work folder, preserving its directory structure relative to a base directory.
/// If the file is outside the base directory, it is copied using its full path structure.
let copyFileToWorkFolder (originalFile: string) (baseDir: string) (workDir: string) : string =
    let relativePath = Path.GetRelativePath(baseDir, originalFile)
    let workFile = Path.Combine(workDir, relativePath)

    // Ensure the target directory exists
    let workFileDir =
        match Path.GetDirectoryName workFile with
        | null -> Environment.CurrentDirectory
        | dir -> dir
    if not (Directory.Exists workFileDir) then
        Directory.CreateDirectory(workFileDir) |> ignore

    // Copy the file
    File.Copy(originalFile, workFile, overwrite = true)
    workFile

let mapFileToWorkFolder (originalFile: string) (sourceDir: string) (workDir: string) : string =
    let relativePath = Path.GetRelativePath(sourceDir, originalFile)
    Path.Combine(workDir, relativePath)

/// Write generated text to the work folder, preserving the file's relative path.
let writeTextToWorkFolder (originalFile: string) (sourceDir: string) (workDir: string) (content: string) : string =
    let workFile = mapFileToWorkFolder originalFile sourceDir workDir
    let workFileDirectory = Path.GetDirectoryName workFile
    if not (String.IsNullOrEmpty workFileDirectory) then
        Directory.CreateDirectory(workFileDirectory) |> ignore
    File.WriteAllText(workFile, content)
    workFile

/// Generate and write each built-in mutation batch file to the work folder.
let writeBuiltInMutationBatchToWorkFolder (batchFiles: SourceFileWithMutationCandidates list) (sourceDir: string) (workDir: string) (contentForBatchFile:
        SourceFileWithMutationCandidates -> string) collector : unit =
    let instrumentSw = instrumentStartTracking()
    
    batchFiles
    |> List.iter (fun batchFile ->
        let content = contentForBatchFile batchFile
        writeTextToWorkFolder batchFile.File sourceDir workDir content |> ignore)
    
    instrumentStopAndRecord collector "instrument mutation batch" instrumentSw |> ignore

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
let discoverFiles (target: FileTarget) : string list =
    match target with
    | Files fs -> fs
    | Directories dirs ->
        dirs
        |> List.collect (fun d ->
            Directory.GetFiles(d, "*.fs", SearchOption.AllDirectories)
            |> Array.filter (fun f -> not (isExcludedFile f))
            |> Array.toList
        )

let discoverFilesWithInstrumentation target collector : string list =
    let timer = instrumentStartTracking()
    let files = discoverFiles target |> List.sort
    instrumentStopAndRecord collector "file discovery" timer |> ignore
    files


/// Discover the source files selected by an init command's explicit paths.
/// When no file or directory target is specified, the solution root is used; with no paths, no files are returned.
let discoverInitFiles (args: ParsedArgs) : string list =
    let target =
        match args.Target with
        | Some (Files files) -> Files (List.map Path.GetFullPath files)
        | Some (Directories dirs) -> Directories (List.map Path.GetFullPath dirs)
        | None ->
            match args.SolutionRoot with
            | Some solutionRoot -> Directories [Path.GetFullPath solutionRoot]
            | None -> Files []

    discoverFiles target

/// Clean up the work folder after all files are processed
let deleteWorkFolder (workFolder: string) : unit =
    if Directory.Exists workFolder then
        Directory.Delete(workFolder, recursive = true)
        printColor ConsoleColor.Cyan $"Work folder deleted: {workFolder}"

/// Restore the original file in the work folder for the next mutation
let restoreFile (originalFile: string) (workFile: string) : unit =
    if File.Exists originalFile && File.Exists workFile then
        File.Copy(originalFile, workFile, overwrite = true)

/// Copy a subdirectory (e.g., obj/ or bin/) from source to target, overwriting existing files.
let rec copyArtifactDirectory (source: string) (target: string) : unit =
    if not (Directory.Exists source) then
        ()
    else
        Directory.CreateDirectory(target) |> ignore
        copyFiles source target
        Directory.GetDirectories(source)
        |> Array.iter (fun dir ->
            let dirName = Path.GetFileName dir
            copyArtifactDirectory dir (Path.Combine(target, dirName))
        )

/// Cache build artifacts (obj/ and bin/) from a project directory to a cache location.
let cacheBuildArtifacts (projectDir: string) (cacheDir: string) : unit =
    Directory.CreateDirectory(cacheDir) |> ignore
    ["obj"; "bin"]
    |> List.iter (fun subDir ->
        let sourcePath = Path.Combine(projectDir, subDir)
        let targetPath = Path.Combine(cacheDir, subDir)
        if Directory.Exists sourcePath then
            copyArtifactDirectory sourcePath targetPath
            printColor ConsoleColor.Cyan $"Cached {subDir}/ artifacts from {projectDir}"
    )

/// Restore build artifacts (obj/ and bin/) from a cache location back to a project directory.
let restoreBuildArtifacts (cacheDir: string) (projectDir: string) : unit =
    if not (Directory.Exists cacheDir) then
        ()
    ["obj"; "bin"]
    |> List.iter (fun subDir ->
        let cachePath = Path.Combine(cacheDir, subDir)
        let targetPath = Path.Combine(projectDir, subDir)
        if Directory.Exists cachePath then
            // Delete the current artifacts first to ensure a clean restore
            if Directory.Exists targetPath then
                Directory.Delete(targetPath, recursive = true)
            copyArtifactDirectory cachePath targetPath
    )

/// Extract the inner expression from a "not (X)" text
let stripNot (text: string) : string =
    let trimmed = text.Trim()
    if trimmed.StartsWith("not (") && trimmed.EndsWith(")") then
        trimmed.Substring(5, trimmed.Length - 6)
    else
        trimmed

let applyMutation (mutation: Mutation) : unit =
    let filePath = mutation.File
    let r = mutation.Range
    let mutable replacement = mutation.Replacement


    if not (File.Exists filePath) then
        invalidArg (nameof filePath) $"Source file not found: {filePath}"

    let text = File.ReadAllText(filePath)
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
    File.WriteAllText(filePath, finalText)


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
let buildMutationBatch (filePath: string) (workingDirectory: string) (timeoutSeconds: int) (collector: TimingCollector) :
    RunnerBatchResult =
    if not (File.Exists filePath) then
        invalidArg (nameof filePath) $"File not found: {filePath}"

    stdPrint $"Building rewritten mutation test project: {filePath} {timestamp ()}"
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
            printColor ConsoleColor.DarkGreen $"  -> Rewritten mutation build succeeded {timestamp ()}"
            None, output, error
        | ProcessTimedOut(output, error) ->
            printColor ConsoleColor.Yellow $"  -> Rewritten mutation build timed out {timestamp ()}"
            if not (String.IsNullOrWhiteSpace output) then stdPrint $"%s{output}"
            if not (String.IsNullOrWhiteSpace error) then stdPrint $"%s{error}"
            Some OutcomeBuildTimedOut, output, error
        | ProcessExited(_, output, error) ->
            printColor ConsoleColor.Red $"  -> Rewritten mutation build failed {timestamp ()}"
            if not (String.IsNullOrWhiteSpace output) then stdPrint $"%s{output}"
            if not (String.IsNullOrWhiteSpace error) then stdPrint $"%s{error}"
            Some RunnerOutcome.OutcomeBuildFailed, output, error

    { Failure = failure
      StandardOutput = output
      StandardError = error
      Diagnostics = parseCompilerDiagnostics (output + Environment.NewLine + error) }

let private testRunnerFromGlobalJson (workingDirectory: string) : TestRunner option =
    let globalJsonPath = Path.Combine(workingDirectory, "global.json")

    if not (File.Exists globalJsonPath) then
        Some VSTest
    else
        try
            use document = System.Text.Json.JsonDocument.Parse(File.ReadAllText globalJsonPath)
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

let private tryGetResolvedPackageVersion (filePath: string) (packageName: string) : Version option =
    try
        let projectDirectory = Path.GetDirectoryName filePath
        if String.IsNullOrWhiteSpace projectDirectory then
            None
        else
            let assetsPath = Path.Combine(projectDirectory, "obj", "project.assets.json")
            if not (File.Exists assetsPath) then
                None
            else
                use document = System.Text.Json.JsonDocument.Parse(File.ReadAllText assetsPath)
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

let private supportsXunitVSTestFailFast (filePath: string) : bool =
    tryGetResolvedPackageVersion filePath "xunit.runner.visualstudio"
    |> Option.exists (fun version -> packageVersionIsAtLeast version (2, 5, 1))

let private supportsMtpMaximumFailedTests (filePath: string) : bool =
    tryGetResolvedPackageVersion filePath "Microsoft.Testing.Platform"
    |> Option.exists (fun version -> packageVersionIsAtLeast version (2, 4, 0))

let private parseTestRunnerOverride (value: string) : TestRunner option =
    match value.Trim() with
    | value when String.Equals(value, "VSTest", StringComparison.OrdinalIgnoreCase) -> Some VSTest
    | value when String.Equals(value, "Microsoft.Testing.Platform", StringComparison.OrdinalIgnoreCase) -> Some MicrosoftTestingPlatform
    | _ -> None

/// Select fail-fast arguments from the configured runner, resolved SDK, and test adapter.
let resolveTestExecutionConfigurationWith
    (runProcess: int -> ProcessStartInfo -> ProcessExecutionOutcome)
    (getEnvironmentVariable: string -> string option)
    (filePath: string)
    (workingDirectory: string)
    (timeoutSeconds: int)
    : TestExecutionConfiguration option =
    if not (File.Exists filePath) then
        invalidArg (nameof filePath) $"File not found: {filePath}"

    let sdkVersion = lazy (tryGetDotnetSdkVersion runProcess workingDirectory timeoutSeconds)
    let runnerOverride = getEnvironmentVariable "DOTNET_TEST_RUNNER" |> Option.filter (String.IsNullOrWhiteSpace >> not)

    let selectedRunner =
        match runnerOverride with
        | Some value ->
            match sdkVersion.Value with
            | Some version when version.Major >= 11 ->
                parseTestRunnerOverride value
                |> Option.orElseWith (fun () -> testRunnerFromGlobalJson workingDirectory)
            | Some _ -> testRunnerFromGlobalJson workingDirectory
            | None -> None
        | None -> testRunnerFromGlobalJson workingDirectory

    match selectedRunner with
    | Some VSTest when supportsXunitVSTestFailFast filePath ->
        Some
            { DotnetTestArguments = []
              TestRunnerArguments = [ "xUnit.StopOnFail=true" ] }
    | Some MicrosoftTestingPlatform when supportsMtpMaximumFailedTests filePath ->
        match sdkVersion.Value with
        | Some version when version.Major >= 11 ->
            Some
                { DotnetTestArguments = [ "--maximum-failed-tests"; "1" ]
                  TestRunnerArguments = [] }
        | _ -> None
    | _ -> None

let resolveTestExecutionConfiguration (filePath: string) (workingDirectory: string) (timeoutSeconds: int) :
    TestExecutionConfiguration option =
    resolveTestExecutionConfigurationWith runProcessWithTimeout (fun name -> Environment.GetEnvironmentVariable(name) |> Option.ofObj) filePath workingDirectory timeoutSeconds

/// Run one selected candidate against the already-built project containing rewritten mutation source.
let testMutationWithoutBuildWith (executionConfiguration: TestExecutionConfiguration option) (runProcess: int -> string -> ActivationId -> ProcessStartInfo -> ProcessExecutionOutcome) (filePath: string) (workingDirectory: string) (timeoutSeconds: int) (selectorEnvironmentVariable: string) (runtimeIndex: ActivationId) (collector: TimingCollector) :
    RunnerOutcome =
    if not (File.Exists filePath) then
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

let testMutationWithoutBuild (executionConfiguration: TestExecutionConfiguration option) (filePath: string) (workingDirectory: string) (timeoutSeconds: int) (selectorEnvironmentVariable: string) (runtimeIndex: ActivationId) (collector: TimingCollector) :
    RunnerOutcome =
    testMutationWithoutBuildWith executionConfiguration runProcessWithMutationIndex filePath workingDirectory timeoutSeconds selectorEnvironmentVariable runtimeIndex collector

/// Build the test project only once after copying the working tree.
/// This allows using --no-restore during mutation iterations for better performance
let build (filePath: string) : unit =
    stdPrint $"Building test project: {filePath} {timestamp ()}"
    if not (File.Exists filePath) then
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
        printColor ConsoleColor.DarkGreen $"  -> Build succeeded {timestamp ()}"
    | _ ->
        printColor ConsoleColor.Red $"  -> Build failed {timestamp ()}"
        if outputBuildError then
            stdPrint $"{output}"
            stdPrint $"{error}"
        invalidArg (nameof filePath) "Initial build of test project failed"

let test (filePath: string) (solutionRoot: string) (timeoutSeconds: int) (splitMode: bool) (collector: TimingCollector option) :
    RunnerOutcome =
    if not (File.Exists filePath) then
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
        
/// Copy the solution's global.json so worktree commands use the same SDK and test runner selection.
let copyGlobalJson (solutionRoot: string) (workFolder: string) : unit =
    let targetGlobalJson = Path.Combine(workFolder, "global.json")
    let sourceGlobalJson = Path.Combine(solutionRoot, "global.json")

    if not (File.Exists targetGlobalJson) && File.Exists sourceGlobalJson then
        File.Copy(sourceGlobalJson, targetGlobalJson)
        printColor ConsoleColor.Cyan $"global.json copied to work folder: {targetGlobalJson}"
        
        
let normalizePath (workingDirectory: string) (path: string) =
    try
        let fullPath =
            if Path.IsPathRooted path then path
            else Path.Combine(workingDirectory, path)
        Path.GetFullPath fullPath
    with
    | :? ArgumentException
    | :? NotSupportedException -> ""
        
        
/// Fix ProjectReference paths in a copied .fsproj file so they point to the correct
/// locations inside the work folder's solution directory.
/// The test project is copied to workFolder/<testDirName>/ but the solution is at
/// workFolder/<solutionDirName>/. We need to rewrite relative ProjectReference paths
/// so they resolve correctly from the test project's new location.
let fixProjectReferences (originalTestPrj: string) (workTestPrj: string) (solutionRoot: string) (workFolder: string) : unit =
    let solutionDirName = Path.GetFileName solutionRoot
    let workSolutionDir = Path.Combine(workFolder, solutionDirName)
    
    if not (File.Exists workTestPrj) then
        invalidArg (nameof workTestPrj) $"Project file not found: {workTestPrj}"

    let originalTestDir =
        match Path.GetDirectoryName originalTestPrj with
        | null -> Environment.CurrentDirectory
        | dir -> dir
    let doc = XDocument.Load(workTestPrj)
    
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
            let originalProjectPath = Path.GetFullPath(Path.Combine(originalTestDir, originalRelativePath))
            
            // Now find where this project should be in the work folder.
            // The project is inside the solution, so we compute its path relative to the solution root
            // and then place it under workSolutionDir.
            let relativeToSolution = Path.GetRelativePath(solutionRoot, originalProjectPath)
            let workProjectPath = Path.Combine(workSolutionDir, relativeToSolution)
            
            // Finally, compute the new relative path from the copied test project to the work project.
            let copiedTestDir =
                match Path.GetDirectoryName workTestPrj with
                | null -> Environment.CurrentDirectory
                | dir -> dir
            let newRelativePath = Path.GetRelativePath(copiedTestDir, workProjectPath)
            
            attr.Value <- newRelativePath
    )

    doc.Save(workTestPrj)
        
/// Create the parent folder for this analysis run's isolated category worktrees.
let createWorkFolder () : string =
    let tempDir = Path.GetTempPath()
    let sabotaDir = Path.Combine(tempDir, "sabota")
    Directory.CreateDirectory(sabotaDir) |> ignore

    let timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-ff")
    let workFolder = Path.Combine(sabotaDir, $"run-{timestamp}")
    Directory.CreateDirectory(workFolder) |> ignore

    printColor ConsoleColor.Cyan $"Work folder created: {workFolder}"
    workFolder

let copySolutionToWorkFolder (solutionRoot: string) (workFolder: string) : string =
    let solutionDirName = Path.GetFileName solutionRoot

    let targetSolutionDir = Path.Combine(workFolder, solutionDirName)
    copyDirectoryRecursive solutionRoot targetSolutionDir

    printColor ConsoleColor.Cyan $"Solution copied to work folder: {targetSolutionDir}"
    targetSolutionDir

/// Copy the test project's directory tree to the work folder (it may be outside the solution root)
let copyProjectToWorkFolder (sourceProjectPath: string) (workFolder: string) : string =
    let sourceDir =
        match Path.GetDirectoryName sourceProjectPath with
        | null -> Environment.CurrentDirectory
        | dir -> dir
    let sourceDirName = Path.GetFileName sourceDir

    let targetDir = Path.Combine(workFolder, sourceDirName)
    copyDirectoryRecursive sourceDir targetDir

    let targetProjectPath = Path.Combine(targetDir, Path.GetFileName sourceProjectPath)
    printColor ConsoleColor.Cyan $"Project copied to work folder: {targetProjectPath}"
    targetProjectPath

let prepareCategoryWorktree (workspace: Workspace) (workFolder: string) : CategoryWorktree =
    Directory.CreateDirectory(workFolder) |> ignore

    let workSolutionDir = copySolutionToWorkFolder workspace.Config.SolutionRoot workFolder
    let workTestProject = copyProjectToWorkFolder workspace.Config.TestProject workFolder

    fixProjectReferences workspace.Config.TestProject workTestProject workspace.Config.SolutionRoot workFolder
    copyGlobalJson workspace.Config.SolutionRoot workFolder

    { Folder = workFolder
      SolutionDir = workSolutionDir
      TestProject = workTestProject }        