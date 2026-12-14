module Sabota.Workspace

open System
open System.Diagnostics
open System.IO
open System.Xml.Linq
open Sabota.Args
open Sabota.CompilerDiagnostics
open Sabota.Files
open Sabota.MultiError
open Sabota.MutationTypes
open Sabota.Mutator
open Sabota.Performance
open Sabota.UnionDiscovery

type MutationCategoryDiscovery =
    { Category: MutationCategory
      Files: MutationFileDiscovery list }

type private CategoryWorktree =
    { Folder: string
      SolutionDir: string
      TestProject: string }

type GeneratedMutationSourceMap =
    { File: string
      InstrumentedFile: InstrumentedMutationFile }

type CompilerDiagnosticAttribution =
    | AttributedToCandidate of int
    | UnmappedDiagnostic
    | AmbiguousDiagnostic of string

type CustomMutationBuildState =
    { ActiveBatchFiles: MutationBatchFile list
      FailedRuntimeIndexes: int list
      FailedResults: MutationResult list
      RequiresFinalBuild: bool }

type private TentativeCustomFailure =
    { RuntimeIndex: int
      DiagnosticText: string }

let private categoryBatchKey kind =
    match getCategory kind with
    | MutationCategory.Custom _ -> MutationCategory.Custom "CUSTOM"
    | category -> category

let partitionMutationFilesByCategory (discoveries: MutationFileDiscovery list) : MutationCategoryDiscovery list =
    let categories =
        discoveries
        |> List.collect (fun discovery ->
            discovery.Candidates
            |> List.map (fun candidate -> categoryBatchKey candidate.Kind))
        |> List.distinct

    categories
    |> List.map (fun category ->
        let files =
            discoveries
            |> List.choose (fun discovery ->
                let candidates =
                    discovery.Candidates
                    |> List.filter (fun candidate -> categoryBatchKey candidate.Kind = category)

                if List.isEmpty candidates then
                    None
                else
                    Some { discovery with Candidates = candidates })

        { Category = category
          Files = files })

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

/// Copy the test project to the work folder (it may be outside the solution root)
let copyProjectToWorkFolder (sourceProjectPath: string) (workFolder: string) : string =
    let sourceDir =
        match Path.GetDirectoryName sourceProjectPath with
        | null -> Environment.CurrentDirectory
        | dir -> dir
    let sourceDirName = Path.GetFileName sourceDir

    let targetDir = Path.Combine(workFolder, sourceDirName)
    Directory.CreateDirectory(targetDir) |> ignore

    // Copy all files from source directory to work folder
    Directory.GetFiles(sourceDir)
    |> Array.iter (fun file ->
        let fileName = Path.GetFileName file
        let targetFile = Path.Combine(targetDir, fileName)
        File.Copy(file, targetFile, overwrite = true)
    )

    // Copy subdirectories recursively
    Directory.GetDirectories(sourceDir)
    |> Array.iter (fun dir ->
        let dirName = Path.GetFileName dir
        let targetSubDir = Path.Combine(targetDir, dirName)
        Directory.CreateDirectory(targetSubDir) |> ignore
        Directory.GetFiles(dir)
        |> Array.iter (fun file ->
            let fileName = Path.GetFileName file
            let targetFile = Path.Combine(targetSubDir, fileName)
            File.Copy(file, targetFile, overwrite = true)
        )
    )

    let targetProjectPath = Path.Combine(targetDir, Path.GetFileName sourceProjectPath)
    printColor ConsoleColor.Cyan $"Project copied to work folder: {targetProjectPath}"
    targetProjectPath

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

/// Create a global.json in the work folder with the Microsoft.Testing.Platform test runner opt-in.
/// This is required for .NET 10 SDK where VSTest target is no longer supported by MTP.
/// We also merge any SDK settings from the solution's global.json if it exists.
let copyGlobalJson (solutionRoot: string) (workFolder: string) : unit =
    let targetGlobalJson = Path.Combine(workFolder, "global.json")
    let sourceGlobalJson = Path.Combine(solutionRoot, "global.json")
    
    if not (File.Exists targetGlobalJson) then
    
        let sdkConfig =
            if File.Exists sourceGlobalJson then
                let sourceContent = File.ReadAllText(sourceGlobalJson)
                // Try to parse and extract SDK settings from the source global.json
                try
                    let parsed = System.Text.Json.JsonDocument.Parse(sourceContent)
                    let sdkElement = parsed.RootElement.GetProperty("sdk")
                    Some (System.Text.Json.JsonSerializer.Serialize(sdkElement))
                with
                | :? System.Text.Json.JsonException -> None
                | _ -> None
            else
                None
        
        let json : string =
            match sdkConfig with
            | Some sdk ->
                sprintf "{\"sdk\":%s,\"test\":{\"runner\":\"Microsoft.Testing.Platform\"}}" sdk
            | None ->
                "{\"test\":{\"runner\":\"Microsoft.Testing.Platform\"}}"
        
        File.WriteAllText(targetGlobalJson, json)
        printColor ConsoleColor.Cyan $"global.json created in work folder: {targetGlobalJson}"


let createWorkspace (config:ConfigDefaults) =
    let target = deriveFileTarget config
    validatePaths config.TestProject config.SolutionRoot target
    |> Result.map (fun _ ->
        { Folder = createWorkFolder ()
          Config = config
          Target = target })

let private prepareCategoryWorktree (workspace: Workspace) (workFolder: string) : CategoryWorktree =
    Directory.CreateDirectory(workFolder) |> ignore

    let workSolutionDir = copySolutionToWorkFolder workspace.Config.SolutionRoot workFolder
    let workTestProject = copyProjectToWorkFolder workspace.Config.TestProject workFolder

    fixProjectReferences workspace.Config.TestProject workTestProject workspace.Config.SolutionRoot workFolder
    copyGlobalJson workspace.Config.SolutionRoot workFolder

    { Folder = workFolder
      SolutionDir = workSolutionDir
      TestProject = workTestProject }

let private normalizePath (workingDirectory: string) (path: string) =
    try
        let fullPath =
            if Path.IsPathRooted path then path
            else Path.Combine(workingDirectory, path)
        Path.GetFullPath fullPath
    with
    | :? ArgumentException
    | :? NotSupportedException -> ""

let private diagnosticPathMatches (workingDirectory: string) (diagnosticPath: string) (mappedPath: string) =
    let diagnosticFullPath = normalizePath workingDirectory diagnosticPath
    let mappedFullPath = normalizePath workingDirectory mappedPath
    not (String.IsNullOrEmpty diagnosticFullPath)
    && String.Equals(diagnosticFullPath, mappedFullPath, StringComparison.OrdinalIgnoreCase)

let private sourceOffsetForDiagnostic (source: string) (line: int) (column: int) =
    let lines = source.Split('\n')
    if line < 1 || line > lines.Length then
        None
    else
        let lineIndex = line - 1
        let lineText = lines[lineIndex]
        let lineLength = if lineText.EndsWith('\r') then lineText.Length - 1 else lineText.Length
        if column < 0 || column > lineLength then
            None
        else
            let precedingLength =
                lines
                |> Array.take lineIndex
                |> Array.sumBy (fun text -> text.Length + 1)
            Some(precedingLength + column)

let attributeCompilerDiagnostic (workingDirectory: string) (sourceMaps: GeneratedMutationSourceMap list) (diagnostic: CompilerDiagnostic) : CompilerDiagnosticAttribution =
    let exactPathMatches =
        sourceMaps
        |> List.filter (fun sourceMap -> diagnosticPathMatches workingDirectory diagnostic.FilePath sourceMap.File)

    let candidateFileMaps =
        match exactPathMatches with
        | [] ->
            let diagnosticFileName = Path.GetFileName diagnostic.FilePath
            sourceMaps
            |> List.filter (fun sourceMap ->
                String.Equals(Path.GetFileName sourceMap.File, diagnosticFileName, StringComparison.OrdinalIgnoreCase))
        | matches -> matches

    match candidateFileMaps with
    | [] -> UnmappedDiagnostic
    | [ sourceMap ] ->
        let possibleColumns =
            [ diagnostic.StartColumn - 1; diagnostic.StartColumn ]
            |> List.filter (fun column -> column >= 0)
            |> List.distinct

        let diagnosticOffsets =
            possibleColumns
            |> List.choose (sourceOffsetForDiagnostic sourceMap.InstrumentedFile.Source diagnostic.StartLine)

        let matchingIndexes =
            sourceMap.InstrumentedFile.CandidateLocations
            |> List.filter (fun location ->
                diagnosticOffsets
                |> List.exists (fun offset -> offset >= location.StartOffset && offset < location.EndOffset))
            |> List.map _.RuntimeIndex
            |> List.distinct

        match matchingIndexes with
        | [ runtimeIndex ] -> AttributedToCandidate runtimeIndex
        | [] -> UnmappedDiagnostic
        | indexes ->
            let runtimeIndexes = String.Join(", ", indexes)
            AmbiguousDiagnostic $"Diagnostic location overlaps runtime indexes {runtimeIndexes}."
    | matches ->
        let matchedFiles = matches |> List.map _.File |> String.concat ", "
        AmbiguousDiagnostic $"Diagnostic file '{diagnostic.FilePath}' matches multiple instrumented files: {matchedFiles}."

let private capturedBuildOutput (buildResult: MutationBatchBuildResult) =
    [ buildResult.StandardOutput; buildResult.StandardError ]
    |> List.filter (String.IsNullOrWhiteSpace >> not)
    |> String.concat Environment.NewLine

let private validateCustomCompilerFailure workFolder activeRuntimeIndexes sourceMaps buildResult =
    let compilerErrors =
        buildResult.Diagnostics
        |> List.filter (fun diagnostic -> String.Equals(diagnostic.Severity, "error", StringComparison.OrdinalIgnoreCase))

    if List.isEmpty compilerErrors then
        let output = capturedBuildOutput buildResult
        Result.Error $"Custom mutation batch build failed without an attributable compiler diagnostic; no candidates were removed.{Environment.NewLine}{output}"
    else
        let attributions =
            compilerErrors
            |> List.map (fun diagnostic ->
                diagnostic,
                attributeCompilerDiagnostic workFolder sourceMaps diagnostic)

        let unresolvedDiagnostics =
            attributions
            |> List.filter (fun (_, attribution) ->
                match attribution with
                | AttributedToCandidate _ -> false
                | UnmappedDiagnostic
                | AmbiguousDiagnostic _ -> true)

        if not (List.isEmpty unresolvedDiagnostics) then
            let reasons =
                unresolvedDiagnostics
                |> List.map (fun (diagnostic, attribution) ->
                    let reason =
                        match attribution with
                        | AmbiguousDiagnostic message -> message
                        | UnmappedDiagnostic -> "No unique candidate source location matched."
                        | AttributedToCandidate _ -> ""
                    $"{diagnostic.RawText}{Environment.NewLine}{reason}")
                |> String.concat Environment.NewLine
            let output = capturedBuildOutput buildResult
            Result.Error $"Custom mutation build diagnostics could not be attributed safely; no candidates from this attempt were removed.{Environment.NewLine}{reasons}{Environment.NewLine}{output}"
        else
            let mappedRuntimeIndexes =
                attributions
                |> List.choose (fun (_, attribution) ->
                    match attribution with
                    | AttributedToCandidate runtimeIndex -> Some runtimeIndex
                    | _ -> None)
                |> List.distinct

            let outsideActiveBatch =
                mappedRuntimeIndexes
                |> List.exists (fun runtimeIndex -> not (List.contains runtimeIndex activeRuntimeIndexes))

            if outsideActiveBatch then
                let output = capturedBuildOutput buildResult
                Result.Error $"A compiler diagnostic mapped outside the active custom batch; no candidates from this attempt were removed.{Environment.NewLine}{output}"
            else
                Result.Ok attributions

let private buildCustomMutationAttemptWith (buildBatch: string -> string -> int -> TimingCollector -> MutationBatchBuildResult) (solutionRoot: string) (workFolder: string) (solutionDir: string) (testProject: string) (timeoutSeconds: int) (originalBatchFiles: MutationBatchFile list) (activeBatchFiles: MutationBatchFile list) (collector: TimingCollector) =
    let instrumentSw = Stopwatch.StartNew()

    // Restore every original source first so excluded candidates cannot linger from an earlier attempt.
    originalBatchFiles
    |> List.iter (fun batchFile ->
        let workFile = mapFileToWorkFolder batchFile.File solutionRoot solutionDir
        let workFileDirectory = Path.GetDirectoryName workFile
        if not (String.IsNullOrEmpty workFileDirectory) then
            Directory.CreateDirectory(workFileDirectory) |> ignore
        File.WriteAllText(workFile, batchFile.Source))

    let sourceMaps =
        activeBatchFiles
        |> List.map (fun batchFile ->
            let workFile = mapFileToWorkFolder batchFile.File solutionRoot solutionDir
            let instrumentedFile = instrumentCustomMutationFile batchFile
            File.WriteAllText(workFile, instrumentedFile.Source)
            { File = workFile
              InstrumentedFile = instrumentedFile })
    stopAndRecord collector "instrument custom mutation batch" instrumentSw |> ignore

    activeBatchFiles, sourceMaps, buildBatch testProject workFolder timeoutSeconds collector

let private buildCustomMutationBatchUntilCompilesForBatchWith (buildBatch: string -> string -> int -> TimingCollector -> MutationBatchBuildResult) (solutionRoot: string) (workFolder: string) (solutionDir: string) (testProject: string) (timeoutSeconds: int) (batchFiles: MutationBatchFile list) (collector: TimingCollector) : Result<CustomMutationBuildState, string> =
    let activeBatchFiles activeRuntimeIndexes =
        batchFiles
        |> List.choose (fun batchFile ->
            let activeCandidates =
                batchFile.Candidates
                |> List.filter (fun indexed -> List.contains indexed.RuntimeIndex activeRuntimeIndexes)
            if List.isEmpty activeCandidates then None
            else Some { batchFile with Candidates = activeCandidates })

    let buildActiveBatch activeRuntimeIndexes =
        let currentBatchFiles = activeBatchFiles activeRuntimeIndexes
        buildCustomMutationAttemptWith buildBatch solutionRoot workFolder solutionDir testProject timeoutSeconds batchFiles currentBatchFiles collector

    let diagnosticTextForIndex runtimeIndex attributions =
        attributions
        |> List.choose (fun (diagnostic, attribution) ->
            match attribution with
            | AttributedToCandidate mappedIndex when mappedIndex = runtimeIndex -> Some diagnostic.RawText
            | _ -> None)
        |> List.distinct
        |> String.concat Environment.NewLine

    let mutationFailureResult (failure: TentativeCustomFailure) extraDiagnosticText =
        let diagnosticText =
            [ failure.DiagnosticText; extraDiagnosticText ]
            |> List.filter (String.IsNullOrWhiteSpace >> not)
            |> List.distinct
            |> String.concat Environment.NewLine

        batchFiles
        |> List.tryPick (fun batchFile ->
            batchFile.Candidates
            |> List.tryPick (fun indexedCandidate ->
                if indexedCandidate.RuntimeIndex <> failure.RuntimeIndex then None
                else
                    let outcome: MutationOutcome =
                        { Status = MutationStatus.BuildFailed
                          Interpretation = $"Custom mutation failed to compile:{Environment.NewLine}{diagnosticText}" }
                    Some(createMutationResult indexedCandidate.Candidate batchFile.Source outcome)))

    let makeBuildState activeRuntimeIndexes confirmedFailures requiresFinalBuild =
        let failedRuntimeIndexes = confirmedFailures |> List.map _.RuntimeIndex |> List.distinct |> List.sort
        let failedResults =
            confirmedFailures
            |> List.sortBy _.RuntimeIndex
            |> List.choose (fun failure -> mutationFailureResult failure "")

        { ActiveBatchFiles = activeBatchFiles activeRuntimeIndexes
          FailedRuntimeIndexes = failedRuntimeIndexes
          FailedResults = failedResults
          RequiresFinalBuild = requiresFinalBuild && not (List.isEmpty (activeBatchFiles activeRuntimeIndexes)) }

    let rec restoreEarlierExclusions activeRuntimeIndexes pendingFailures confirmedFailures requiresFinalBuild =
        match pendingFailures with
        | [] -> Result.Ok(makeBuildState activeRuntimeIndexes confirmedFailures requiresFinalBuild)
        | failure :: remainingFailures ->
            let restoredRuntimeIndexes =
                activeRuntimeIndexes
                |> List.append [ failure.RuntimeIndex ]
                |> List.distinct
                |> List.sort
            let _, sourceMaps, buildResult = buildActiveBatch restoredRuntimeIndexes

            match buildResult.Failure with
            | None ->
                restoreEarlierExclusions restoredRuntimeIndexes remainingFailures confirmedFailures requiresFinalBuild
            | Some TestRunnerOutcome.BuildTimedOut ->
                let output = capturedBuildOutput buildResult
                Result.Error $"Custom mutation batch build timed out while restoring runtime index {failure.RuntimeIndex}; no candidates were tested.{Environment.NewLine}{output}"
            | Some TestRunnerOutcome.BuildFailed ->
                match validateCustomCompilerFailure workFolder restoredRuntimeIndexes sourceMaps buildResult with
                | Result.Error error -> Result.Error error
                | Result.Ok attributions ->
                    let restorationDiagnostics = diagnosticTextForIndex failure.RuntimeIndex attributions
                    let failedOnRestore =
                        { failure with
                            DiagnosticText =
                                [ failure.DiagnosticText; restorationDiagnostics ]
                                |> List.filter (String.IsNullOrWhiteSpace >> not)
                                |> List.distinct
                                |> String.concat Environment.NewLine }
                    restoreEarlierExclusions activeRuntimeIndexes remainingFailures (failedOnRestore :: confirmedFailures) true
            | Some otherOutcome ->
                let output = capturedBuildOutput buildResult
                Result.Error $"Custom mutation batch build stopped with outcome {otherOutcome} while restoring runtime index {failure.RuntimeIndex}.{Environment.NewLine}{output}"

    let rec excludeUntilCompiles activeRuntimeIndexes tentativeFailures confirmedFailures =
        let currentBatchFiles, sourceMaps, buildResult = buildActiveBatch activeRuntimeIndexes

        match buildResult.Failure with
        | None ->
            match List.rev tentativeFailures with
            | [] -> Result.Ok(makeBuildState activeRuntimeIndexes confirmedFailures false)
            | lastFailure :: earlierFailures ->
                let confirmedFailures = lastFailure :: confirmedFailures
                match earlierFailures with
                | [] -> Result.Ok(makeBuildState activeRuntimeIndexes confirmedFailures false)
                | _ -> restoreEarlierExclusions activeRuntimeIndexes earlierFailures confirmedFailures false
        | Some TestRunnerOutcome.BuildTimedOut ->
            let output = capturedBuildOutput buildResult
            Result.Error $"Custom mutation batch build timed out; no candidates were attributed or tested.{Environment.NewLine}{output}"
        | Some TestRunnerOutcome.BuildFailed ->
            match validateCustomCompilerFailure workFolder activeRuntimeIndexes sourceMaps buildResult with
            | Result.Error error -> Result.Error error
            | Result.Ok attributions ->
                let attributedRuntimeIndexes =
                    attributions
                    |> List.choose (fun (_, attribution) ->
                        match attribution with
                        | AttributedToCandidate runtimeIndex -> Some runtimeIndex
                        | _ -> None)
                    |> List.distinct
                let implicatedRuntimeIndex =
                    currentBatchFiles
                    |> List.collect (fun batchFile -> batchFile.Candidates |> List.map _.RuntimeIndex)
                    |> List.tryFind (fun runtimeIndex -> List.contains runtimeIndex attributedRuntimeIndexes)

                match implicatedRuntimeIndex with
                | None ->
                    let output = capturedBuildOutput buildResult
                    Result.Error $"Custom mutation batch build failed, but no active candidate was uniquely implicated.{Environment.NewLine}{output}"
                | Some runtimeIndex ->
                    let failure =
                        { RuntimeIndex = runtimeIndex
                          DiagnosticText = diagnosticTextForIndex runtimeIndex attributions }
                    let remainingRuntimeIndexes = activeRuntimeIndexes |> List.filter ((<>) runtimeIndex)
                    excludeUntilCompiles remainingRuntimeIndexes (tentativeFailures @ [ failure ]) confirmedFailures
        | Some otherOutcome ->
            let output = capturedBuildOutput buildResult
            Result.Error $"Custom mutation batch build stopped with outcome {otherOutcome}.{Environment.NewLine}{output}"

    let allRuntimeIndexes =
        batchFiles
        |> List.collect (fun batchFile -> batchFile.Candidates |> List.map _.RuntimeIndex)

    try
        excludeUntilCompiles allRuntimeIndexes [] []
    with
    | :? ArgumentException as error ->
        Result.Error $"Custom mutation batch could not be instrumented safely: {error.Message}"

let buildCustomMutationBatchUntilCompilesWith (buildBatch: string -> string -> int -> TimingCollector -> MutationBatchBuildResult) (solutionRoot: string) (workFolder: string) (solutionDir: string) (testProject: string) (timeoutSeconds: int) (batchFiles: MutationBatchFile list) (collector: TimingCollector) : Result<CustomMutationBuildState, string> =
    let indexedCandidates = batchFiles |> List.collect _.Candidates
    let unionIdentities = indexedCandidates |> List.map _.Candidate.CustomUnionTypeName |> List.distinct

    if List.length unionIdentities <= 1 then
        buildCustomMutationBatchUntilCompilesForBatchWith buildBatch solutionRoot workFolder solutionDir testProject timeoutSeconds batchFiles collector
    else
        try
            let allRuntimeIndexes = indexedCandidates |> List.map _.RuntimeIndex

            let activeBatchFiles failedRuntimeIndexes =
                batchFiles
                |> List.choose (fun batchFile ->
                    let activeCandidates =
                        batchFile.Candidates
                        |> List.filter (fun indexed -> not (List.contains indexed.RuntimeIndex failedRuntimeIndexes))
                    if List.isEmpty activeCandidates then None
                    else Some { batchFile with Candidates = activeCandidates })

            let makeBuildState failedRuntimeIndexes failedResults =
                let failedRuntimeIndexes = failedRuntimeIndexes |> List.distinct |> List.sort
                { ActiveBatchFiles = activeBatchFiles failedRuntimeIndexes
                  FailedRuntimeIndexes = failedRuntimeIndexes
                  FailedResults = failedResults |> List.sortBy _.MutationId
                  RequiresFinalBuild = false }

            let unionNamesForRuntimeIndexes runtimeIndexes =
                indexedCandidates
                |> List.choose (fun indexed ->
                    if List.contains indexed.RuntimeIndex runtimeIndexes then
                        indexed.Candidate.CustomUnionTypeName
                    else
                        None)
                |> List.distinct

            let unresolvedUnionIndexes runtimeIndexes =
                indexedCandidates
                |> List.choose (fun indexed ->
                    if List.contains indexed.RuntimeIndex runtimeIndexes
                       && Option.isNone indexed.Candidate.CustomUnionTypeName then
                        Some indexed.RuntimeIndex
                    else
                        None)

            let _, sourceMaps, initialBuild =
                buildCustomMutationAttemptWith buildBatch solutionRoot workFolder solutionDir testProject timeoutSeconds batchFiles batchFiles collector

            match initialBuild.Failure with
            | None ->
                Result.Ok(makeBuildState [] [])
            | Some TestRunnerOutcome.BuildTimedOut ->
                let output = capturedBuildOutput initialBuild
                Result.Error $"Custom mutation batch build timed out; no candidates were attributed or tested.{Environment.NewLine}{output}"
            | Some TestRunnerOutcome.BuildFailed ->
                match validateCustomCompilerFailure workFolder allRuntimeIndexes sourceMaps initialBuild with
                | Result.Error error -> Result.Error error
                | Result.Ok initialAttributions ->
                    let initiallyAttributedRuntimeIndexes =
                        initialAttributions
                        |> List.choose (fun (_, attribution) ->
                            match attribution with
                            | AttributedToCandidate runtimeIndex -> Some runtimeIndex
                            | _ -> None)
                        |> List.distinct

                    let unresolvedIndexes = unresolvedUnionIndexes initiallyAttributedRuntimeIndexes

                    if List.isEmpty initiallyAttributedRuntimeIndexes then
                        let output = capturedBuildOutput initialBuild
                        Result.Error $"Custom mutation build failures could not be safely separated into DU cycles because no diagnostic mapped to a candidate.{Environment.NewLine}{output}"
                    elif not (List.isEmpty unresolvedIndexes) then
                        let runtimeIndexes = String.Join(", ", unresolvedIndexes)
                        let output = capturedBuildOutput initialBuild
                        Result.Error $"Custom mutation build failures mapped to runtime indexes {runtimeIndexes}, but their DU identity could not be resolved safely.{Environment.NewLine}{output}"
                    else
                        let rec recoverUnionCycles pendingUnionNames completedUnionNames failedRuntimeIndexes failedResults =
                            match pendingUnionNames with
                            | unionTypeName :: remainingUnionNames ->
                                let unionBatchFiles =
                                    batchFiles
                                    |> List.choose (fun batchFile ->
                                        let unionCandidates =
                                            batchFile.Candidates
                                            |> List.filter (fun indexed ->
                                                indexed.Candidate.CustomUnionTypeName = Some unionTypeName
                                                && not (List.contains indexed.RuntimeIndex failedRuntimeIndexes))
                                        if List.isEmpty unionCandidates then None
                                        else Some { batchFile with Candidates = unionCandidates })

                                match buildCustomMutationBatchUntilCompilesForBatchWith buildBatch solutionRoot workFolder solutionDir testProject timeoutSeconds unionBatchFiles collector with
                                | Result.Error error -> Result.Error error
                                | Result.Ok unionBuildState ->
                                    recoverUnionCycles
                                        remainingUnionNames
                                        (unionTypeName :: completedUnionNames)
                                        (failedRuntimeIndexes @ unionBuildState.FailedRuntimeIndexes)
                                        (failedResults @ unionBuildState.FailedResults)
                            | [] ->
                                let survivorBatchFiles = activeBatchFiles failedRuntimeIndexes

                                if List.isEmpty survivorBatchFiles then
                                    Result.Ok(makeBuildState failedRuntimeIndexes failedResults)
                                else
                                    let activeRuntimeIndexes =
                                        survivorBatchFiles
                                        |> List.collect (fun batchFile -> batchFile.Candidates |> List.map _.RuntimeIndex)
                                    let _, survivorSourceMaps, survivorBuild =
                                        buildCustomMutationAttemptWith buildBatch solutionRoot workFolder solutionDir testProject timeoutSeconds batchFiles survivorBatchFiles collector

                                    match survivorBuild.Failure with
                                    | None -> Result.Ok(makeBuildState failedRuntimeIndexes failedResults)
                                    | Some TestRunnerOutcome.BuildTimedOut ->
                                        let output = capturedBuildOutput survivorBuild
                                        Result.Error $"Custom mutation survivor build timed out; no candidates were tested.{Environment.NewLine}{output}"
                                    | Some TestRunnerOutcome.BuildFailed ->
                                        match validateCustomCompilerFailure workFolder activeRuntimeIndexes survivorSourceMaps survivorBuild with
                                        | Result.Error error -> Result.Error error
                                        | Result.Ok survivorAttributions ->
                                            let newlyAttributedRuntimeIndexes =
                                                survivorAttributions
                                                |> List.choose (fun (_, attribution) ->
                                                    match attribution with
                                                    | AttributedToCandidate runtimeIndex -> Some runtimeIndex
                                                    | _ -> None)
                                                |> List.distinct
                                            let unresolvedIndexes = unresolvedUnionIndexes newlyAttributedRuntimeIndexes
                                            let newlyImplicatedUnionNames = unionNamesForRuntimeIndexes newlyAttributedRuntimeIndexes
                                            let nextUnionNames =
                                                newlyImplicatedUnionNames
                                                |> List.filter (fun unionTypeName -> not (List.contains unionTypeName completedUnionNames))

                                            if not (List.isEmpty unresolvedIndexes) then
                                                let runtimeIndexes = String.Join(", ", unresolvedIndexes)
                                                let output = capturedBuildOutput survivorBuild
                                                Result.Error $"Custom mutation build failures mapped to runtime indexes {runtimeIndexes}, but their DU identity could not be resolved safely.{Environment.NewLine}{output}"
                                            elif List.isEmpty nextUnionNames then
                                                let output = capturedBuildOutput survivorBuild
                                                Result.Error $"Custom mutation survivor build still fails in DU cycles already processed; refusing to repeat those cycles.{Environment.NewLine}{output}"
                                            else
                                                recoverUnionCycles nextUnionNames completedUnionNames failedRuntimeIndexes failedResults
                                    | Some otherOutcome ->
                                        let output = capturedBuildOutput survivorBuild
                                        Result.Error $"Custom mutation survivor build stopped with outcome {otherOutcome}.{Environment.NewLine}{output}"

                        let initialUnionNames = unionNamesForRuntimeIndexes initiallyAttributedRuntimeIndexes
                        recoverUnionCycles initialUnionNames [] [] []
            | Some otherOutcome ->
                let output = capturedBuildOutput initialBuild
                Result.Error $"Custom mutation batch stopped with outcome {otherOutcome}.{Environment.NewLine}{output}"
        with
        | :? ArgumentException as error ->
            Result.Error $"Custom mutation batch could not be instrumented safely: {error.Message}"

let buildCustomMutationBatchUntilCompiles (solutionRoot: string) (workFolder: string) (solutionDir: string) (testProject: string) (timeoutSeconds: int) (batchFiles: MutationBatchFile list) (collector: TimingCollector) : Result<CustomMutationBuildState, string> =
    buildCustomMutationBatchUntilCompilesWith buildMutationBatch solutionRoot workFolder solutionDir testProject timeoutSeconds batchFiles collector

let buildFinalCustomMutationBatchWith (buildBatch: string -> string -> int -> TimingCollector -> MutationBatchBuildResult) (solutionRoot: string) (workFolder: string) (solutionDir: string) (testProject: string) (timeoutSeconds: int) (originalBatchFiles: MutationBatchFile list) (collector: TimingCollector) (buildState: CustomMutationBuildState) : Result<CustomMutationBuildState, string> =
    if not buildState.RequiresFinalBuild || List.isEmpty buildState.ActiveBatchFiles then
        Result.Ok { buildState with RequiresFinalBuild = false }
    else
        let _, _, buildResult =
            buildCustomMutationAttemptWith buildBatch solutionRoot workFolder solutionDir testProject timeoutSeconds originalBatchFiles buildState.ActiveBatchFiles collector

        match buildResult.Failure with
        | None -> Result.Ok { buildState with RequiresFinalBuild = false }
        | Some outcome ->
            let output = capturedBuildOutput buildResult
            Result.Error $"Final custom survivor batch build failed ({outcome}); no custom mutation tests were run.{Environment.NewLine}{output}"

let buildFinalCustomMutationBatch (solutionRoot: string) (workFolder: string) (solutionDir: string) (testProject: string) (timeoutSeconds: int) (originalBatchFiles: MutationBatchFile list) (collector: TimingCollector) (buildState: CustomMutationBuildState) : Result<CustomMutationBuildState, string> =
    buildFinalCustomMutationBatchWith buildMutationBatch solutionRoot workFolder solutionDir testProject timeoutSeconds originalBatchFiles collector buildState

let private categoryWorkspaceFolderName category =
    let environmentVariableName = getMutationSelectorEnvironmentVariable category
    let categoryName = environmentVariableName.Substring("SABOTA_".Length)
    $"category-{categoryName}"
            
let runMutationAnalysis workspace :Result<RunResult,MultiError> =
    let collector = createCollector ()
    let overallSw = Stopwatch.StartNew()

    // Time file discovery
    let discoverSw = Stopwatch.StartNew()
    let files = discoverFiles workspace.Target |> List.sort
    stopAndRecord collector "file discovery" discoverSw |> ignore
    let allowedBuiltInCategories = workspace.Config.Categories
    let allowedCustomMutations = workspace.Config.CustomMutations
    let solutionSourceFiles = discoverFiles (Directories [ workspace.Config.SolutionRoot ])
    let unionCaseFiles = List.append files solutionSourceFiles |> List.distinct
    let discoveredUnionCases = discoverUnionCases unionCaseFiles

    // Discover candidates once and retain their original source for instrumentation and reporting.
    let mutationScanSw = Stopwatch.StartNew()
    let discoveries = discoverMutationFilesWithUnionCases allowedCustomMutations discoveredUnionCases files allowedBuiltInCategories
    let summary = summarizeMutationFiles files discoveries
    let categoryDiscoveries = partitionMutationFilesByCategory discoveries
    stopAndRecord collector "mutation discovery" mutationScanSw |> ignore

    printColor ConsoleColor.Gray "**************************************************"
    printColor ConsoleColor.Cyan $"  Discovered {summary.TotalMutations} candidates across {summary.TotalFiles} files..."
    categoryDiscoveries
    |> List.iter (fun categoryDiscovery ->
        let candidateCount = categoryDiscovery.Files |> List.sumBy (fun file -> file.Candidates.Length)
        printColor ConsoleColor.Gray $"    {string categoryDiscovery.Category,-20} {candidateCount}"
    )
    printColor ConsoleColor.Gray "**************************************************"

    // Progress tracking across all mutations
    let mutable testsCompleted = 0
    let mutable totalTestTime = TimeSpan.Zero
    let totalTests = summary.TotalMutations

    let outcomeLabel (outcome : TestRunnerOutcome) : string * ConsoleColor =
        match outcome with
        | TestRunnerOutcome.BuildFailed -> "BUILD FAILED", ConsoleColor.DarkGray
        | TestRunnerOutcome.BuildTimedOut -> "BUILD TIMED OUT", ConsoleColor.Yellow
        | TestRunnerOutcome.TestsFailed -> "KILLED", ConsoleColor.DarkGreen
        | TestRunnerOutcome.TestsPassed -> "SURVIVED", ConsoleColor.Red
        | TestRunnerOutcome.TestsTimedOut -> "TIMED OUT", ConsoleColor.Yellow

    let formatTime (totalSeconds : double) : string =
        let secs = int64 totalSeconds
        let h = secs / 3600L
        let m = (secs % 3600L) / 60L
        let s = secs % 60L
        match h, m, s with
        | 0L, 0L, _ -> $"{s}s"
        | 0L, _, _ -> $"{m}m {s}s"
        | _, _, _ -> $"{h}h {m}m {s}s"

    let printProgressPrefix (line : int, kind : string) =
        testsCompleted <- testsCompleted + 1
        let prefix = $"  [{testsCompleted}/{totalTests}] ln. {line,-3} testing {kind,-20} -> "
        Console.Write prefix

    let printProgressSuffix (outcome : TestRunnerOutcome, testSw : Stopwatch) =
        totalTestTime <- totalTestTime + testSw.Elapsed
        let label, color = outcomeLabel outcome
        let avgSeconds = totalTestTime.TotalSeconds / double testsCompleted
        let remaining = totalTests - testsCompleted

        let etaSeconds =
            if remaining > 0 then
                avgSeconds * double remaining
            else
                0.0
        let lastSeconds = testSw.Elapsed.TotalSeconds
        Console.ForegroundColor <- color
        Console.Write label
        Console.ResetColor()
        printfn $" | Last: {formatTime lastSeconds} | Avg: {formatTime avgSeconds} | ETA: {formatTime etaSeconds}"

    let runCategoryBatch (categoryDiscovery: MutationCategoryDiscovery) =
        let categoryFolder = Path.Combine(workspace.Folder, categoryWorkspaceFolderName categoryDiscovery.Category)
        let selectorEnvironmentVariable = getMutationSelectorEnvironmentVariable categoryDiscovery.Category

        try
            let categoryWorktree = prepareCategoryWorktree workspace categoryFolder
            let batchFiles = assignRuntimeIndices categoryDiscovery.Files

            printColor ConsoleColor.Cyan $"Preparing isolated batch for category {categoryDiscovery.Category}"

            let buildStateResult =
                match categoryDiscovery.Category with
                | MutationCategory.Custom _ ->
                    buildCustomMutationBatchUntilCompiles workspace.Config.SolutionRoot categoryWorktree.Folder categoryWorktree.SolutionDir categoryWorktree.TestProject workspace.Config.TimeoutSeconds batchFiles collector
                    |> Result.bind (buildFinalCustomMutationBatch workspace.Config.SolutionRoot categoryWorktree.Folder categoryWorktree.SolutionDir categoryWorktree.TestProject workspace.Config.TimeoutSeconds batchFiles collector)
                    |> Result.mapError GenericError
                | _ ->
                    let instrumentSw = Stopwatch.StartNew()
                    batchFiles
                    |> List.iter (fun batchFile ->
                        let workFile = mapFileToWorkFolder batchFile.File workspace.Config.SolutionRoot categoryWorktree.SolutionDir
                        let workFileDirectory = Path.GetDirectoryName workFile
                        if not (String.IsNullOrEmpty workFileDirectory) then
                            Directory.CreateDirectory(workFileDirectory) |> ignore
                        File.WriteAllText(workFile, instrumentMutationFile batchFile))
                    stopAndRecord collector "instrument mutation batch" instrumentSw |> ignore

                    let buildResult = buildMutationBatch categoryWorktree.TestProject categoryWorktree.Folder workspace.Config.TimeoutSeconds collector
                    match buildResult.Failure with
                    | Some buildOutcome ->
                        let output = capturedBuildOutput buildResult
                        Result.Error (GenericError $"Instrumented mutation batch build failed for category '{categoryDiscovery.Category}' ({buildOutcome}); no candidate tests were run for this category.{Environment.NewLine}{output}")
                    | None ->
                        Result.Ok
                            { ActiveBatchFiles = batchFiles
                              FailedRuntimeIndexes = []
                              FailedResults = []
                              RequiresFinalBuild = false }

            match buildStateResult with
            | Result.Error error -> Result.Error error
            | Result.Ok buildState ->
                let testResults =
                    buildState.ActiveBatchFiles
                    |> List.collect (fun batchFile ->
                        batchFile.Candidates
                        |> List.map (fun indexedCandidate ->
                            let candidate = indexedCandidate.Candidate
                            printProgressPrefix (candidate.Range.StartLine, string candidate.Kind)

                            let testSw = Stopwatch.StartNew()
                            let testOutcome =
                                testMutationWithoutBuild categoryWorktree.TestProject categoryWorktree.Folder workspace.Config.TimeoutSeconds selectorEnvironmentVariable indexedCandidate.RuntimeIndex collector
                            testSw.Stop()

                            printProgressSuffix (testOutcome, testSw)
                            let outcome = mutationOutcomeFromTestRunnerOutcome candidate.SurvivorInterpretation testOutcome
                            createMutationResult candidate batchFile.Source outcome))

                Result.Ok(List.append buildState.FailedResults testResults)
        finally
            deleteWorkFolder categoryFolder

    let mutationResults =
        categoryDiscoveries
        |> List.fold (fun accumulatedResults categoryDiscovery ->
            match accumulatedResults with
            | Result.Error _ -> accumulatedResults
            | Result.Ok priorResults ->
                runCategoryBatch categoryDiscovery
                |> Result.map (fun categoryResults -> List.append priorResults categoryResults)
        ) (Result.Ok [])

    let executionTime = stopAndRecord collector "overall" overallSw

    deleteWorkFolder workspace.Folder

    // Print timing summary to console
    printSummary collector executionTime

    mutationResults
    |> Result.map (fun results ->
        { runResult = results
          executionTime = executionTime })
    