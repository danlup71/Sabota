module Sabota.Workspace

open System
open System.Diagnostics
open System.IO
open System.Xml.Linq
open Sabota.Args
open Sabota.Files
open Sabota.MultiError
open Sabota.MutationTypes
open Sabota.Mutator
open Sabota.Performance
open Sabota.UnionDiscovery

/// Create a single work folder and copy the solution once for all files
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


let prepareWorkspace config : Result<Workspace,MultiError> =
    
    let target = deriveFileTarget config

    let workFolder = createWorkFolder ()
            
    let workSolutionDir = copySolutionToWorkFolder config.SolutionRoot workFolder

    let workTestPrj = copyProjectToWorkFolder config.TestProject workFolder

    fixProjectReferences config.TestProject workTestPrj config.SolutionRoot workFolder

    copyGlobalJson config.SolutionRoot workFolder

    build workTestPrj

    // Cache build artifacts after the initial successful build
    let workTestPrjDir =
        match Path.GetDirectoryName workTestPrj with
        | null -> Environment.CurrentDirectory
        | dir -> dir

    let testArtifactCache = Path.Combine(workFolder, ".cache-test-artifacts")
    let solutionArtifactCache = Path.Combine(workFolder, ".cache-solution-artifacts")

    cacheBuildArtifacts workTestPrjDir testArtifactCache
    cacheBuildArtifacts workSolutionDir solutionArtifactCache

    let ws : Workspace = 
        {
         Folder = workFolder
         SolutionDir = config.SolutionRoot
         TestProject = workTestPrj
         Config = config
         Target = target
         TestProjectArtifactsCache = Some testArtifactCache
         SolutionArtifactsCache = Some solutionArtifactCache
        }
        
    Result.Ok ws
    
let createWorkspace (config:ConfigDefaults) =

    let target = deriveFileTarget config

    validatePaths config.TestProject config.SolutionRoot target
    |> Result.bind (fun _ ->

        prepareWorkspace config
        |> Result.bind (fun ws ->
        
        Result.Ok {ws with Target = target}
    ))
            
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
    let batchFiles = assignRuntimeIndices discoveries
    stopAndRecord collector "mutation discovery" mutationScanSw |> ignore

    printColor ConsoleColor.Gray "**************************************************"
    printColor ConsoleColor.Cyan $"  Discovered {summary.TotalMutations} candidates across {summary.TotalFiles} files..."
    summary.Categories
    |> List.iter (fun c ->
        printColor ConsoleColor.Gray $"    {string c.Category,-20} {c.Count}"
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

    // Write every guarded candidate into the copied solution before compiling it.
    let instrumentSw = Stopwatch.StartNew()
    let workSolutionDir = Path.Combine(workspace.Folder, Path.GetFileName workspace.SolutionDir)
    batchFiles
    |> List.iter (fun batchFile ->
        if not (List.isEmpty batchFile.Candidates) then
            let workFile = mapFileToWorkFolder batchFile.File workspace.SolutionDir workSolutionDir
            let workFileDirectory = Path.GetDirectoryName workFile
            if not (String.IsNullOrEmpty workFileDirectory) then
                Directory.CreateDirectory(workFileDirectory) |> ignore
            File.WriteAllText(workFile, instrumentMutationFile batchFile)
    )
    stopAndRecord collector "instrument mutation batch" instrumentSw |> ignore

    let mutationResults =
        if summary.TotalMutations = 0 then
            Result.Ok []
        else
            match buildMutationBatch workspace.TestProject workspace.Folder workspace.Config.TimeoutSeconds collector with
            | Result.Error buildOutcome ->
                Result.Error (GenericError $"Instrumented mutation batch build failed ({buildOutcome}); no candidate tests were run.")
            | Result.Ok () ->
                let results =
                    batchFiles
                    |> List.collect (fun batchFile ->
                        batchFile.Candidates
                        |> List.map (fun indexedCandidate ->
                            let candidate = indexedCandidate.Candidate
                            printProgressPrefix (candidate.Range.StartLine, string candidate.Kind)

                            let testSw = Stopwatch.StartNew()
                            let testOutcome =
                                testMutationWithoutBuild workspace.TestProject workspace.Folder workspace.Config.TimeoutSeconds indexedCandidate.RuntimeIndex collector
                            testSw.Stop()

                            printProgressSuffix (testOutcome, testSw)
                            let outcome = mutationOutcomeFromTestRunnerOutcome candidate.SurvivorInterpretation testOutcome
                            createMutationResult candidate batchFile.Source outcome
                        ))

                Result.Ok results

    let executionTime = stopAndRecord collector "overall" overallSw

    deleteWorkFolder workspace.Folder

    // Print timing summary to console
    printSummary collector executionTime

    mutationResults
    |> Result.map (fun results ->
        { runResult = results
          executionTime = executionTime })
    