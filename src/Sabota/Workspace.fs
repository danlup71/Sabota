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

type MutationCategoryDiscovery =
    { Category: MutationCategory
      Files: MutationFileDiscovery list }

type private CategoryWorktree =
    { Folder: string
      SolutionDir: string
      TestProject: string }

let partitionMutationFilesByCategory (discoveries: MutationFileDiscovery list) : MutationCategoryDiscovery list =
    let categories =
        discoveries
        |> List.collect (fun discovery ->
            discovery.Candidates
            |> List.map (fun candidate -> getCategory candidate.Kind))
        |> List.distinct

    categories
    |> List.map (fun category ->
        let files =
            discoveries
            |> List.choose (fun discovery ->
                let candidates =
                    discovery.Candidates
                    |> List.filter (fun candidate -> getCategory candidate.Kind = category)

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

            let instrumentSw = Stopwatch.StartNew()
            batchFiles
            |> List.iter (fun batchFile ->
                let workFile = mapFileToWorkFolder batchFile.File workspace.Config.SolutionRoot categoryWorktree.SolutionDir
                let workFileDirectory = Path.GetDirectoryName workFile
                if not (String.IsNullOrEmpty workFileDirectory) then
                    Directory.CreateDirectory(workFileDirectory) |> ignore
                File.WriteAllText(workFile, instrumentMutationFile batchFile)
            )
            stopAndRecord collector "instrument mutation batch" instrumentSw |> ignore

            match buildMutationBatch categoryWorktree.TestProject categoryWorktree.Folder workspace.Config.TimeoutSeconds collector with
            | Result.Error buildOutcome ->
                Result.Error (GenericError $"Instrumented mutation batch build failed for category '{categoryDiscovery.Category}' ({buildOutcome}); no candidate tests were run for this category.")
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
                                testMutationWithoutBuild categoryWorktree.TestProject categoryWorktree.Folder workspace.Config.TimeoutSeconds selectorEnvironmentVariable indexedCandidate.RuntimeIndex collector
                            testSw.Stop()

                            printProgressSuffix (testOutcome, testSw)
                            let outcome = mutationOutcomeFromTestRunnerOutcome candidate.SurvivorInterpretation testOutcome
                            createMutationResult candidate batchFile.Source outcome
                        ))

                Result.Ok results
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
    