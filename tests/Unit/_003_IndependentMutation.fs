module Tests._003_IndependentMutation

open System
open System.Diagnostics
open System.IO
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Text
open Sabota.MutationTypes
open Sabota.Workspace
open Xunit
open Sabota.MutationCandidates
open Sabota.Mutator
open Sabota.MuationDefinitions
open Sabota.Visitor
open Sabota.Files
open TestApp

let findMutationCandidates = findMutationCandidates Map.empty Stub.AllMutationCategories

// --- createWorkFolder tests ---

[<Fact>]
let ``01. when work folder is created, directory exists with run and sabota in path`` () =
    // Act
    let workFolder = createWorkFolder ()
    try
        // Assert
        workFolder
        |> TestApp.Assert_Directory_Exists
        |> TestApp.Assert_String_Contains "run-"
        |> TestApp.Assert_String_Contains "sabota"
    finally
        deleteWorkFolder workFolder

[<Fact>]
let ``02. when work folder is created, parent sabota directory is created`` () =
    // Arrange
    let sabotaDir = TestApp.GetSabotaDir()

    // Act
    let workFolder = createWorkFolder ()
    try
        // Assert
        sabotaDir |> TestApp.Assert_Directory_Exists |> ignore
        Assert.StartsWith(sabotaDir, workFolder)
    finally
        deleteWorkFolder workFolder

// --- copyProjectToWorkFolder tests ---

[<Fact>]
let ``03. when project is copied to work folder, source files are present`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, "", [Stub.SourceFile1Name], [], baseDir)
    // Override the source file content
    File.WriteAllText(env.FileFs, "let x = 1")

    // Act
    let workFolder = createWorkFolder ()
    try
        let workProject = copyProjectToWorkFolder env.TestProject workFolder
        let workDir = defaultArg (Option.ofObj (Path.GetDirectoryName workProject)) ""
        let workSourceFile = Path.Combine(workDir, Stub.SourceFile1Name)

        // Assert
        workProject |> TestApp.Assert_File_Exists |> ignore
        workSourceFile |> TestApp.Assert_File_Exists |> ignore
        workSourceFile |> TestApp.Assert_FileContent_Equal "let x = 1" |> ignore
    finally
        deleteWorkFolder workFolder
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``04. when project is copied to work folder, file content is preserved`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, "", [Stub.SourceFile1Name], [], baseDir)
    let originalContent = "let a = true\nlet b = false"
    File.WriteAllText(env.FileFs, originalContent)

    // Act
    let workFolder = createWorkFolder ()
    try
        let workProject = copyProjectToWorkFolder env.TestProject workFolder
        let workDir = defaultArg (Option.ofObj (Path.GetDirectoryName workProject)) ""
        let workSourceFile = Path.Combine(workDir, Stub.SourceFile1Name)

        // Assert
        workSourceFile |> TestApp.Assert_FileContent_Equal originalContent |> ignore
    finally
        deleteWorkFolder workFolder
        TestApp.CleanSimulatedEnvironment baseDir

// --- mapFileToWorkFolder tests ---

[<Fact>]
let ``05. when source file path is mapped to work folder, filename is preserved`` () =
    // Arrange
    let sourceDir = @"C:\Projects\Sample1"
    let workDir = @"C:\Temp\sabota\run-123\Sample1"
    let originalFile = @"C:\Projects\Sample1\Source.fs"

    // Act
    mapFileToWorkFolder originalFile sourceDir workDir
    // Assert
    |> TestApp.Assert_String_Contains "Source.fs"

// --- deleteWorkFolder tests ---

[<Fact>]
let ``06. when work folder is deleted, directory is removed`` () =
    // Arrange
    let workFolder = createWorkFolder ()

    // Act
    deleteWorkFolder workFolder

    // Assert
    TestApp.Assert_Directory_NotExists workFolder

[<Fact>]
let ``07. when non-existent path is deleted, no error occurs`` () =
    // Act & Assert - should not throw
    deleteWorkFolder @"C:\NonExistent\Path"



// --- applyMutation tests ---

[<Fact>]
let ``08. when true to false mutation is applied, file contains false`` () =
    // Arrange
    let baseDir, filePath, enriched = TestApp.CreateMutationTestEnv("let flag = true", BuiltInMutation.TrueToFalse)

    try
        // Act
        applyMutation enriched

        // Assert
        filePath
        |> TestApp.Assert_FileContent_Contains "false"
        |> TestApp.Assert_FileContent_NotContains "true"
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``09. when false to true mutation is applied, file contains true`` () =
    // Arrange
    let baseDir, filePath, enriched = TestApp.CreateMutationTestEnv("let flag = false", BuiltInMutation.FalseToTrue)

    try
        // Act
        applyMutation enriched

        // Assert
        filePath
        |> TestApp.Assert_FileContent_Contains "true"
        |> TestApp.Assert_FileContent_NotContains "false"
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``10. when equality to inequality mutation is applied, operator changes`` () =
    // Arrange
    let baseDir, filePath, enriched = TestApp.CreateMutationTestEnv("let isEqual x y = x = y", BuiltInMutation.EqualityToInequality)

    try
        // Act
        applyMutation enriched

        // Assert
        filePath |> TestApp.Assert_FileContent_Contains "<>"
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``11. when mutation is applied, surrounding code is preserved`` () =
    // Arrange
    let source = """
    module TestModule
    let a = 1
    let flag = true
    let b = 2
    """
    let baseDir, filePath, enriched = TestApp.CreateMutationTestEnv(source, BuiltInMutation.TrueToFalse)

    try
        // Act
        applyMutation enriched

        // Assert
        filePath
        |> TestApp.Assert_FileContent_Contains "let a = 1"
        |> TestApp.Assert_FileContent_Contains "let b = 2"
        |> TestApp.Assert_FileContent_Contains "module TestModule"
    finally
        TestApp.CleanSimulatedEnvironment baseDir

// --- Independent mutation execution tests ---

[<Fact>]
let ``12. when multiple mutations are applied with restore, each changes the file independently`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, "", [Stub.TestFsName], [], baseDir)
    let originalContent = "let a = true\nlet b = false"
    File.WriteAllText(env.FileFs, originalContent)

    let parsed = TestApp.parseSource originalContent
    let candidates = findMutationCandidates env.FileFs parsed |> List.map (enrich Map.empty)

    // Act
    let workFolder = createWorkFolder ()
    try
        let workProject = copyProjectToWorkFolder env.TestProject workFolder
        let workDir = defaultArg (Option.ofObj (Path.GetDirectoryName workProject)) ""
        let workFile = mapFileToWorkFolder env.FileFs baseDir workDir

        for candidate in candidates do
            let workCandidate = { candidate with File = workFile }
            applyMutation workCandidate

            let mutatedContent = File.ReadAllText workFile
            Assert.NotEqual<string>(originalContent, mutatedContent)

            restoreFile env.FileFs workFile

        // Assert - work file restored to original
        workFile |> TestApp.Assert_FileContent_Equal originalContent |> ignore

        // Assert - original file untouched
        env.FileFs |> TestApp.Assert_FileContent_Equal originalContent |> ignore
    finally
        deleteWorkFolder workFolder
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``13. when two mutations run sequentially with restore, they do not interfere`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, "", [Stub.TestFsName], [], baseDir)
    let originalContent = "let a = true\nlet b = false"
    File.WriteAllText(env.FileFs, originalContent)

    let parsed = TestApp.parseSource originalContent
    let candidates = findMutationCandidates env.FileFs parsed |> List.map (enrich Map.empty)

    let trueToFalse = candidates |> List.find (fun c -> c.Kind = BuiltIn BuiltInMutation.TrueToFalse)
    let falseToTrue = candidates |> List.find (fun c -> c.Kind = BuiltIn BuiltInMutation.FalseToTrue)

    // Act
    let workFolder = createWorkFolder ()
    try
        let workProject = copyProjectToWorkFolder env.TestProject workFolder
        let workDir = defaultArg (Option.ofObj (Path.GetDirectoryName workProject)) ""
        let workFile = mapFileToWorkFolder env.FileFs baseDir workDir

        let workCandidate1 = { trueToFalse with File = workFile }
        applyMutation workCandidate1
        workFile |> TestApp.Assert_FileContent_Contains "false" |> ignore

        restoreFile env.FileFs workFile

        let workCandidate2 = { falseToTrue with File = workFile }
        applyMutation workCandidate2
        workFile |> TestApp.Assert_FileContent_Contains "true" |> ignore

        // Assert - original file untouched
        env.FileFs |> TestApp.Assert_FileContent_Equal originalContent |> ignore
    finally
        deleteWorkFolder workFolder
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``14. when full mutation cycle completes, original file is preserved`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, "", [Stub.TestFsName], [], baseDir)
    let originalContent = """
    module TestModule
    let isEqual x y = x = y
    let flag = true
    let check x =
        if x <> 0 then
            true
        else
            false
    """
    File.WriteAllText(env.FileFs, originalContent)

    let parsed = TestApp.parseSource originalContent
    let candidates = findMutationCandidates env.FileFs parsed |> List.map (enrich Map.empty)

    // Act
    let workFolder = createWorkFolder ()
    try
        let workProject = copyProjectToWorkFolder env.TestProject workFolder
        let workDir = defaultArg (Option.ofObj (Path.GetDirectoryName workProject)) ""
        let workFile = mapFileToWorkFolder env.FileFs baseDir workDir

        let mutationResults =
            candidates |> List.map (fun candidate ->
                let workCandidate = { candidate with File = workFile }
                applyMutation workCandidate
                let mutatedContent = File.ReadAllText workFile
                restoreFile env.FileFs workFile
                (candidate.Kind, mutatedContent)
            )

        // Assert - work file restored
        workFile |> TestApp.Assert_FileContent_Equal originalContent |> ignore

        // Assert - original file untouched
        env.FileFs |> TestApp.Assert_FileContent_Equal originalContent |> ignore

        Assert.Equal(candidates.Length, mutationResults.Length)
        for _kind, mutatedContent in mutationResults do
            Assert.NotEqual<string>(originalContent, mutatedContent)
    finally
        deleteWorkFolder workFolder
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``15. when each mutation is applied, only the target line changes`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, "", [Stub.TestFsName], [], baseDir)
    let originalContent = "let a = true\nlet b = 1 = 2"
    File.WriteAllText(env.FileFs, originalContent)

    let parsed = TestApp.parseSource originalContent
    let candidates = findMutationCandidates env.FileFs parsed |> List.map (enrich Map.empty)

    // Act
    let workFolder = createWorkFolder ()
    try
        let workProject = copyProjectToWorkFolder env.TestProject workFolder
        let workDir = defaultArg (Option.ofObj (Path.GetDirectoryName workProject)) ""
        let workFile = mapFileToWorkFolder env.FileFs baseDir workDir

        for candidate in candidates do
            let workCandidate = { candidate with File = workFile }
            applyMutation workCandidate
            let mutatedContent = File.ReadAllText workFile

            let originalLines = originalContent.Split('\n')
            let mutatedLines = mutatedContent.Split('\n')
            let changedLines =
                originalLines
                |> List.ofArray
                |> List.mapi (fun i line -> (i, line))
                |> List.filter (fun (i, line) ->
                    i < mutatedLines.Length && mutatedLines[i] <> line)

            Assert.Single changedLines |> ignore

            restoreFile env.FileFs workFile

        // Assert - work file restored
        workFile |> TestApp.Assert_FileContent_Equal originalContent |> ignore

        // Assert - original file untouched
        env.FileFs |> TestApp.Assert_FileContent_Equal originalContent |> ignore
    finally
        deleteWorkFolder workFolder
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``16. when multiple files are copied to work folder, each maintains distinct content`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let env = TestApp.CreateSimulatedEnvironment(Stub.TestProjectName, "", [Stub.SourceFile1Name; Stub.SourceFile2Name], [], baseDir)
    let content1 = "let a = true"
    let content2 = "let b = false"
    File.WriteAllText(env.Files[0], content1)
    File.WriteAllText(env.Files[1], content2)

    // Act
    let workFolder = createWorkFolder ()
    try
        let workProject = copyProjectToWorkFolder env.TestProject workFolder
        let workDir = defaultArg (Option.ofObj (Path.GetDirectoryName workProject)) ""

        let workFile1 = mapFileToWorkFolder env.Files[0] baseDir workDir
        let workFile2 = mapFileToWorkFolder env.Files[1] baseDir workDir

        // Assert - each file has correct content
        workFile1 |> TestApp.Assert_FileContent_Equal content1 |> ignore
        workFile2 |> TestApp.Assert_FileContent_Equal content2 |> ignore

        // Assert - work files are distinct paths
        Assert.True(workFile1 <> workFile2)

        // Assert - original files untouched
        env.Files[0] |> TestApp.Assert_FileContent_Equal content1 |> ignore
        env.Files[1] |> TestApp.Assert_FileContent_Equal content2 |> ignore
    finally
        deleteWorkFolder workFolder
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``17. when candidate is enriched, original and replacement are set from mutation kind`` () =
    // Arrange
    let baseDir, _filePath, enriched = TestApp.CreateMutationTestEnv("let flag = true", BuiltInMutation.TrueToFalse)

    try
        // Assert
        enriched
        |> TestApp.Assert_Enriched_Original "true"
        |> TestApp.Assert_Enriched_Replacement "false"
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``18. when candidate is enriched, metadata fields are preserved`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let filePath = Path.Combine(baseDir, Stub.CustomFsName)
    let source = "let isEqual x y = x = y"
    File.WriteAllText(filePath, source)

    try
        let parsed = TestApp.parseSource source
        let candidates = findMutationCandidates filePath parsed
        let candidate = candidates |> List.find (fun c -> c.Kind = BuiltIn BuiltInMutation.EqualityToInequality)

        // Act
        let enriched = enrich Map.empty candidate

        // Assert
        enriched |> TestApp.Assert_Enriched_Metadata_Preserved candidate
    finally
        TestApp.CleanSimulatedEnvironment baseDir

// --- ReturnListValueToEmpty mutation tests ---

[<Fact>]
let ``19. when ReturnListValueToEmpty mutation is applied, leading identifier is preserved`` () =
    // Regression test: the F# compiler range for ArrayOrListComputed in indexed access
    // may include a leading character before '[', causing the mutation to trim part of
    // the preceding identifier (e.g., "returnCollection[0]" -> "returnCollectio[]").
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let filePath = Path.Combine(baseDir, Stub.TestFsName)
    let source = """
    module TestModule
    let returnCollection = ["item1"; "item2"]
    let part = Some returnCollection[0]
    """
    File.WriteAllText(filePath, source)

    try
        let parsed = TestApp.parseSource source
        let candidates = findMutationCandidates filePath parsed
        let listToEmpty = candidates |> List.filter (fun c -> c.Kind = BuiltIn BuiltInMutation.ReturnListValueToEmpty)

        // Assert - at least one candidate exists
        Assert.True(listToEmpty.Length >= 1, "Expected at least one ReturnListValueToEmpty candidate")

        // Act & Assert - apply each and verify identifier is preserved
        for candidate in listToEmpty do
            let enriched = enrich Map.empty candidate
            applyMutation enriched
            filePath |> TestApp.Assert_FileContent_NotContains "returnCollectio[]" |> ignore
            File.WriteAllText(filePath, source)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``20. when ReturnListValueToEmpty mutation is applied on multiline source, leading identifier is preserved`` () =
    // Regression test: when the F# compiler range for ArrayOrListComputed spans
    // multiple lines, the mutation should still preserve the leading identifier
    // before the '[' bracket.
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let filePath = Path.Combine(baseDir, Stub.TestFsName)
    let source = """
    module TestModule
    let returnCollection = [
        "item1"
        "item2"
    ]
    let part = Some returnCollection[0]
    """
    File.WriteAllText(filePath, source)

    try
        let parsed = TestApp.parseSource source
        let candidates = findMutationCandidates filePath parsed
        let listToEmpty = candidates |> List.filter (fun c -> c.Kind = BuiltIn BuiltInMutation.ReturnListValueToEmpty)

        // Assert - at least one candidate exists
        Assert.True(listToEmpty.Length >= 1, "Expected at least one ReturnListValueToEmpty candidate")

        // Act & Assert - apply each and verify identifier is preserved
        for candidate in listToEmpty do
            let enriched = enrich Map.empty candidate
            applyMutation enriched
            filePath |> TestApp.Assert_FileContent_NotContains "returnCollectio[]" |> ignore
            File.WriteAllText(filePath, source)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

let private createBooleanCandidate (file: string) (source: string) (id: int) (mutation: BuiltInMutation) (original: string) (replacement: string) : MutationCandidate =
    let startOffset = source.IndexOf(original, StringComparison.Ordinal)
    if startOffset < 0 then
        invalidArg (nameof source) $"Could not find '{original}' in the source."

    let prefix = source.Substring(0, startOffset)
    let startLine = prefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
    let startColumn = startOffset - prefix.LastIndexOf('\n') - 1
    let range = Range.mkRange file (Position.mkPos startLine startColumn) (Position.mkPos startLine (startColumn + original.Length))

    { Id = id
      Kind = BuiltIn mutation
      File = file
      Range = range
      InstrumentationRange = None
      Original = original
      Replacement = replacement
      SurvivorInterpretation = "The tests did not detect the boolean mutation." }

let private createMutationBatchFile (file: string) (source: string) (allowedBuiltInCategories: MutationCategory list) =
    let candidates =
        TestApp.parseSource source
        |> Sabota.Visitor.findMutationCandidates Map.empty allowedBuiltInCategories file
        |> List.map (enrich Map.empty)

    assignRuntimeIndices [ { File = file; Source = source; Candidates = candidates } ]
    |> List.head

let private runFSharpScriptWithMutationIndex (scriptPath: string) (category: MutationCategory) (runtimeIndex: string option) =
    let startInfo = ProcessStartInfo()
    startInfo.FileName <- "dotnet"
    startInfo.ArgumentList.Add("fsi")
    startInfo.ArgumentList.Add("--quiet")
    startInfo.ArgumentList.Add("--exec")
    startInfo.ArgumentList.Add(scriptPath)
    startInfo.WorkingDirectory <- Path.GetDirectoryName scriptPath
    startInfo.UseShellExecute <- false
    startInfo.RedirectStandardOutput <- true
    startInfo.RedirectStandardError <- true

    let selectorEnvironmentVariable = getMutationSelectorEnvironmentVariable category
    match runtimeIndex with
    | Some index -> startInfo.Environment[selectorEnvironmentVariable] <- index
    | None -> startInfo.Environment.Remove(selectorEnvironmentVariable) |> ignore

    use fsiProcess = new Process()
    fsiProcess.StartInfo <- startInfo
    Assert.True(fsiProcess.Start(), "Expected F# Interactive to start.")
    let output = fsiProcess.StandardOutput.ReadToEnd()
    let error = fsiProcess.StandardError.ReadToEnd()
    fsiProcess.WaitForExit()

    Assert.True(fsiProcess.ExitCode = 0, $"F# Interactive failed: {error}\nScript:\n{File.ReadAllText scriptPath}")
    output.Trim()

[<Fact>]
let ``21. when candidates span files, runtime selectors are unique and reports keep original metadata`` () =
    // Arrange
    let firstFile = "first.fs"
    let firstSource = "let first = true\nlet second = false"
    let firstCandidates =
        [ createBooleanCandidate firstFile firstSource 1 BuiltInMutation.TrueToFalse "true" "false"
          createBooleanCandidate firstFile firstSource 2 BuiltInMutation.FalseToTrue "false" "true" ]
    let secondFile = "second.fs"
    let secondSource = "let third = true"
    let secondCandidate = createBooleanCandidate secondFile secondSource 1 BuiltInMutation.TrueToFalse "true" "false"
    let discoveries: MutationFileDiscovery list =
        [ { File = firstFile; Source = firstSource; Candidates = firstCandidates }
          { File = secondFile; Source = secondSource; Candidates = [ secondCandidate ] } ]

    // Act
    let batchFiles = assignRuntimeIndices discoveries
    let instrumentedFirst = instrumentMutationFile batchFiles[0]
    let instrumentedSecond = instrumentMutationFile batchFiles[1]

    // Assert
    let runtimeIndices = batchFiles |> List.collect _.Candidates |> List.map _.RuntimeIndex
    Assert.Equal<int list>([ 1; 2; 3 ], runtimeIndices)
    Assert.Contains("GetEnvironmentVariable(\"SABOTA_BOOLEAN\") = \"1\" then (false) else (true)", instrumentedFirst)
    Assert.Contains("GetEnvironmentVariable(\"SABOTA_BOOLEAN\") = \"2\" then (true) else (false)", instrumentedFirst)
    Assert.Contains("GetEnvironmentVariable(\"SABOTA_BOOLEAN\") = \"3\" then (false) else (true)", instrumentedSecond)

    let originalCandidate = batchFiles[0].Candidates[0].Candidate
    let result =
        createMutationResult originalCandidate firstSource
            { Status = MutationStatus.Survived
              Interpretation = originalCandidate.SurvivorInterpretation }
    Assert.Equal(originalCandidate.Id, result.MutationId)
    Assert.Equal(originalCandidate.Original, result.Original)
    Assert.Equal(originalCandidate.Replacement, result.Mutated)
    Assert.Contains("let first = true", result.PreviewOriginal)

[<Fact>]
let ``22. when candidate source ranges overlap, runtime instrumentation fails clearly`` () =
    // Arrange
    let file = "overlap.fs"
    let source = "let flag = true"
    let first = createBooleanCandidate file source 1 BuiltInMutation.TrueToFalse "true" "false"
    let second = createBooleanCandidate file source 2 BuiltInMutation.FalseToTrue "true" "false"
    let discoveries: MutationFileDiscovery list =
        [ { File = file; Source = source; Candidates = [ first; second ] } ]
    let batchFile =
        assignRuntimeIndices discoveries
        |> List.head

    // Act
    let error = Assert.Throws<ArgumentException>(fun () -> instrumentMutationFile batchFile |> ignore)

    // Assert
    Assert.Contains("overlap", error.Message)

[<Fact>]
let ``23. when Boolean candidates are discovered from source, their compiler ranges are instrumented`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let file = Path.Combine(baseDir, Stub.TestFsName)
    let source = "module TestModule\r\nlet first = true\r\nlet second = false"
    File.WriteAllText(file, source)

    try
        let candidates =
            TestApp.parseSource source
            |> findMutationCandidates file
            |> List.filter (fun candidate ->
                candidate.Kind = BuiltIn BuiltInMutation.TrueToFalse
                || candidate.Kind = BuiltIn BuiltInMutation.FalseToTrue)
            |> List.map (enrich Map.empty)
        let batchFile =
            assignRuntimeIndices [ { File = file; Source = source; Candidates = candidates } ]
            |> List.head

        // Act
        let instrumented = instrumentMutationFile batchFile

        // Assert
        Assert.Contains("then (false) else (true)", instrumented)
        Assert.Contains("then (true) else (false)", instrumented)

        let parsingOptions = { FSharpParsingOptions.Default with SourceFiles = [| file |] }
        let parseResult =
            FSharpChecker.Create().ParseFile(file, SourceText.ofString instrumented, parsingOptions)
            |> Async.RunSynchronously
        Assert.Empty(parseResult.Diagnostics)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``24. equality candidates guard whole comparisons and preserve original behavior for other selectors`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let scriptPath = Path.Combine(baseDir, "EqualitySelectors.fsx")
    let source =
        "let left x = x\n"
        + "let right y = y\n"
        + "let areEqual x y = (left x = right y)\n"
        + "let areNotEqual x y =\n    (left x\n     <>\n     right y)\n"
        + "let isEnabled = true\n"
        + "let isDisabled = false\n"

    try
        let batchFile = createMutationBatchFile scriptPath source [ MutationCategory.Equality ]
        Assert.Equal(2, batchFile.Candidates.Length)

        // Act
        let instrumented = instrumentMutationFile batchFile
        let script = instrumented + "\nprintfn \"%b,%b\" (areEqual 1 1) (areNotEqual 1 1)\n"
        File.WriteAllText(scriptPath, script)

        // Assert - both mutation directions use complete call comparisons.
        Assert.Contains("GetEnvironmentVariable(\"SABOTA_EQUALITY\")", instrumented)
        Assert.Contains("then (left x <> right y) else (left x = right y)", instrumented)
        let normalizedSource = System.Text.RegularExpressions.Regex.Replace(instrumented, @"\s+", " ")
        Assert.Contains("then (left x = right y) else (left x <> right y)", normalizedSource)
        Assert.Contains("left x\n", instrumented)
        Assert.Equal("false,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Equality (Some "1"))
        Assert.Equal("true,true", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Equality (Some "2"))
        Assert.Equal("true,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Equality None)
        Assert.Equal("true,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Equality (Some "999"))
        Assert.Equal("true,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Boolean (Some "1"))
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``25. overlapping equality instrumentation spans fail clearly`` () =
    let file = "overlapping-equality.fs"
    let source = "let compare x y = x = y"
    let equalityCandidate =
        TestApp.parseSource source
        |> findMutationCandidates file
        |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.EqualityToInequality)
        |> enrich Map.empty
    let comparisonRange =
        equalityCandidate.InstrumentationRange
        |> Option.defaultWith (fun () -> failwith "Expected an equality instrumentation range.")
    let conflictingCandidate =
        { equalityCandidate with
            Id = equalityCandidate.Id + 1
            Kind = BuiltIn BuiltInMutation.EqualityToInequality
            Range = comparisonRange
            InstrumentationRange = None
            Original = "x = y"
            Replacement = "true" }
    let batchFile =
        assignRuntimeIndices
            [ { File = file
                Source = source
                Candidates = [ equalityCandidate; conflictingCandidate ] } ]
        |> List.head

    let error = Assert.Throws<ArgumentException>(fun () -> instrumentMutationFile batchFile |> ignore)

    Assert.Contains("overlap", error.Message)

[<Fact>]
let ``32. nested Conditional selectors change only their selected operator and preserve short-circuiting`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let scriptPath = Path.Combine(baseDir, "ConditionalSelectors.fsx")
    let source =
        "let nested left middle right = left && (middle || right)\n"
        + "let mutable evaluations = 0\n"
        + "let mark value = evaluations <- evaluations + 1; value\n"
        + "let shortCircuit left = left && (false || mark true)\n"
        + "let evaluationCount () = evaluations\n"

    try
        let batchFile = createMutationBatchFile scriptPath source [ MutationCategory.Conditional ]
        Assert.Equal(4, batchFile.Candidates.Length)

        let instrumented = instrumentMutationFile batchFile
        let script =
            instrumented
            + "\nprintfn \"%b,%b,%b,%b,%d\" (nested true true false) (nested false false true) (nested true false true) (shortCircuit false) (evaluationCount ())\n"
        File.WriteAllText(scriptPath, script)

        let runtimeIndex line mutationKind =
            batchFile.Candidates
            |> List.find (fun indexed ->
                indexed.Candidate.Kind = BuiltIn mutationKind
                && indexed.Candidate.Range.StartLine = line)
            |> fun indexed -> string indexed.RuntimeIndex

        Assert.Equal("true,false,true,false,0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Conditional None)
        Assert.Equal("true,false,true,false,0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Conditional (Some "999"))
        Assert.Equal("true,true,true,false,0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Conditional (Some(runtimeIndex 1 BuiltInMutation.AndToOr)))
        Assert.Equal("false,false,false,false,0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Conditional (Some(runtimeIndex 1 BuiltInMutation.OrToAnd)))
        Assert.Equal("true,false,true,true,1", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Conditional (Some(runtimeIndex 4 BuiltInMutation.AndToOr)))
        Assert.Equal("true,false,true,false,0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Conditional (Some(runtimeIndex 4 BuiltInMutation.OrToAnd)))

        let candidate =
            batchFile.Candidates
            |> List.find (fun indexed -> indexed.Candidate.Kind = BuiltIn BuiltInMutation.AndToOr)
            |> _.Candidate
        let result =
            createMutationResult candidate source
                { Status = Killed
                  Interpretation = candidate.SurvivorInterpretation }

        Assert.Equal("&&", result.Original)
        Assert.Equal("||", result.Mutated)
        Assert.DoesNotContain("SABOTA_", result.PreviewOriginal)
        Assert.DoesNotContain("SABOTA_", result.PreviewMutated)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``33. qualified Conditional operator functions receive matching function replacements`` () =
    let file = "qualified-conditional.fs"
    let source = "let qualified left right = LanguagePrimitives.op_BooleanAnd(left, right)"
    let batchFile = createMutationBatchFile file source [ MutationCategory.Conditional ]

    Assert.Single(batchFile.Candidates) |> ignore

    let instrumented = instrumentMutationFile batchFile

    Assert.Contains("LanguagePrimitives.op_BooleanAnd", instrumented)
    Assert.Contains("Operators.op_BooleanOr", instrumented)

[<Fact>]
let ``26. discovered candidates are partitioned by category without changing their source metadata`` () =
    let file = "category-partition.fs"
    let source = "let enabled = true\nlet disabled = false\nlet equal = 1 = 1"
    let candidates: MutationCandidate list =
        TestApp.parseSource source
        |> findMutationCandidates file
        |> List.map (enrich Map.empty)
    let discoveries: MutationFileDiscovery list =
        [ { File = file; Source = source; Candidates = candidates }
          { File = "empty.fs"; Source = "let value = 42"; Candidates = [] } ]

    let categoryDiscoveries = partitionMutationFilesByCategory discoveries

    Assert.Equal(2, categoryDiscoveries.Length)

    let booleanDiscovery =
        categoryDiscoveries
        |> List.find (fun categoryDiscovery -> categoryDiscovery.Category = MutationCategory.Boolean)
    let equalityDiscovery =
        categoryDiscoveries
        |> List.find (fun categoryDiscovery -> categoryDiscovery.Category = MutationCategory.Equality)

    let assertOriginalCandidates (categoryDiscovery: MutationCategoryDiscovery) (expectedCandidates: MutationCandidate list) =
        Assert.Equal(1, categoryDiscovery.Files.Length)
        let fileDiscovery = List.head categoryDiscovery.Files
        Assert.Equal(file, fileDiscovery.File)
        Assert.Equal(source, fileDiscovery.Source)
        Assert.Equal<MutationCandidate list>(expectedCandidates, fileDiscovery.Candidates)

    candidates
    |> List.filter (fun candidate -> getCategory candidate.Kind = MutationCategory.Boolean)
    |> assertOriginalCandidates booleanDiscovery

    candidates
    |> List.filter (fun candidate -> getCategory candidate.Kind = MutationCategory.Equality)
    |> assertOriginalCandidates equalityDiscovery

[<Fact>]
let ``27. categories build in isolated batches and select their own runtime indices`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let solutionRoot = Path.Combine(baseDir, "Product")
    let testProjectDirectory = Path.Combine(baseDir, "ProductTests")
    Directory.CreateDirectory(solutionRoot) |> ignore
    Directory.CreateDirectory(testProjectDirectory) |> ignore

    let sourceFile = Path.Combine(solutionRoot, "Product.fs")
    let projectFile = Path.Combine(solutionRoot, "Product.fsproj")
    let testProject = Path.Combine(testProjectDirectory, "ProductTests.fsproj")

    let productProject =
        String.concat Environment.NewLine
            [ "<Project Sdk=\"Microsoft.NET.Sdk\">"
              "  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>"
              "  <ItemGroup><Compile Include=\"Product.fs\" /></ItemGroup>"
              "</Project>" ]
    File.WriteAllText(projectFile, productProject)
    File.WriteAllText(sourceFile, String.concat Environment.NewLine [
        "module Product"
        ""
        "let enabled = true"
        "let disabled = false"
        "let equal = 42 = 42"
        "let greater left right = left > right"
        "let greaterOrEqual left right = left >= right"
        "let less left right = left < right"
        "let lessOrEqual left right = left <= right"
        "let calculate left middle right = left + middle * right"
        "let conjunction left right = left && right"
        "let disjunction left right = left || right"
        "let nestedOption value = Some (Some value)"
        "let returnValues value = [value]"
        "let controlFlow value = if value then 1 else 0"
        "let negatedControlFlow value = if not value then 1 else 0"
    ])

    let testProjectDefinition =
        String.concat Environment.NewLine
            [ "<Project Sdk=\"Microsoft.NET.Sdk\">"
              "  <PropertyGroup>"
              "    <TargetFramework>net10.0</TargetFramework>"
              "    <IsPackable>false</IsPackable>"
              "    <IsTestProject>true</IsTestProject>"
              "  </PropertyGroup>"
              "  <ItemGroup>"
              "    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.11.0\" />"
              "    <PackageReference Include=\"xunit\" Version=\"2.9.3\" />"
              "    <PackageReference Include=\"xunit.runner.visualstudio\" Version=\"4.0.0\" />"
              "  </ItemGroup>"
              "  <ItemGroup>"
              "    <ProjectReference Include=\"../Product/Product.fsproj\" />"
              "    <Compile Include=\"Tests.fs\" />"
              "  </ItemGroup>"
              "</Project>" ]
    File.WriteAllText(testProject, testProjectDefinition)
    File.WriteAllText(Path.Combine(testProjectDirectory, "Tests.fs"), String.concat Environment.NewLine [
        "module ProductTests"
        ""
        "open Xunit"
        ""
        "[<Fact>]"
        "let ``enabled starts true`` () = Assert.True(Product.enabled)"
        ""
        "[<Fact>]"
        "let ``disabled starts false`` () = Assert.False(Product.disabled)"
        ""
        "[<Fact>]"
        "let ``equal values compare equal`` () = Assert.True(Product.equal)"
        ""
        "[<Fact>]"
        "let ``strict greater excludes equality`` () = Assert.False(Product.greater 1 1)"
        ""
        "[<Fact>]"
        "let ``greater or equal includes equality`` () = Assert.True(Product.greaterOrEqual 1 1)"
        ""
        "[<Fact>]"
        "let ``strict less excludes equality`` () = Assert.False(Product.less 1 1)"
        ""
        "[<Fact>]"
        "let ``less or equal includes equality`` () = Assert.True(Product.lessOrEqual 1 1)"
        ""
        "[<Fact>]"
        "let ``arithmetic calculation preserves precedence`` () = Assert.Equal(14, Product.calculate 2 3 4)"
        ""
        "[<Fact>]"
        "let ``logical conjunction preserves false result`` () = Assert.False(Product.conjunction true false)"
        ""
        "[<Fact>]"
        "let ``logical disjunction preserves true result`` () = Assert.True(Product.disjunction false true)"
        ""
        "[<Fact>]"
        "let ``nested option preserves its payload`` () = Assert.Equal(Some (Some 1), Product.nestedOption 1)"
        ""
        "[<Fact>]"
        "let ``list return preserves its values`` () = Assert.Equal<int list>([1], Product.returnValues 1)"
        ""
        "[<Fact>]"
        "let ``condition selects then branch`` () = Assert.Equal(1, Product.controlFlow true)"
        ""
        "[<Fact>]"
        "let ``negated condition selects else branch`` () = Assert.Equal(0, Product.negatedControlFlow true)"
        ""
        "[<Fact>]"
        "let ``greater comparison distinguishes direction`` () = Assert.True(Product.greater 2 1)"
        ""
        "[<Fact>]"
        "let ``greater comparison rejects reverse direction`` () = Assert.False(Product.greater 1 2)"
        ""
        "[<Fact>]"
        "let ``less comparison distinguishes direction`` () = Assert.True(Product.less 1 2)"
        ""
        "[<Fact>]"
        "let ``less comparison rejects reverse direction`` () = Assert.False(Product.less 2 1)"
    ])

    let config: ConfigDefaults =
        { TestProject = testProject
          SolutionRoot = solutionRoot
          TimeoutSeconds = 120
          File = Some sourceFile
          Directory = None
          Categories = [ MutationCategory.Boolean; MutationCategory.Equality ]
          CustomMutations = Map.empty }

    try
        let workspace =
            match createWorkspace config with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the test workspace: {error}"

        let originalOutput = Console.Out
        use capturedOutput = new StringWriter()

        let result =
            try
                Console.SetOut(capturedOutput)
                runMutationAnalysis workspace
            finally
                Console.SetOut(originalOutput)

        match result with
        | Result.Error error -> Assert.Fail($"Category mutation analysis failed: {error}")
        | Result.Ok runResult ->
            Assert.Equal(3, runResult.runResult.Length)
            Assert.All(runResult.runResult, fun mutation -> Assert.Equal(Killed, mutation.Outcome.Status))

        let buildCount =
            System.Text.RegularExpressions.Regex.Matches(capturedOutput.ToString(), "Building instrumented test project:").Count
        Assert.Equal(2, buildCount)
        Assert.Contains("category-BOOLEAN", capturedOutput.ToString())
        Assert.Contains("category-EQUALITY", capturedOutput.ToString())
        Assert.DoesNotContain("category-1", capturedOutput.ToString())

        let relationalWorkspace =
            match createWorkspace { config with Categories = [ MutationCategory.RelationalBoundary ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the RelationalBoundary workspace: {error}"

        let relationalOutput = new StringWriter()
        let relationalResult =
            try
                Console.SetOut(relationalOutput)
                runMutationAnalysis relationalWorkspace
            finally
                Console.SetOut(originalOutput)

        match relationalResult with
        | Result.Error error -> Assert.Fail($"RelationalBoundary mutation analysis failed: {error}")
        | Result.Ok runResult ->
            Assert.Equal(4, runResult.runResult.Length)
            Assert.All(runResult.runResult, fun mutation -> Assert.Equal(Killed, mutation.Outcome.Status))

            let originalAndReplacement =
                runResult.runResult
                |> List.map (fun mutation -> mutation.Original, mutation.Mutated)
                |> Set.ofList

            Assert.Equal<Set<string * string>>(
                set [ ">", ">="; ">=", ">"; "<", "<="; "<=", "<" ],
                originalAndReplacement)
            Assert.All(runResult.runResult, fun mutation ->
                Assert.DoesNotContain("SABOTA_", mutation.PreviewOriginal)
                Assert.DoesNotContain("SABOTA_", mutation.PreviewMutated))

        let relationalBuildCount =
            System.Text.RegularExpressions.Regex.Matches(relationalOutput.ToString(), "Building instrumented test project:").Count
        Assert.Equal(1, relationalBuildCount)

        let relationalReversalWorkspace =
            match createWorkspace { config with Categories = [ MutationCategory.RelationalReversal ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the RelationalReversal workspace: {error}"

        let relationalReversalOutput = new StringWriter()
        let relationalReversalResult =
            try
                Console.SetOut(relationalReversalOutput)
                runMutationAnalysis relationalReversalWorkspace
            finally
                Console.SetOut(originalOutput)

        match relationalReversalResult with
        | Result.Error error -> Assert.Fail($"RelationalReversal mutation analysis failed: {error}")
        | Result.Ok runResult ->
            Assert.Equal(4, runResult.runResult.Length)
            Assert.All(runResult.runResult, fun mutation -> Assert.Equal(Killed, mutation.Outcome.Status))

            let originalAndReplacement =
                runResult.runResult
                |> List.map (fun mutation -> mutation.Original, mutation.Mutated)
                |> Set.ofList

            Assert.Equal<Set<string * string>>(
                set [ ">", "<"; ">", "<="; "<", ">"; "<", ">=" ],
                originalAndReplacement)
            Assert.All(runResult.runResult, fun mutation ->
                Assert.DoesNotContain("SABOTA_", mutation.PreviewOriginal)
                Assert.DoesNotContain("SABOTA_", mutation.PreviewMutated))

        let relationalReversalBuildCount =
            System.Text.RegularExpressions.Regex.Matches(relationalReversalOutput.ToString(), "Building instrumented test project:").Count
        Assert.Equal(1, relationalReversalBuildCount)

        let arithmeticWorkspace =
            match createWorkspace { config with Categories = [ MutationCategory.Arithmetic ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the Arithmetic workspace: {error}"

        let arithmeticOutput = new StringWriter()
        let arithmeticResult =
            try
                Console.SetOut(arithmeticOutput)
                runMutationAnalysis arithmeticWorkspace
            finally
                Console.SetOut(originalOutput)

        match arithmeticResult with
        | Result.Error error -> Assert.Fail($"Arithmetic mutation analysis failed: {error}")
        | Result.Ok runResult ->
            Assert.Equal(2, runResult.runResult.Length)
            Assert.All(runResult.runResult, fun mutation -> Assert.Equal(Killed, mutation.Outcome.Status))

            let originalAndReplacement =
                runResult.runResult
                |> List.map (fun mutation -> mutation.Original, mutation.Mutated)
                |> Set.ofList

            Assert.Equal<Set<string * string>>(set [ "+", "-"; "*", "/" ], originalAndReplacement)

        let arithmeticBuildCount =
            System.Text.RegularExpressions.Regex.Matches(arithmeticOutput.ToString(), "Building instrumented test project:").Count
        Assert.Equal(1, arithmeticBuildCount)

        let conditionalWorkspace =
            match createWorkspace { config with Categories = [ MutationCategory.Conditional ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the Conditional workspace: {error}"

        let conditionalOutput = new StringWriter()
        let conditionalResult =
            try
                Console.SetOut(conditionalOutput)
                runMutationAnalysis conditionalWorkspace
            finally
                Console.SetOut(originalOutput)

        match conditionalResult with
        | Result.Error error -> Assert.Fail($"Conditional mutation analysis failed: {error}")
        | Result.Ok runResult ->
            Assert.Equal(2, runResult.runResult.Length)
            Assert.All(runResult.runResult, fun mutation -> Assert.Equal(Killed, mutation.Outcome.Status))

            let originalAndReplacement =
                runResult.runResult
                |> List.map (fun mutation -> mutation.Original, mutation.Mutated)
                |> Set.ofList

            Assert.Equal<Set<string * string>>(set [ "&&", "||"; "||", "&&" ], originalAndReplacement)
            Assert.All(runResult.runResult, fun mutation ->
                Assert.DoesNotContain("SABOTA_", mutation.PreviewOriginal)
                Assert.DoesNotContain("SABOTA_", mutation.PreviewMutated))

        let conditionalBuildCount =
            System.Text.RegularExpressions.Regex.Matches(conditionalOutput.ToString(), "Building instrumented test project:").Count
        Assert.Equal(1, conditionalBuildCount)

        let optionWorkspace =
            match createWorkspace { config with Categories = [ MutationCategory.Option ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the Option workspace: {error}"

        let optionOutput = new StringWriter()
        let optionResult =
            try
                Console.SetOut(optionOutput)
                runMutationAnalysis optionWorkspace
            finally
                Console.SetOut(originalOutput)

        match optionResult with
        | Result.Error error -> Assert.Fail($"Option mutation analysis failed: {error}")
        | Result.Ok runResult ->
            Assert.Equal(2, runResult.runResult.Length)
            Assert.All(runResult.runResult, fun mutation -> Assert.Equal(Killed, mutation.Outcome.Status))
            Assert.All(runResult.runResult, fun mutation ->
                Assert.Equal("Some", mutation.Original)
                Assert.Equal("None", mutation.Mutated)
                Assert.DoesNotContain("SABOTA_", mutation.PreviewOriginal)
                Assert.DoesNotContain("SABOTA_", mutation.PreviewMutated))

        let optionBuildCount =
            System.Text.RegularExpressions.Regex.Matches(optionOutput.ToString(), "Building instrumented test project:").Count
        Assert.Equal(1, optionBuildCount)

        let returnListWorkspace =
            match createWorkspace { config with Categories = [ MutationCategory.ReturnListValue ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the ReturnListValue workspace: {error}"

        let returnListOutput = new StringWriter()
        let returnListResult =
            try
                Console.SetOut(returnListOutput)
                runMutationAnalysis returnListWorkspace
            finally
                Console.SetOut(originalOutput)

        match returnListResult with
        | Result.Error error -> Assert.Fail($"ReturnListValue mutation analysis failed: {error}")
        | Result.Ok runResult ->
            let mutation = Assert.Single(runResult.runResult)
            Assert.Equal(Killed, mutation.Outcome.Status)
            Assert.Equal(BuiltIn BuiltInMutation.ReturnListValueToEmpty, mutation.MutationType)
            Assert.Equal(1, mutation.MutationId)
            Assert.Equal(14, mutation.Range.StartLine)
            Assert.Equal("[...]", mutation.Original)
            Assert.Equal("[]", mutation.Mutated)
            Assert.Contains("let returnValues value = [value]", mutation.PreviewOriginal)
            Assert.Contains("<span class=\"mutation-highlight\">[]</span>", mutation.PreviewMutated)
            Assert.DoesNotContain("SABOTA_", mutation.PreviewOriginal)
            Assert.DoesNotContain("SABOTA_", mutation.PreviewMutated)

        let returnListBuildCount =
            System.Text.RegularExpressions.Regex.Matches(returnListOutput.ToString(), "Building instrumented test project:").Count
        Assert.Equal(1, returnListBuildCount)

        let controlFlowWorkspace =
            match createWorkspace { config with Categories = [ MutationCategory.ControlFlow ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the ControlFlow workspace: {error}"

        let controlFlowOutput = new StringWriter()
        let controlFlowResult =
            try
                Console.SetOut(controlFlowOutput)
                runMutationAnalysis controlFlowWorkspace
            finally
                Console.SetOut(originalOutput)

        match controlFlowResult with
        | Result.Error error -> Assert.Fail($"ControlFlow mutation analysis failed: {error}")
        | Result.Ok runResult ->
            Assert.Equal(2, runResult.runResult.Length)
            Assert.All(runResult.runResult, fun mutation -> Assert.Equal(Killed, mutation.Outcome.Status))

            let conditionMutation =
                runResult.runResult
                |> List.find (fun mutation -> mutation.MutationType = BuiltIn BuiltInMutation.ConditionToNotCondition)
            let notConditionMutation =
                runResult.runResult
                |> List.find (fun mutation -> mutation.MutationType = BuiltIn BuiltInMutation.NotConditionToCondition)

            Assert.Equal(15, conditionMutation.Range.StartLine)
            Assert.Equal("if condition then", conditionMutation.Original)
            Assert.Equal("if not condition then", conditionMutation.Mutated)
            Assert.Contains("let controlFlow value = if value then 1 else 0", conditionMutation.PreviewOriginal)
            Assert.Contains("<span class=\"mutation-highlight\">not</span> (value)", conditionMutation.PreviewMutated)

            Assert.Equal(16, notConditionMutation.Range.StartLine)
            Assert.Equal("if not condition then", notConditionMutation.Original)
            Assert.Equal("if condition then", notConditionMutation.Mutated)
            Assert.Contains("let negatedControlFlow value = if not value then 1 else 0", notConditionMutation.PreviewOriginal)
            Assert.Contains("<span class=\"mutation-highlight\">value</span>", notConditionMutation.PreviewMutated)
            Assert.All(runResult.runResult, fun mutation ->
                Assert.DoesNotContain("SABOTA_", mutation.PreviewOriginal)
                Assert.DoesNotContain("SABOTA_", mutation.PreviewMutated))

        let controlFlowBuildCount =
            System.Text.RegularExpressions.Regex.Matches(controlFlowOutput.ToString(), "Building instrumented test project:").Count
        Assert.Equal(1, controlFlowBuildCount)

        let invalidProductProject =
            productProject.Replace(
                "</Project>",
                "  <ItemGroup><Compile Include=\"Missing.fs\" /></ItemGroup>\n</Project>")
        File.WriteAllText(projectFile, invalidProductProject)

        let failingWorkspace =
            match createWorkspace { config with Categories = [ MutationCategory.ReturnListValue ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the failing test workspace: {error}"

        let failureOutput = new StringWriter()
        let failureResult =
            try
                Console.SetOut(failureOutput)
                runMutationAnalysis failingWorkspace
            finally
                Console.SetOut(originalOutput)

        match failureResult with
        | Result.Error error -> Assert.Contains("ReturnListValue", sprintf "%A" error)
        | Result.Ok _ -> Assert.Fail("Expected the invalid category build to fail.")

        Assert.DoesNotContain(" testing ", failureOutput.ToString())
        let failedBuildCount =
            System.Text.RegularExpressions.Regex.Matches(failureOutput.ToString(), "Building instrumented test project:").Count
        Assert.Equal(1, failedBuildCount)

        let failingControlFlowWorkspace =
            match createWorkspace { config with Categories = [ MutationCategory.ControlFlow ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the failing ControlFlow workspace: {error}"

        let controlFlowFailureOutput = new StringWriter()
        let controlFlowFailureResult =
            try
                Console.SetOut(controlFlowFailureOutput)
                runMutationAnalysis failingControlFlowWorkspace
            finally
                Console.SetOut(originalOutput)

        match controlFlowFailureResult with
        | Result.Error error -> Assert.Contains("ControlFlow", sprintf "%A" error)
        | Result.Ok _ -> Assert.Fail("Expected the invalid ControlFlow category build to fail.")

        Assert.DoesNotContain(" testing ", controlFlowFailureOutput.ToString())
        let failedControlFlowBuildCount =
            System.Text.RegularExpressions.Regex.Matches(controlFlowFailureOutput.ToString(), "Building instrumented test project:").Count
        Assert.Equal(1, failedControlFlowBuildCount)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``28. RelationalBoundary selectors change only their comparison and preserve report metadata`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let scriptPath = Path.Combine(baseDir, "RelationalBoundarySelectors.fsx")
    let source =
        "let greater left right = left > right\n"
        + "let greaterOrEqual left right = left >= right\n"
        + "let less left right = left < right\n"
        + "let lessOrEqual left right = left <= right\n"

    try
        let batchFile = createMutationBatchFile scriptPath source [ MutationCategory.RelationalBoundary ]
        Assert.Equal(4, batchFile.Candidates.Length)

        let instrumented = instrumentMutationFile batchFile
        let script = instrumented + "\nprintfn \"%b,%b,%b,%b\" (greater 1 1) (greaterOrEqual 1 1) (less 1 1) (lessOrEqual 1 1)\n"
        File.WriteAllText(scriptPath, script)

        let runtimeIndex mutationKind =
            batchFile.Candidates
            |> List.find (fun indexed -> indexed.Candidate.Kind = BuiltIn mutationKind)
            |> fun indexed -> string indexed.RuntimeIndex

        Assert.Equal("false,true,false,true", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalBoundary None)
        Assert.Equal("false,true,false,true", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalBoundary (Some "999"))
        Assert.Equal("true,true,false,true", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalBoundary (Some(runtimeIndex BuiltInMutation.GreaterToGreaterOrEqual)))
        Assert.Equal("false,false,false,true", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalBoundary (Some(runtimeIndex BuiltInMutation.GreaterOrEqualToGreater)))
        Assert.Equal("false,true,true,true", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalBoundary (Some(runtimeIndex BuiltInMutation.LessToLessOrEqual)))
        Assert.Equal("false,true,false,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalBoundary (Some(runtimeIndex BuiltInMutation.LessOrEqualToLess)))

        let greaterCandidate =
            batchFile.Candidates
            |> List.find (fun indexed -> indexed.Candidate.Kind = BuiltIn BuiltInMutation.GreaterToGreaterOrEqual)
            |> _.Candidate
        let result =
            createMutationResult greaterCandidate source
                { Status = Killed
                  Interpretation = greaterCandidate.SurvivorInterpretation }

        Assert.Equal(greaterCandidate.Id, result.MutationId)
        Assert.Equal(">", result.Original)
        Assert.Equal(">=", result.Mutated)
        Assert.Contains("let greater left right = left > right", result.PreviewOriginal)
        Assert.DoesNotContain("SABOTA_", result.PreviewOriginal)
        Assert.DoesNotContain("SABOTA_", result.PreviewMutated)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``29. RelationalReversal selectors choose one same-site alternative and preserve report metadata`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let scriptPath = Path.Combine(baseDir, "RelationalReversalSelectors.fsx")
    let source =
        "let greater left right = left > (\n"
        + "    right\n"
        + ")\n"
        + "let less left right = left < right\n"

    try
        let batchFile = createMutationBatchFile scriptPath source [ MutationCategory.RelationalReversal ]
        Assert.Equal(4, batchFile.Candidates.Length)

        let instrumented = instrumentMutationFile batchFile
        let script =
            instrumented
            + "\nprintfn \"%b,%b,%b,%b,%b,%b\" (greater 2 1) (greater 1 1) (greater 1 2) (less 1 2) (less 1 1) (less 2 1)\n"
        File.WriteAllText(scriptPath, script)

        let runtimeIndex mutationKind =
            batchFile.Candidates
            |> List.find (fun indexed -> indexed.Candidate.Kind = BuiltIn mutationKind)
            |> fun indexed -> string indexed.RuntimeIndex

        Assert.Equal("true,false,false,true,false,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalReversal None)
        Assert.Equal("true,false,false,true,false,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalReversal (Some "999"))
        Assert.Equal("false,false,true,true,false,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalReversal (Some(runtimeIndex BuiltInMutation.GreaterToLess)))
        Assert.Equal("false,true,true,true,false,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalReversal (Some(runtimeIndex BuiltInMutation.GreaterToLessOrEqual)))
        Assert.Equal("true,false,false,false,false,true", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalReversal (Some(runtimeIndex BuiltInMutation.LessToGreater)))
        Assert.Equal("true,false,false,false,true,true", runFSharpScriptWithMutationIndex scriptPath MutationCategory.RelationalReversal (Some(runtimeIndex BuiltInMutation.LessToGreaterOrEqual)))

        let greaterCandidate =
            batchFile.Candidates
            |> List.find (fun indexed -> indexed.Candidate.Kind = BuiltIn BuiltInMutation.GreaterToLess)
            |> _.Candidate
        let result =
            createMutationResult greaterCandidate source
                { Status = Killed
                  Interpretation = greaterCandidate.SurvivorInterpretation }

        Assert.Equal(greaterCandidate.Id, result.MutationId)
        Assert.Equal(">", result.Original)
        Assert.Equal("<", result.Mutated)
        Assert.Contains("let greater left right = left > (", result.PreviewOriginal)
        Assert.DoesNotContain("SABOTA_", result.PreviewOriginal)
        Assert.DoesNotContain("SABOTA_", result.PreviewMutated)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``30. nested Arithmetic selectors change only their selected operator`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let scriptPath = Path.Combine(baseDir, "ArithmeticSelectors.fsx")
    let source =
        "let calculate left middle right =\n"
        + "    left + (\n"
        + "        middle * right\n"
        + "    )\n"
        + "let subtract left right = left - right\n"
        + "let divide left right = left / right\n"

    try
        let batchFile = createMutationBatchFile scriptPath source [ MutationCategory.Arithmetic ]
        Assert.Equal(4, batchFile.Candidates.Length)

        let instrumented = instrumentMutationFile batchFile
        let script = instrumented + "\nprintfn \"%d,%d,%d\" (calculate 2 3 4) (subtract 2 1) (divide 8 2)\n"
        File.WriteAllText(scriptPath, script)

        let runtimeIndex line mutationKind =
            batchFile.Candidates
            |> List.find (fun indexed ->
                indexed.Candidate.Kind = BuiltIn mutationKind
                && indexed.Candidate.Range.StartLine = line)
            |> fun indexed -> string indexed.RuntimeIndex

        Assert.Equal("14,1,4", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Arithmetic None)
        Assert.Equal("14,1,4", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Arithmetic (Some "999"))
        Assert.Equal("-10,1,4", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Arithmetic (Some(runtimeIndex 2 BuiltInMutation.PlusToMinus)))
        Assert.Equal("2,1,4", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Arithmetic (Some(runtimeIndex 3 BuiltInMutation.TimesToDivide)))
        Assert.Equal("14,3,4", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Arithmetic (Some(runtimeIndex 5 BuiltInMutation.MinusToPlus)))
        Assert.Equal("14,1,16", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Arithmetic (Some(runtimeIndex 6 BuiltInMutation.DivideToTimes)))

        let originalCandidate =
            batchFile.Candidates
            |> List.find (fun indexed ->
                indexed.Candidate.Kind = BuiltIn BuiltInMutation.PlusToMinus
                && indexed.Candidate.Range.StartLine = 2)
            |> _.Candidate
        let result =
            createMutationResult originalCandidate source
                { Status = Killed
                  Interpretation = originalCandidate.SurvivorInterpretation }

        Assert.Equal("+", result.Original)
        Assert.Equal("-", result.Mutated)
        Assert.DoesNotContain("SABOTA_", result.PreviewOriginal)
        Assert.DoesNotContain("SABOTA_", result.PreviewMutated)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``31. crossing Arithmetic instrumentation spans fail clearly`` () =
    let file = "crossing-arithmetic.fs"
    let source = "let calculate x y z = x + y * z"
    let candidates =
        TestApp.parseSource source
        |> findMutationCandidates file
        |> List.map (enrich Map.empty)

    let withInstrumentationRange (candidate: MutationCandidate) startColumn endColumn : MutationCandidate =
        { candidate with
            InstrumentationRange = Some(Range.mkRange file (Position.mkPos 1 startColumn) (Position.mkPos 1 endColumn)) }

    let plusCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.PlusToMinus)
    let timesCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.TimesToDivide)
    let discoveries: MutationFileDiscovery list =
        [ { File = file
            Source = source
            Candidates =
                [ withInstrumentationRange plusCandidate 23 29
                  withInstrumentationRange timesCandidate 27 31 ] } ]
    let batchFile = assignRuntimeIndices discoveries |> List.head

    let error = Assert.Throws<ArgumentException>(fun () -> instrumentMutationFile batchFile |> ignore)

    Assert.Contains("overlap", error.Message)

[<Fact>]
let ``34. crossing Conditional instrumentation spans fail clearly`` () =
    let file = "crossing-conditional.fs"
    let source = "let combine left middle right = left && middle || right"
    let candidates =
        TestApp.parseSource source
        |> findMutationCandidates file
        |> List.map (enrich Map.empty)

    let andCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.AndToOr)
    let orCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.OrToAnd)
    let andStart = source.IndexOf("&&", StringComparison.Ordinal)
    let orStart = source.IndexOf("||", StringComparison.Ordinal)
    let withInstrumentationRange (candidate: MutationCandidate) startOffset endOffset : MutationCandidate =
        { candidate with
            InstrumentationRange = Some(Range.mkRange file (Position.mkPos 1 startOffset) (Position.mkPos 1 endOffset)) }

    let discoveries: MutationFileDiscovery list =
        [ { File = file
            Source = source
            Candidates =
                [ withInstrumentationRange andCandidate andStart (orStart + 1)
                  withInstrumentationRange orCandidate (andStart + 1) source.Length ] } ]
    let batchFile = assignRuntimeIndices discoveries |> List.head

    let error = Assert.Throws<ArgumentException>(fun () -> instrumentMutationFile batchFile |> ignore)

    Assert.Contains("Conditional", error.Message)
    Assert.Contains("overlap", error.Message)

[<Fact>]
let ``35. nested Option selectors change only their selected Some construction`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let scriptPath = Path.Combine(baseDir, "OptionSelectors.fsx")
    let source =
        "let mutable evaluations = 0\n"
        + "let mark value = evaluations <- evaluations + 1; value\n"
        + "let nested value = Some (Some (mark value))\n"

    try
        let batchFile = createMutationBatchFile scriptPath source [ MutationCategory.Option ]
        Assert.Equal(2, batchFile.Candidates.Length)

        let indexedCandidates = batchFile.Candidates |> List.sortBy (fun indexed -> indexed.Candidate.Range.EndColumn - indexed.Candidate.Range.StartColumn)
        let innerCandidate = List.head indexedCandidates
        let outerCandidate = List.last indexedCandidates
        let instrumented = instrumentMutationFile batchFile
        File.WriteAllText(scriptPath, instrumented + "\nprintfn \"%A,%d\" (nested 1) evaluations\n")

        Assert.Equal("Some (Some 1),1", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Option None)
        Assert.Equal("Some (Some 1),1", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Option (Some "999"))
        Assert.Equal("None,0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Option (Some(string outerCandidate.RuntimeIndex)))
        Assert.Equal("Some None,0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Option (Some(string innerCandidate.RuntimeIndex)))
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``36. nested ReturnListValue selectors change only their selected list expression`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let scriptPath = Path.Combine(baseDir, "ReturnListValueSelectors.fsx")
    let source =
        "let mutable evaluations = 0\n"
        + "let values = seq { evaluations <- evaluations + 1; yield 1; yield 2 }\n"
        + "let nested values = [ for _ in seq { yield 0 } do yield [ for item in values do yield item ] ]\n"
        + "printfn \"%A,%d\" (nested values) evaluations\n"

    try
        let batchFile = createMutationBatchFile scriptPath source [ MutationCategory.ReturnListValue ]
        Assert.Equal(2, batchFile.Candidates.Length)

        let indexedCandidates =
            batchFile.Candidates
            |> List.sortBy (fun indexed -> indexed.Candidate.Range.EndColumn - indexed.Candidate.Range.StartColumn)
        let innerCandidate = List.head indexedCandidates
        let outerCandidate = List.last indexedCandidates
        let instrumented = instrumentMutationFile batchFile
        File.WriteAllText(scriptPath, instrumented)

        Assert.Equal("[[1; 2]],1", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ReturnListValue None)
        Assert.Equal("[[1; 2]],1", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ReturnListValue (Some "999"))
        Assert.Equal("[],0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ReturnListValue (Some(string outerCandidate.RuntimeIndex)))
        Assert.Equal("[[]],0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ReturnListValue (Some(string innerCandidate.RuntimeIndex)))
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``37. nested ControlFlow selectors change only their selected conditions`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let scriptPath = Path.Combine(baseDir, "ControlFlowSelectors.fsx")
    let source =
        "let mutable evaluations = 0\n"
        + "let mark value = evaluations <- evaluations + 1; value\n"
        + "let nested outer inner =\n"
        + "    if (if mark outer then mark inner else false) then 1 else 0\n"
        + "let negated value =\n"
        + "    if not (mark value) then 1 else 0\n"
        + "let observeNested outer inner =\n"
        + "    evaluations <- 0\n"
        + "    let result = nested outer inner\n"
        + "    result, evaluations\n"
        + "let observeNegated value =\n"
        + "    evaluations <- 0\n"
        + "    let result = negated value\n"
        + "    result, evaluations\n"

    try
        let batchFile = createMutationBatchFile scriptPath source [ MutationCategory.ControlFlow ]
        Assert.Equal(3, batchFile.Candidates.Length)

        let nestedCandidates =
            batchFile.Candidates
            |> List.filter (fun indexed -> indexed.Candidate.Range.StartLine = 4)
        let outerCandidate =
            nestedCandidates
            |> List.maxBy (fun indexed -> indexed.Candidate.Range.EndColumn - indexed.Candidate.Range.StartColumn)
        let innerCandidate =
            nestedCandidates
            |> List.minBy (fun indexed -> indexed.Candidate.Range.EndColumn - indexed.Candidate.Range.StartColumn)
        let notCandidate =
            batchFile.Candidates
            |> List.find (fun indexed -> indexed.Candidate.Kind = BuiltIn BuiltInMutation.NotConditionToCondition)

        let instrumented = instrumentMutationFile batchFile
        File.WriteAllText(
            scriptPath,
            instrumented
            + "\nprintfn \"%A,%A,%A,%A\" (observeNested false false) (observeNested true true) (observeNegated true) (observeNegated false)\n")

        Assert.Equal("(0, 1),(1, 2),(0, 1),(1, 1)", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ControlFlow None)
        Assert.Equal("(0, 1),(1, 2),(0, 1),(1, 1)", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ControlFlow (Some "999"))
        Assert.Equal("(1, 1),(0, 2),(0, 1),(1, 1)", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ControlFlow (Some(string outerCandidate.RuntimeIndex)))
        Assert.Equal("(0, 2),(0, 1),(0, 1),(1, 1)", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ControlFlow (Some(string innerCandidate.RuntimeIndex)))
        Assert.Equal("(0, 1),(1, 2),(1, 1),(0, 1)", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ControlFlow (Some(string notCandidate.RuntimeIndex)))
    finally
        TestApp.CleanSimulatedEnvironment baseDir
