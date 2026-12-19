module Tests._003_IndependentMutation

open System
open System.Diagnostics
open System.IO
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Text
open Sabota.MutationTypes
open Sabota.Diagnostic
open Sabota.DiagnosticTypes
open Sabota.Discovery
open Sabota.Workspace
open Sabota.WorkspaceTypes
open Xunit
open Sabota.MutationCandidates
open Sabota.Mutator
open Sabota.MutatorTypes
open Sabota.Performance
open Sabota.MuationDefinitions
open Sabota.Visitor
open Sabota.CompilerDiagnostics
open Sabota.Files
open Sabota.FilesTypes
open Sabota.CompilerDiagnosticsTypes
open TestApp

// --- createWorkFolder tests ---

[<Fact>]
let ``01. when work folder is created, directory exists with run and sabota in path`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let fileSystem = ioMock.InMemoryFileSystem

    // Act
    let workFolder = createWorkFolderWithIO fileSystem.IO

    // Assert
    Assert.Contains("run-", workFolder)
    Assert.Contains("sabota", workFolder)
    Assert.True(fileSystem.IO.Directory.Exists workFolder)

[<Fact>]
let ``02. when work folder is created, parent sabota directory is created`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let fileSystem = ioMock.InMemoryFileSystem
    let sabotaDir = fileSystem.IO.Path.Combine (fileSystem.IO.Path.GetTempPath()) "sabota"

    // Act
    let workFolder = createWorkFolderWithIO fileSystem.IO

    // Assert
    Assert.True(fileSystem.IO.Directory.Exists sabotaDir)
    Assert.StartsWith(sabotaDir, workFolder)

// --- copyProjectToWorkFolder tests ---

[<Fact>]
let ``03. when project is copied to work folder, source files are present`` () =
    // Arrange
    let ioMock = IoMock.Create()
                 |> IoMock.InitializeSource Stub.TestProjectName Stub.SourceFile1Name
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent "let x = 1"

    // Act
    let workProject = copyProjectToWorkFolderWithIO ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestWorkFolder

    // Assert
    IoMock.Assert_Exist_Project workProject ioMock
    IoMock.Assert_Exist_File workProject Stub.SourceFile1Name ioMock

[<Fact>]
let ``04. when project is copied to work folder, file content is preserved`` () =
    // Arrange
    let originalContent = "let a = true\nlet b = false"
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName Stub.SourceFile1Name
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj Stub.TestProjectContent originalContent

    // Act
    let workProject = copyProjectToWorkFolderWithIO ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestWorkFolder

    // Assert
    IoMock.Assert_File_Content workProject Stub.SourceFile1Name originalContent ioMock

// --- mapFileToWorkFolder tests ---

[<Fact>]
let ``05. when source file path is mapped to work folder, filename is preserved`` () =
    // Arrange
    let originalFile = $"{Stub.TestSourceDirectory}\\{Stub.SourceFile1Name}"
    let expectedWorkFile = $"{Stub.TestWorkFolder}\\{Stub.SourceFile1Name}"

    // Act
    let workFile = mapFileToWorkFolder originalFile Stub.TestSourceDirectory Stub.TestWorkFolder

    // Assert
    Assert.Equal(expectedWorkFile, workFile)

// --- deleteWorkFolder tests ---

[<Fact>]
let ``06. when work folder is deleted, directory is removed`` () =
    // Arrange
    let ioMock = IoMock.Create()
                 |> IoMock.InitializeSource Stub.TestProjectName Stub.SourceFile1Name
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent "let value = 1"

    // Act
    deleteWorkFolderWithIO ioMock.InMemoryFileSystem.IO Stub.TestSourceDirectory

    // Assert
    IoMock.Assert_Not_Exist_Folder Stub.TestSourceDirectory ioMock

[<Fact>]
let ``07. when non-existent path is deleted, no error occurs`` () =
    // Arrange
    let ioMock = IoMock.Create()

    // Act & Assert - should not throw
    deleteWorkFolderWithIO ioMock.InMemoryFileSystem.IO Stub.TestWorkFolder

// --- applyMutation tests ---

[<Fact>]
let ``08. when true to false mutation is applied, file contains false`` () =
    // Arrange
    let source = "let flag = true"
    let ioMock = IoMock.Create()
                 |> IoMock.InitializeSource Stub.TestProjectName Stub.SourceFile1Name
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent source
                 
    let mutation = TestApp.GenerateMutation source ioMock.File (BuiltIn BuiltInMutation.TrueToFalse)

    // Act
    applyMutationWithIO ioMock.InMemoryFileSystem.IO mutation

    // Assert
    IoMock.Assert_File_Content ioMock.Project Stub.SourceFile1Name "let flag = false" ioMock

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
    let candidates = Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories env.FileFs parsed |> List.map (enrich Map.empty)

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
    let candidates = Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories env.FileFs parsed |> List.map (enrich Map.empty)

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
    let candidates = Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories env.FileFs parsed |> List.map (enrich Map.empty)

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
    let candidates = Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories env.FileFs parsed |> List.map (enrich Map.empty)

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
        let candidates = Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories filePath parsed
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
        let candidates = Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories filePath parsed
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
        let candidates = Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories filePath parsed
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

let private createBooleanCandidate (file: string) (source: string) (id: int) (mutation: BuiltInMutation) (original: string) (replacement: string) :
    Mutation =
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
      MutationSiteRange = None
      CustomMatchClauseContext = None
      CustomUnionTypeName = None
      Original = original
      Replacement = replacement
      SurvivorInterpretation = "The tests did not detect the boolean mutation." }

let private createCustomCandidate (file: string) (source: string) (id: int) (name: string) (original: string) (replacement: string) :
    Mutation =
    let startOffset = source.IndexOf(original, StringComparison.Ordinal)
    if startOffset < 0 then
        invalidArg (nameof source) $"Could not find '{original}' in the source."

    let prefix = source.Substring(0, startOffset)
    let startLine = prefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
    let startColumn = startOffset - prefix.LastIndexOf('\n') - 1
    let range = Range.mkRange file (Position.mkPos startLine startColumn) (Position.mkPos startLine (startColumn + original.Length))

    { Id = id
      Kind = MutationKind.Custom name
      File = file
      Range = range
      MutationSiteRange = None
      CustomMatchClauseContext = None
      CustomUnionTypeName = Some "Product.Choice"
      Original = original
      Replacement = replacement
      SurvivorInterpretation = "The tests did not detect the custom mutation." }

let private createCustomMatchSiteCandidate (file: string) (source: string) (id: int) (name: string) (original: string) (replacement: string) :
    Mutation =
    let candidate = createCustomCandidate file source id name original replacement
    let line = source.Split('\n')[candidate.Range.StartLine - 1]
    let resultStartColumn =
        let arrowOffset = line.IndexOf("->", candidate.Range.EndColumn, StringComparison.Ordinal)
        if arrowOffset < 0 then
            invalidArg (nameof source) "The custom match site has no clause arrow."

        let mutable column = arrowOffset + 2
        while column < line.Length && Char.IsWhiteSpace line[column] do
            column <- column + 1
        column
    let resultRange =
        Range.mkRange
            file
            (Position.mkPos candidate.Range.StartLine resultStartColumn)
            (Position.mkPos candidate.Range.StartLine (line.TrimEnd('\r').Length))

    { candidate with
        CustomMatchClauseContext =
            Some
                { PatternRange = candidate.Range
                  ResultRange = resultRange
                  CasePatternRange = candidate.Range
                  GuardRange = None
                  IsNullaryCase = true
                  PayloadPatternCount = 0 } }

let private createMutationBatchFile (file: string) (source: string) (allowedBuiltInCategories: MutationCategory list) =
    let candidates =
        if List.contains MutationCategory.Arithmetic allowedBuiltInCategories then
            File.WriteAllText(file, source)
            Sabota.Discovery.discoverMutationsForFile Map.empty file allowedBuiltInCategories
        else
            TestApp.parseSource source
            |> Sabota.Visitor.findMutationCandidates Map.empty allowedBuiltInCategories file
            |> List.map (enrich Map.empty)

    assignActivationIds [ { File = file; Source = source; Candidates = candidates } ]
    |> List.head

let private createArithmeticCandidateWithSiteRange (file: string) (source: string) (id: int) (startOffset: int) (endOffset: int) :
    Mutation =
    let range =
        Range.mkRange
            file
            (Position.mkPos 1 startOffset)
            (Position.mkPos 1 endOffset)
    let original = source.Substring(startOffset, endOffset - startOffset)

    { Id = id
      Kind = BuiltIn BuiltInMutation.PlusToMinus
      File = file
      Range = range
      MutationSiteRange = Some range
      CustomMatchClauseContext = None
      CustomUnionTypeName = None
      Original = original
      Replacement = $"mutated-{id}"
      SurvivorInterpretation = "The tests did not detect the arithmetic mutation." }

let private createArithmeticBatchFile (file: string) (source: string) (ranges: (int * int * int) list) =
    let candidates =
        ranges
        |> List.map (fun (id, startOffset, endOffset) ->
            createArithmeticCandidateWithSiteRange file source id startOffset endOffset)

    assignActivationIds [ { File = file; Source = source; Candidates = candidates } ]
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

    let selectorEnvironmentVariable = getMutationSelectorEnvironmentVariableName category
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
    let discoveries: SourceFileWithDiscoveredCandidates list =
        [ { File = firstFile; Source = firstSource; Candidates = firstCandidates }
          { File = secondFile; Source = secondSource; Candidates = [ secondCandidate ] } ]

    // Act
    let batchFiles = assignActivationIds discoveries
    let rewrittenFirst = applyBuiltInMutations batchFiles[0]
    let rewrittenSecond = applyBuiltInMutations batchFiles[1]

    // Assert
    let runtimeIndices = batchFiles |> List.collect _.Candidates |> List.map _.ActivationId
    Assert.Equal<int list>([ 1; 2; 3 ], runtimeIndices)
    Assert.Contains("GetEnvironmentVariable(\"SABOTA_BOOLEAN\") = \"1\" then (false) else (true)", rewrittenFirst)
    Assert.Contains("GetEnvironmentVariable(\"SABOTA_BOOLEAN\") = \"2\" then (true) else (false)", rewrittenFirst)
    Assert.Contains("GetEnvironmentVariable(\"SABOTA_BOOLEAN\") = \"3\" then (false) else (true)", rewrittenSecond)

    let originalCandidate = batchFiles[0].Candidates[0].Candidate
    let result =
        Sabota.Report.createMutationResult originalCandidate firstSource
            { Status = MutationStatus.Survived
              Interpretation = originalCandidate.SurvivorInterpretation }
    Assert.Equal(originalCandidate.Id, result.MutationId)
    Assert.Equal(originalCandidate.Original, result.Original)
    Assert.Equal(originalCandidate.Replacement, result.Mutated)
    Assert.Contains("let first = true", result.PreviewOriginal)

[<Fact>]
let ``22. when candidate source ranges overlap, mutation rewrites fail clearly`` () =
    // Arrange
    let file = "overlap.fs"
    let source = "let flag = true"
    let first = createBooleanCandidate file source 1 BuiltInMutation.TrueToFalse "true" "false"
    let second = createBooleanCandidate file source 2 BuiltInMutation.FalseToTrue "true" "false"
    let discoveries: SourceFileWithDiscoveredCandidates list =
        [ { File = file; Source = source; Candidates = [ first; second ] } ]
    let batchFile =
        assignActivationIds discoveries
        |> List.head

    // Act
    let error = Assert.Throws<ArgumentException>(fun () -> applyBuiltInMutations batchFile |> ignore)

    // Assert
    Assert.Contains("overlap", error.Message)

[<Fact>]
let ``nested-site mutation rejects crossing ranges separated by a nested range`` () =
    let file = "crossing-nested-sites.fs"
    let source = "abcdefghijklmnop"
    let batchFile = createArithmeticBatchFile file source [ (1, 0, 10); (2, 2, 3); (3, 5, 12) ]

    let error = Assert.Throws<ArgumentException>(fun () -> applyBuiltInMutations batchFile |> ignore)

    Assert.Contains("1 and 3", error.Message)
    Assert.Contains(file, error.Message)

[<Fact>]
let ``nested-site mutation rejects identical ranges`` () =
    let file = "identical-nested-sites.fs"
    let source = "abcdefgh"
    let batchFile = createArithmeticBatchFile file source [ (7, 1, 5); (9, 1, 5) ]

    let error = Assert.Throws<ArgumentException>(fun () -> applyBuiltInMutations batchFile |> ignore)

    Assert.Contains("7 and 9", error.Message)
    Assert.Contains(file, error.Message)

[<Fact>]
let ``nested-site mutation allows nested shared boundaries and disjoint ranges`` () =
    let file = "valid-nested-sites.fs"
    let source = "abcdefghijklmnopqrst"
    let batchFile =
        createArithmeticBatchFile file source
            [ (1, 0, 12)
              (2, 0, 9)
              (3, 3, 9)
              (4, 3, 6)
              (5, 12, 15)
              (6, 16, 19) ]

    let rewrittenSource = applyBuiltInMutations batchFile

    for candidate in batchFile.Candidates do
        let expectedSelector =
            $"GetEnvironmentVariable(\"SABOTA_ARITHMETIC\") = \"{candidate.ActivationId}\""
        Assert.Contains(expectedSelector, rewrittenSource)

[<Fact>]
let ``nested-site mutation preserves exact output for nested and disjoint sites`` () =
    let file = "nested-disjoint-sites.fs"
    let source = "  aa+bb+cc  dd+ee  "
    let batchFile = createArithmeticBatchFile file source [ (1, 2, 10); (2, 5, 7); (3, 12, 17) ]

    let rewrittenSource = applyBuiltInMutations batchFile

    let expectedSource =
        "  (if System.Environment.GetEnvironmentVariable(\"SABOTA_ARITHMETIC\") = \"1\" then (mutated-1) else (aa+(if System.Environment.GetEnvironmentVariable(\"SABOTA_ARITHMETIC\") = \"2\" then (mutated-2) else (bb))+cc))  (if System.Environment.GetEnvironmentVariable(\"SABOTA_ARITHMETIC\") = \"3\" then (mutated-3) else (dd+ee))  "

    Assert.Equal(expectedSource, rewrittenSource)

[<Theory>]
[<InlineData("\n")>]
[<InlineData("\r\n")>]
let ``nested-site mutation preserves exact multiline output and source line endings`` (newline: string) =
    let file = "nested-multiline-sites.fs"
    let source = $"first +{newline}    second"
    let parentRange = Range.mkRange file (Position.mkPos 1 0) (Position.mkPos 2 10)
    let childRange = Range.mkRange file (Position.mkPos 2 4) (Position.mkPos 2 10)
    let createCandidate id range original replacement : Mutation =
        { Id = id
          Kind = BuiltIn BuiltInMutation.ReturnListValueToEmpty
          File = file
          Range = range
          MutationSiteRange = Some range
          CustomMatchClauseContext = None
          CustomUnionTypeName = None
          Original = original
          Replacement = replacement
          SurvivorInterpretation = "The tests did not detect the ReturnListValue mutation." }
    let batchFile =
        assignActivationIds
            [ { File = file
                Source = source
                Candidates =
                    [ createCandidate 1 parentRange source "mutated-1"
                      createCandidate 2 childRange "second" "mutated-2" ] } ]
        |> List.head

    let rewrittenSource = applyBuiltInMutations batchFile
    let selector = getMutationSelectorEnvironmentVariableName ReturnListValue
    let expectedSource =
        $"(if System.Environment.GetEnvironmentVariable(\"{selector}\") = \"1\" then{newline}    (mutated-1){newline} else{newline}    (first +{newline}        (if System.Environment.GetEnvironmentVariable(\"{selector}\") = \"2\" then (mutated-2) else (second))))"

    Assert.Equal(expectedSource, rewrittenSource)

[<Theory>]
[<InlineData("\n")>]
[<InlineData("\r\n")>]
let ``custom mutation preserves exact multiline alternatives and their source locations`` (newline: string) =
    let file = "custom-multiline-alternatives.fs"
    let source = $"alpha +{newline}    beta"
    let siteRange = Range.mkRange file (Position.mkPos 1 0) (Position.mkPos 2 8)
    let createCandidate id name replacement : Mutation =
        { Id = id
          Kind = MutationKind.Custom name
          File = file
          Range = siteRange
          MutationSiteRange = Some siteRange
          CustomMatchClauseContext = None
          CustomUnionTypeName = Some "Product.Choice"
          Original = source
          Replacement = replacement
          SurvivorInterpretation = "The tests did not detect the custom mutation." }
    let candidates =
        [ createCandidate 1 "AlphaToBeta" "beta"
          createCandidate 2 "BetaToGamma" "gamma" ]
    let batchFile = assignActivationIds [ { File = file; Source = source; Candidates = candidates } ] |> List.head

    let rewrittenFile = applyCustomMutations batchFile
    let selector = getMutationSelectorEnvironmentVariableName MutationCategory.Custom
    let expectedSource =
        $"(if System.Environment.GetEnvironmentVariable(\"{selector}\") = \"1\" then{newline}    (beta){newline} else if System.Environment.GetEnvironmentVariable(\"{selector}\") = \"2\" then{newline}    (gamma){newline} else{newline}    (alpha +{newline}        beta))"
    Assert.Equal(expectedSource, rewrittenFile.Source)
    Assert.Equal<int list>([ 1; 2 ], rewrittenFile.CandidateLocations |> List.map _.ActivationId)

    let error = Assert.Throws<ArgumentException>(fun () -> applyBuiltInMutations batchFile |> ignore)
    Assert.Contains("Custom", error.Message)
    Assert.Contains("applyCustomMutations", error.Message)

    let sourceMap = { File = file; RewrittenSource = rewrittenFile }
    for location in rewrittenFile.CandidateLocations do
        let generatedExpression = rewrittenFile.Source.Substring(location.StartOffset, location.EndOffset - location.StartOffset)
        let expectedReplacement = if location.ActivationId = 1 then "beta" else "gamma"
        Assert.Contains(expectedReplacement, generatedExpression)

        let prefix = rewrittenFile.Source.Substring(0, location.StartOffset)
        let line = prefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
        let column = location.StartOffset - prefix.LastIndexOf('\n')
        let diagnostic: CompilerDiagnostic =
            { FilePath = file
              StartLine = line
              StartColumn = column
              EndLine = None
              EndColumn = None
              Severity = "error"
              Code = "FS0001"
              Message = "Candidate branch has an incompatible type."
              RawText = "custom-multiline-alternatives.fs(1,1): error FS0001: Candidate branch has an incompatible type." }

        Assert.Equal(AttributedToCandidate location.ActivationId, attributeCompilerDiagnostic Environment.CurrentDirectory [ sourceMap ] diagnostic)

[<Fact>]
let ``23. when Boolean candidates are discovered from source, rewrite selectors are valid F#`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let file = Path.Combine(baseDir, Stub.TestFsName)
    let source = "module TestModule\r\nlet first = true\r\nlet second = false"
    File.WriteAllText(file, source)

    try
        let candidates =
            TestApp.parseSource source
            |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories file
            |> List.filter (fun candidate ->
                candidate.Kind = BuiltIn BuiltInMutation.TrueToFalse
                || candidate.Kind = BuiltIn BuiltInMutation.FalseToTrue)
            |> List.map (enrich Map.empty)
        let batchFile =
            assignActivationIds [ { File = file; Source = source; Candidates = candidates } ]
            |> List.head

        // Act
        let rewrittenSource = applyBuiltInMutations batchFile

        // Assert
        Assert.Contains("then (false) else (true)", rewrittenSource)
        Assert.Contains("then (true) else (false)", rewrittenSource)

        let parsingOptions = { FSharpParsingOptions.Default with SourceFiles = [| file |] }
        let parseResult =
            FSharpChecker.Create().ParseFile(file, SourceText.ofString rewrittenSource, parsingOptions)
            |> Async.RunSynchronously
        Assert.Empty(parseResult.Diagnostics)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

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
        let rewrittenSource = applyBuiltInMutations batchFile
        let script = rewrittenSource + "\nprintfn \"%b,%b\" (areEqual 1 1) (areNotEqual 1 1)\n"
        File.WriteAllText(scriptPath, script)

        // Assert - both mutation directions use complete call comparisons.
        Assert.Contains("GetEnvironmentVariable(\"SABOTA_EQUALITY\")", rewrittenSource)
        Assert.Contains("then (left x <> right y) else (left x = right y)", rewrittenSource)
        let normalizedSource = System.Text.RegularExpressions.Regex.Replace(rewrittenSource, @"\s+", " ")
        Assert.Contains("then (left x = right y) else (left x <> right y)", normalizedSource)
        Assert.Contains("left x\n", rewrittenSource)
        Assert.Equal("false,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Equality (Some "1"))
        Assert.Equal("true,true", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Equality (Some "2"))
        Assert.Equal("true,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Equality None)
        Assert.Equal("true,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Equality (Some "999"))
        Assert.Equal("true,false", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Boolean (Some "1"))
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``25. overlapping equality mutation-site ranges fail clearly`` () =
    let file = "overlapping-equality.fs"
    let source = "let compare x y = x = y"
    let equalityCandidate =
        TestApp.parseSource source
        |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories file
        |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.EqualityToInequality)
        |> enrich Map.empty
    let comparisonRange =
        equalityCandidate.MutationSiteRange
        |> Option.defaultWith (fun () -> failwith "Expected an equality mutation-site range.")
    let conflictingCandidate =
        { equalityCandidate with
            Id = equalityCandidate.Id + 1
            Kind = BuiltIn BuiltInMutation.EqualityToInequality
            Range = comparisonRange
            MutationSiteRange = None
            CustomMatchClauseContext = None
            CustomUnionTypeName = None
            Original = "x = y"
            Replacement = "true" }
    let batchFile =
        assignActivationIds
            [ { File = file
                Source = source
                Candidates = [ equalityCandidate; conflictingCandidate ] } ]
        |> List.head

    let error = Assert.Throws<ArgumentException>(fun () -> applyBuiltInMutations batchFile |> ignore)

    Assert.Contains("overlap", error.Message)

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

        let rewrittenSource = applyBuiltInMutations batchFile
        let script =
            rewrittenSource
            + "\nprintfn \"%b,%b,%b,%b,%d\" (nested true true false) (nested false false true) (nested true false true) (shortCircuit false) (evaluationCount ())\n"
        File.WriteAllText(scriptPath, script)

        let runtimeIndex line mutationKind =
            batchFile.Candidates
            |> List.find (fun indexed ->
                indexed.Candidate.Kind = BuiltIn mutationKind
                && indexed.Candidate.Range.StartLine = line)
            |> fun indexed -> string indexed.ActivationId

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
            Sabota.Report.createMutationResult candidate source
                { Status = Killed
                  Interpretation = candidate.SurvivorInterpretation }

        Assert.Equal("&&", result.Original)
        Assert.Equal("||", result.Mutated)
        Assert.DoesNotContain("SABOTA_", result.PreviewOriginal)
        Assert.DoesNotContain("SABOTA_", result.PreviewMutated)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact(Skip="TOO slow")>]
let ``33. qualified Conditional operator functions receive matching function replacements`` () =
    let file = "qualified-conditional.fs"
    let source = "let qualified left right = LanguagePrimitives.op_BooleanAnd(left, right)"
    let batchFile = createMutationBatchFile file source [ MutationCategory.Conditional ]

    Assert.Single(batchFile.Candidates) |> ignore

    let rewrittenSource = applyBuiltInMutations batchFile

    Assert.Contains("LanguagePrimitives.op_BooleanAnd", rewrittenSource)
    Assert.Contains("Operators.op_BooleanOr", rewrittenSource)

[<Fact>]
let ``26. discovered candidates are partitioned by category without changing their source metadata`` () =
    let file = "category-partition.fs"
    let source = "let enabled = true\nlet disabled = false\nlet equal = 1 = 1"
    let candidates: Mutation list =
        TestApp.parseSource source
        |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories file
        |> List.map (enrich Map.empty)
    let discoveries: SourceFileWithDiscoveredCandidates list =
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

    let assertOriginalCandidates (categoryDiscovery: Sabota.WorkspaceTypes.MutationCategoryDiscovery) (expectedCandidates:
            Mutation list) =
        Assert.Equal(1, categoryDiscovery.Files.Length)
        let fileDiscovery = List.head categoryDiscovery.Files
        Assert.Equal(file, fileDiscovery.File)
        Assert.Equal(source, fileDiscovery.Source)
        Assert.Equal<Mutation list>(expectedCandidates, fileDiscovery.Candidates)

    candidates
    |> List.filter (fun candidate -> getCategory candidate.Kind = MutationCategory.Boolean)
    |> assertOriginalCandidates booleanDiscovery

    candidates
    |> List.filter (fun candidate -> getCategory candidate.Kind = MutationCategory.Equality)
    |> assertOriginalCandidates equalityDiscovery

[<Fact>]
let ``38. custom definitions share one category batch and runtime index space`` () =
    let file = "custom-category-batch.fs"
    let source = "let first = alpha\nlet second = beta\nlet enabled = true"
    let customCandidates =
        [ createCustomCandidate file source 1 "AlphaToBeta" "alpha" "beta"
          createCustomCandidate file source 2 "BetaToGamma" "beta" "gamma" ]
    let builtInCandidate = createBooleanCandidate file source 1 TrueToFalse "true" "false"
    let discoveries: SourceFileWithDiscoveredCandidates list =
        [ { File = file
            Source = source
            Candidates = customCandidates @ [ builtInCandidate ] } ]

    let categoryDiscoveries = partitionMutationFilesByCategory discoveries
    let customDiscovery = categoryDiscoveries |> List.find (fun item -> item.Category = MutationCategory.Custom)
    let booleanDiscovery = categoryDiscoveries |> List.find (fun item -> item.Category = MutationCategory.Boolean)
    let customKinds =
        customDiscovery.Files
        |> List.collect _.Candidates
        |> List.map (fun candidate ->
            match candidate.Kind with
            | MutationKind.Custom name -> name
            | kind -> failwithf "Unexpected custom kind %A" kind)
    let builtInKinds =
        booleanDiscovery.Files
        |> List.collect _.Candidates
        |> List.map (fun candidate ->
            match candidate.Kind with
            | BuiltIn kind -> kind
            | kind -> failwithf "Unexpected built-in kind %A" kind)

    Assert.Equal(2, categoryDiscoveries.Length)
    Assert.Equal("SABOTA_CUSTOM", getMutationSelectorEnvironmentVariableName customDiscovery.Category)
    Assert.Equal<string list>([ "AlphaToBeta"; "BetaToGamma" ], customKinds)
    Assert.Equal<BuiltInMutation list>([ TrueToFalse ], builtInKinds)

    let indexedCustomCandidates = assignActivationIds customDiscovery.Files |> List.collect _.Candidates
    Assert.Equal<int list>([ 1; 2 ], indexedCustomCandidates |> List.map _.ActivationId)

[<Fact>]
let ``39. custom rewrite locations map generated selector ranges to unique runtime indexes`` () =
    let file = "custom-source-map.fs"
    let source = "let first = alpha\nlet second = beta"
    let candidates =
        [ createCustomCandidate file source 1 "AlphaToBeta" "alpha" "beta"
          createCustomCandidate file source 2 "BetaToGamma" "beta" "gamma" ]
    let batchFile =
        assignActivationIds [ { File = file; Source = source; Candidates = candidates } ]
        |> List.head
    let rewrittenFile = applyCustomMutations batchFile
    let sourceMap = { File = file; RewrittenSource = rewrittenFile }

    Assert.Equal<int list>([ 1; 2 ], rewrittenFile.CandidateLocations |> List.map _.ActivationId)

    for location in rewrittenFile.CandidateLocations do
        let generatedExpression = rewrittenFile.Source.Substring(location.StartOffset, location.EndOffset - location.StartOffset)
        Assert.Contains($"GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"{location.ActivationId}\"", generatedExpression)

        let prefix = rewrittenFile.Source.Substring(0, location.StartOffset)
        let line = prefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
        let column = location.StartOffset - prefix.LastIndexOf('\n')
        let diagnostic: CompilerDiagnostic =
            { FilePath = file
              StartLine = line
              StartColumn = column
              EndLine = None
              EndColumn = None
              Severity = "error"
              Code = "FS0001"
              Message = "Candidate branch has an incompatible type."
              RawText = "custom-source-map.fs(1,1): error FS0001: Candidate branch has an incompatible type." }

        Assert.Equal(AttributedToCandidate location.ActivationId, attributeCompilerDiagnostic Environment.CurrentDirectory [ sourceMap ] diagnostic)

    let firstLocation = rewrittenFile.CandidateLocations.Head
    let ambiguousSourceMap =
        { sourceMap with
            RewrittenSource =
                { rewrittenFile with
                    CandidateLocations = firstLocation :: [ { firstLocation with ActivationId = 99 } ] } }
    let prefix = rewrittenFile.Source.Substring(0, firstLocation.StartOffset)
    let ambiguousDiagnostic: CompilerDiagnostic =
        { FilePath = file
          StartLine = prefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
          StartColumn = firstLocation.StartOffset - prefix.LastIndexOf('\n')
          EndLine = None
          EndColumn = None
          Severity = "error"
          Code = "FS0001"
          Message = "Ambiguous generated location."
          RawText = "custom-source-map.fs(1,1): error FS0001: Ambiguous generated location." }

    Assert.Equal(AmbiguousDiagnostic "Diagnostic location overlaps runtime indexes 1, 99.", attributeCompilerDiagnostic Environment.CurrentDirectory [ ambiguousSourceMap ] ambiguousDiagnostic)

[<Fact>]
let ``40. custom candidates sharing a source range keep separate selector and diagnostic locations`` () =
    let file = "custom-same-range.fs"
    let source = "let value = alpha"
    let candidates =
        [ createCustomCandidate file source 1 "AlphaToBeta" "alpha" "beta"
          createCustomCandidate file source 2 "AlphaToGamma" "alpha" "gamma" ]
    let batchFile =
        assignActivationIds [ { File = file; Source = source; Candidates = candidates } ]
        |> List.head

    let rewrittenFile = applyCustomMutations batchFile
    let sourceMap = { File = file; RewrittenSource = rewrittenFile }

    Assert.Contains("GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"1\" then (beta)", rewrittenFile.Source)
    Assert.Contains("GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"2\" then (gamma)", rewrittenFile.Source)
    Assert.Equal<int list>([ 1; 2 ], rewrittenFile.CandidateLocations |> List.map _.ActivationId)

    for location in rewrittenFile.CandidateLocations do
        let generatedExpression = rewrittenFile.Source.Substring(location.StartOffset, location.EndOffset - location.StartOffset)
        let prefix = rewrittenFile.Source.Substring(0, location.StartOffset)
        let line = prefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
        let column = location.StartOffset - prefix.LastIndexOf('\n')
        let diagnostic: CompilerDiagnostic =
            { FilePath = file
              StartLine = line
              StartColumn = column
              EndLine = None
              EndColumn = None
              Severity = "error"
              Code = "FS0001"
              Message = "Candidate branch has an incompatible type."
              RawText = $"custom-same-range.fs({line},{column}): error FS0001: Candidate branch has an incompatible type." }

        let expectedReplacement = if location.ActivationId = 1 then "beta" else "gamma"
        Assert.Contains($"then ({expectedReplacement}", generatedExpression)
        Assert.Equal(AttributedToCandidate location.ActivationId, attributeCompilerDiagnostic Environment.CurrentDirectory [ sourceMap ] diagnostic)

    let firstGuardOffset = rewrittenFile.Source.IndexOf("if System.Environment.GetEnvironmentVariable", StringComparison.Ordinal)
    let guardPrefix = rewrittenFile.Source.Substring(0, firstGuardOffset)
    let guardDiagnostic: CompilerDiagnostic =
        { FilePath = file
          StartLine = guardPrefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
          StartColumn = firstGuardOffset - guardPrefix.LastIndexOf('\n')
          EndLine = None
          EndColumn = None
          Severity = "error"
          Code = "FS0010"
          Message = "Unexpected keyword 'if' in pattern."
          RawText = "custom-same-range.fs: error FS0010: Unexpected keyword 'if' in pattern." }

    Assert.Equal(AttributedToCandidate 1, attributeCompilerDiagnostic Environment.CurrentDirectory [ sourceMap ] guardDiagnostic)

    let unmatchedParenthesisOffset = firstGuardOffset - 1
    let parenthesisPrefix = rewrittenFile.Source.Substring(0, unmatchedParenthesisOffset)
    let parenthesisDiagnostic: CompilerDiagnostic =
        { guardDiagnostic with
            StartLine = parenthesisPrefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
            StartColumn = unmatchedParenthesisOffset - parenthesisPrefix.LastIndexOf('\n')
            Code = "FS0583"
            Message = "Unmatched '('." }

    Assert.Equal(AttributedToCandidate 1, attributeCompilerDiagnostic Environment.CurrentDirectory [ sourceMap ] parenthesisDiagnostic)

[<Fact(Skip="TOO SLOW")>]
let ``41. custom batch removes an attributable compiler failure and retries from original sources`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let solutionRoot = Path.Combine(baseDir, "Product")
    let workFolder = Path.Combine(baseDir, "CustomWork")
    let workSolutionDir = Path.Combine(workFolder, "Product")
    Directory.CreateDirectory(solutionRoot) |> ignore
    Directory.CreateDirectory(workSolutionDir) |> ignore

    let projectFile = Path.Combine(solutionRoot, "Product.fsproj")
    let caseFile = Path.Combine(solutionRoot, "Choice.fs")
    let sourceFile = Path.Combine(solutionRoot, "Use.fs")
    let workProjectFile = Path.Combine(workSolutionDir, "Product.fsproj")
    let source = String.concat Environment.NewLine [ "module Use"; ""; "open Product"; ""; "let first = Alpha"; "let second = Beta" ]

    File.WriteAllText(projectFile, String.concat Environment.NewLine
        [ "<Project Sdk=\"Microsoft.NET.Sdk\">"
          "  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>"
          "  <ItemGroup><Compile Include=\"Choice.fs\" /><Compile Include=\"Use.fs\" /></ItemGroup>"
          "</Project>"])
    File.WriteAllText(caseFile, "module Product\ntype Choice = | Alpha | Beta | Gamma")
    File.WriteAllText(sourceFile, source)
    copyDirectoryRecursive solutionRoot workSolutionDir

    let candidates =
        [ createCustomCandidate sourceFile source 1 "AlphaToMissing" "Alpha" "Missing"
          createCustomCandidate sourceFile source 2 "BetaToGamma" "Beta" "Gamma" ]
    let batchFiles = assignActivationIds [ { File = sourceFile; Source = source; Candidates = candidates } ]
    let originalOutput = Console.Out
    let capturedOutput = new StringWriter()

    try
        let result =
            try
                Console.SetOut(capturedOutput)
                buildCustomMutationBatchUntilCompiles solutionRoot workFolder workSolutionDir workProjectFile 60 batchFiles (
                    instrumentCreateTimeCollector ())
            finally
                Console.SetOut(originalOutput)

        match result with
        | Result.Error error -> Assert.Fail($"Expected the custom batch to compile after excluding one candidate: {error}")
        | Result.Ok buildState ->
            Assert.Equal<int list>([ 1 ], buildState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 2 ], buildState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                          ActivationId)
            Assert.Single(buildState.FailedResults) |> ignore

            let failedResult = buildState.FailedResults.Head
            Assert.Equal(MutationKind.Custom "AlphaToMissing", failedResult.MutationType)
            Assert.Equal("Alpha", failedResult.Original)
            Assert.Equal("Missing", failedResult.Mutated)
            Assert.Equal(MutationStatus.BuildFailed, failedResult.Outcome.Status)
            Assert.Contains("FS0039", failedResult.Outcome.Interpretation)
            Assert.Equal(1, failedResult.MutationId)
            Assert.Equal(sourceFile, failedResult.File)

            let rebuiltSource = File.ReadAllText(Path.Combine(workSolutionDir, "Use.fs"))
            Assert.DoesNotContain("Missing", rebuiltSource)
            Assert.Contains("SABOTA_CUSTOM", rebuiltSource)
            Assert.Contains("= \"2\"", rebuiltSource)

        let buildCount = System.Text.RegularExpressions.Regex.Matches(capturedOutput.ToString(), "Building rewritten mutation test project:").Count
        Assert.Equal(2, buildCount)
        Assert.Contains("Rewritten mutation build failed", capturedOutput.ToString())
        Assert.DoesNotContain("error FS0039", capturedOutput.ToString())
    finally
        Console.SetOut(originalOutput)
        TestApp.CleanSimulatedEnvironment baseDir

type private CustomRecoveryTestWorkspace =
    { BaseDirectory: string
      SolutionRoot: string
      WorkFolder: string
      WorkSolutionDir: string
      TestProject: string
      SourceFile: string
      BatchFiles: SourceFileWithMutationCandidates list }

let private createCustomRecoveryTestWorkspace () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let solutionRoot = Path.Combine(baseDir, "Product")
    let workFolder = Path.Combine(baseDir, "CustomWork")
    let workSolutionDir = Path.Combine(workFolder, "Product")
    Directory.CreateDirectory(solutionRoot) |> ignore
    Directory.CreateDirectory(workSolutionDir) |> ignore

    let projectFile = Path.Combine(solutionRoot, "Product.fsproj")
    let caseFile = Path.Combine(solutionRoot, "Choice.fs")
    let sourceFile = Path.Combine(solutionRoot, "Use.fs")
    let testProject = Path.Combine(workFolder, "ProductTests.fsproj")
    let source = String.concat Environment.NewLine [ "module Use"; ""; "open Product"; ""; "let first = Alpha"; "let second = Beta"; "let third = Gamma" ]

    File.WriteAllText(projectFile, String.concat Environment.NewLine
        [ "<Project Sdk=\"Microsoft.NET.Sdk\">"
          "  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>"
          "  <ItemGroup><Compile Include=\"Choice.fs\" /><Compile Include=\"Use.fs\" /></ItemGroup>"
          "</Project>"])
    File.WriteAllText(caseFile, "module Product\ntype Choice = | Alpha | Beta | Gamma")
    File.WriteAllText(sourceFile, source)
    copyDirectoryRecursive solutionRoot workSolutionDir

    let candidates =
        [ createCustomCandidate sourceFile source 1 "AlphaToMissing" "Alpha" "MissingAlpha"
          createCustomCandidate sourceFile source 2 "BetaToMissing" "Beta" "MissingBeta"
          createCustomCandidate sourceFile source 3 "GammaToAlpha" "Gamma" "Alpha" ]

    { BaseDirectory = baseDir
      SolutionRoot = solutionRoot
      WorkFolder = workFolder
      WorkSolutionDir = workSolutionDir
      TestProject = testProject
      SourceFile = sourceFile
      BatchFiles = assignActivationIds [ { File = sourceFile; Source = source; Candidates = candidates } ] }

let ``42. custom recovery attributes compiler errors on generated match-pattern guards`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let source =
        String.concat Environment.NewLine
            [ "module Use"
              ""
              "open Product"
              ""
              "let choose value ="
              "    match value with"
              "    | Alpha -> 1"
              "    | Beta -> 2"
              "    | Gamma -> 3" ]
    let definitions =
        [ "AlphaToBeta", "Alpha", "Beta"
          "BetaToGamma", "Beta", "Gamma"
          "GammaToAlpha", "Gamma", "Alpha" ]
        |> List.map (fun (name, original, replacement) ->
            name,
            { Original = original
              Replacement = replacement
              Description = name
              SurvivorInterpretation = $"The tests did not detect {original} becoming {replacement}." })
        |> Map.ofList
    let categories = [ MutationCategory.Custom ]
    File.WriteAllText(workspace.SourceFile, source)

    let discoveredUnionCases =
        Sabota.UnionDiscovery.discoverUnionCases
            [ Path.Combine(Path.GetDirectoryName workspace.SourceFile, "Choice.fs"); workspace.SourceFile ]
    let invalidReplacements = Map.ofList [ "Alpha", "Missing.MissingAlpha"; "Beta", "Missing.MissingBeta"; "Gamma", "Missing.MissingGamma" ]
    let candidates =
        getUnionCasesCandidates definitions discoveredUnionCases workspace.SourceFile categories
        |> List.map (fun candidate -> { candidate with Replacement = invalidReplacements[candidate.Original] })
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]
    let projectFile = Path.Combine(workspace.WorkSolutionDir, "Product.fsproj")

    try
        Assert.Equal(3, candidates.Length)
        Assert.All(candidates, fun candidate -> Assert.Equal(Some "Product.Choice", candidate.CustomUnionTypeName))

        let result =
            buildCustomMutationBatchUntilCompilesWith
                buildMutationBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                projectFile
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected all three pattern-guard failures to be attributed: {error}")
        | Result.Ok buildState ->
            if buildState.FailedRuntimeIndexes <> [ 1; 2; 3 ] then
                let generatedSource = File.ReadAllText(Path.Combine(workspace.WorkSolutionDir, "Use.fs"))
                Assert.Fail($"Expected each invalid case to be attributed; generated source:{Environment.NewLine}{generatedSource}")

            Assert.Equal<int list>([ 1; 2; 3 ], buildState.FailedRuntimeIndexes)
            Assert.Empty(buildState.ActiveBatchFiles)
            Assert.Equal<int list>([ 1; 2; 3 ], buildState.FailedResults |> List.map _.MutationId)
            Assert.All(buildState.FailedResults, fun failedResult ->
                Assert.Equal(MutationStatus.BuildFailed, failedResult.Outcome.Status)
                Assert.Contains("FS0039", failedResult.Outcome.Interpretation))
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

let ``43. custom alternatives sharing a source range compile in one batch`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let source = workspace.BatchFiles.Head.Source
    let candidates =
        [ createCustomCandidate workspace.SourceFile source 1 "AlphaToBeta" "Alpha" "Beta"
          createCustomCandidate workspace.SourceFile source 2 "AlphaToGamma" "Alpha" "Gamma" ]
    let batchFiles =
        assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]

    try
        let projectFile = Path.Combine(workspace.WorkSolutionDir, "Product.fsproj")
        let result =
            buildCustomMutationBatchUntilCompiles
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                projectFile
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected same-range custom alternatives to compile: {error}")
        | Result.Ok buildState ->
            Assert.Empty(buildState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 1; 2 ], buildState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                             ActivationId
                )
            let rewrittenSource = File.ReadAllText(Path.Combine(workspace.WorkSolutionDir, "Use.fs"))
            Assert.Contains("GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"1\" then (Beta)", rewrittenSource)
            Assert.Contains("GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"2\" then (Gamma)", rewrittenSource)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

let ``44. custom alternatives in a match pattern compile as guarded patterns`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let caseFile = Path.Combine(workspace.SolutionRoot, "Choice.fs")
    let workCaseFile = Path.Combine(workspace.WorkSolutionDir, "Choice.fs")
    let source =
        String.concat Environment.NewLine
            [ "module Use"
              ""
              "open Product"
              ""
              "let choose state event ="
              "    match state, event with"
              "    | ProfilingSessionVerified, ProfileSessionVerifiedResult when true -> 1"
              "    | _, _ -> 0" ]
    let caseSource =
        String.concat Environment.NewLine
            [ "module Product"
              "type State = | ProfilingSessionVerified"
              "type Event = | ValidateUsernameResponse | VerifyEmailResponse | ProfileSessionVerifiedResult" ]
    let definitions =
        [ "ProfileToValidate",
          { Original = "ProfileSessionVerifiedResult"
            Replacement = "ValidateUsernameResponse"
            Description = "ProfileToValidate"
            SurvivorInterpretation = "The tests did not detect the profile-to-validate mutation." }
          "ProfileToVerify",
          { Original = "ProfileSessionVerifiedResult"
            Replacement = "VerifyEmailResponse"
            Description = "ProfileToVerify"
            SurvivorInterpretation = "The tests did not detect the profile-to-verify mutation." } ]
        |> Map.ofList
    let categories = [ MutationCategory.Custom ]
    File.WriteAllText(caseFile, caseSource)
    File.WriteAllText(workCaseFile, caseSource)
    File.WriteAllText(workspace.SourceFile, source)
    File.WriteAllText(Path.Combine(workspace.WorkSolutionDir, "Use.fs"), source)

    let discoveredUnionCases =
        Sabota.UnionDiscovery.discoverUnionCases [ caseFile; workspace.SourceFile ]
    let candidates = getUnionCasesCandidates definitions discoveredUnionCases workspace.SourceFile categories
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]

    try
        Assert.Equal(2, candidates.Length)
        Assert.Equal(candidates.Head.Range, candidates.Tail.Head.Range)

        let projectFile = Path.Combine(workspace.WorkSolutionDir, "Product.fsproj")
        let result =
            buildCustomMutationBatchUntilCompilesWith
                buildMutationBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                projectFile
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected valid custom pattern selectors to compile: {error}")
        | Result.Ok buildState ->
            Assert.Empty(buildState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 1; 2 ], buildState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                             ActivationId
                )

            let rewrittenSource = File.ReadAllText(Path.Combine(workspace.WorkSolutionDir, "Use.fs"))
            Assert.Contains("when", rewrittenSource)
            Assert.Contains("(true) &&", rewrittenSource)
            Assert.Contains("| ProfilingSessionVerified, ValidateUsernameResponse when (true) && (System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"1\")", rewrittenSource)
            Assert.Contains("| ProfilingSessionVerified, VerifyEmailResponse when (true) && (System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"2\")", rewrittenSource)
            let originalFallback =
                "| ProfilingSessionVerified, ProfileSessionVerifiedResult when (true) && (System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") <> \"1\" && System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") <> \"2\") -> 1"
            Assert.Contains(originalFallback, rewrittenSource)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

let ``45. custom payload patterns preserve bindings in selected match alternatives`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let caseFile = Path.Combine(workspace.SolutionRoot, "Choice.fs")
    let workCaseFile = Path.Combine(workspace.WorkSolutionDir, "Choice.fs")
    let source =
        String.concat Environment.NewLine
            [ "module Use"
              ""
              "open Product"
              ""
              "let choose state event ="
              "    match state, event with"
              "    | ProfilingSessionVerified, ProfileSessionVerifiedResult username -> \"original:\" + username"
              "    | ProfilingSessionVerified, ValidateUsernameResponse username -> \"replacement:\" + username"
              "    | ProfilingSessionVerified, VerifyEmailResponse username -> \"verify:\" + username"
              "    | _, _ -> \"other\"" ]
    let caseSource =
        String.concat Environment.NewLine
            [ "module Product"
              "type State = | ProfilingSessionVerified"
              "type Event = | ValidateUsernameResponse of string | VerifyEmailResponse of string | ProfileSessionVerifiedResult of string" ]
    let definitions =
        Map.ofList
            [ "ProfileToValidate",
              { Original = "ProfileSessionVerifiedResult"
                Replacement = "ValidateUsernameResponse"
                Description = "ProfileToValidate"
                SurvivorInterpretation = "The tests did not detect the profile-to-validate mutation." }
              "ProfileToVerify",
              { Original = "ProfileSessionVerifiedResult"
                Replacement = "VerifyEmailResponse"
                Description = "ProfileToVerify"
                SurvivorInterpretation = "The tests did not detect the profile-to-verify mutation." } ]
    let categories = [ MutationCategory.Custom ]
    File.WriteAllText(caseFile, caseSource)
    File.WriteAllText(workCaseFile, caseSource)
    File.WriteAllText(workspace.SourceFile, source)
    File.WriteAllText(Path.Combine(workspace.WorkSolutionDir, "Use.fs"), source)

    let discoveredUnionCases =
        Sabota.UnionDiscovery.discoverUnionCases [ caseFile; workspace.SourceFile ]
    let candidates = getUnionCasesCandidates definitions discoveredUnionCases workspace.SourceFile categories
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]

    try
        Assert.Equal(2, candidates.Length)

        let projectFile = Path.Combine(workspace.WorkSolutionDir, "Product.fsproj")
        let result =
            buildCustomMutationBatchUntilCompilesWith
                buildMutationBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                projectFile
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected payload-bearing custom patterns to compile: {error}")
        | Result.Ok buildState ->
            Assert.Empty(buildState.FailedRuntimeIndexes)
            let indexedCandidates = buildState.ActiveBatchFiles |> List.collect _.Candidates
            Assert.Equal<int list>([ 1; 2 ], indexedCandidates |> List.map _.ActivationId)

            let rewrittenSource = File.ReadAllText(Path.Combine(workspace.WorkSolutionDir, "Use.fs"))
            Assert.Contains("ProfilingSessionVerified, ValidateUsernameResponse username when (System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"1\")", rewrittenSource)
            Assert.Contains("ProfilingSessionVerified, VerifyEmailResponse username when (System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"2\")", rewrittenSource)
            Assert.Contains("ProfilingSessionVerified, ProfileSessionVerifiedResult username when (System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") <> \"1\" && System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") <> \"2\")", rewrittenSource)
            Assert.Contains("| _, _ -> \"other\"", rewrittenSource)

            let validateRuntimeIndex =
                indexedCandidates
                |> List.find (fun indexed -> indexed.Candidate.Replacement = "ValidateUsernameResponse")
                |> _.ActivationId

            let verifyRuntimeIndex =
                indexedCandidates
                |> List.find (fun indexed -> indexed.Candidate.Replacement = "VerifyEmailResponse")
                |> _.ActivationId

            let scriptPath = Path.Combine(workspace.WorkSolutionDir, "Run.fsx")
            File.WriteAllText(
                scriptPath,
                String.concat Environment.NewLine
                    [ "#load \"Choice.fs\""
                      "#load \"Use.fs\""
                      "open Product"
                      "open Use"
                      "printfn \"%s\" (choose ProfilingSessionVerified (ProfileSessionVerifiedResult \"alice\"))"
                      "printfn \"%s\" (choose ProfilingSessionVerified (ValidateUsernameResponse \"bob\"))"
                      "printfn \"%s\" (choose ProfilingSessionVerified (VerifyEmailResponse \"carol\"))" ])

            let category = MutationCategory.Custom
            let unselectedOutput = runFSharpScriptWithMutationIndex scriptPath category None
            let validateSelectedOutput =
                runFSharpScriptWithMutationIndex scriptPath category (Some(string validateRuntimeIndex))
            let verifySelectedOutput =
                runFSharpScriptWithMutationIndex scriptPath category (Some(string verifyRuntimeIndex))

            Assert.Equal(
                "original:alice" + Environment.NewLine + "replacement:bob" + Environment.NewLine + "verify:carol",
                unselectedOutput)
            Assert.Equal(
                "other" + Environment.NewLine + "original:bob" + Environment.NewLine + "verify:carol",
                validateSelectedOutput)
            Assert.Equal(
                "other" + Environment.NewLine + "replacement:bob" + Environment.NewLine + "original:carol",
                verifySelectedOutput)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

let ``46. custom pattern recovery reports replacement cases shadowed by earlier match clauses`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let source =
        String.concat Environment.NewLine
            [ "module Use"
              ""
              "open Product"
              ""
              "let handle state event ="
              "    match state, event with"
              "    | _, VerifyEmail token -> \"verify\""
              "    | LoginStateVerification, LoginVerificationResult sessionId -> \"login\""
              "    | _, _ -> \"other\"" ]
    let caseSource =
        String.concat Environment.NewLine
            [ "module Product"
              "type State = | LoginStateVerification"
              "type Event = | LoginVerificationResult of string | VerifyEmail of string | OtherEvent of string" ]
    let mutationName = "LoginVerificationResultToVerifyEmail"
    let definitions =
        Map.ofList
            [ mutationName,
              { Original = "LoginVerificationResult"
                Replacement = "VerifyEmail"
                Description = mutationName
                SurvivorInterpretation = "The tests did not detect the login-verification mutation." } ]
    let category = MutationCategory.Custom
    let caseFile = Path.Combine(workspace.SolutionRoot, "Choice.fs")
    let workCaseFile = Path.Combine(workspace.WorkSolutionDir, "Choice.fs")
    let workSourceFile = Path.Combine(workspace.WorkSolutionDir, "Use.fs")
    let projectFile = Path.Combine(workspace.WorkSolutionDir, "Product.fsproj")

    File.WriteAllText(caseFile, caseSource)
    File.WriteAllText(workCaseFile, caseSource)
    File.WriteAllText(workspace.SourceFile, source)
    File.WriteAllText(workSourceFile, source)
    let projectSource = File.ReadAllText(projectFile)
    File.WriteAllText(
        projectFile,
        projectSource.Replace(
            "<TargetFramework>net10.0</TargetFramework>",
            "<TargetFramework>net10.0</TargetFramework><TreatWarningsAsErrors>true</TreatWarningsAsErrors>"))

    let discoveredUnionCases = Sabota.UnionDiscovery.discoverUnionCases [ caseFile; workspace.SourceFile ]
    let candidates = getUnionCasesCandidates definitions discoveredUnionCases workspace.SourceFile [ category ]
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]

    try
        Assert.Single(candidates) |> ignore
        Assert.Equal(Some "Product.Event", candidates.Head.CustomUnionTypeName)

        let manualMutation = source.Replace("LoginVerificationResult sessionId", "VerifyEmail sessionId")
        File.WriteAllText(workSourceFile, manualMutation)
        let manualBuild = buildMutationBatch projectFile workspace.WorkSolutionDir 60 (instrumentCreateTimeCollector ())
        Assert.Equal(Some RunnerOutcome.OutcomeBuildFailed, manualBuild.Failure)
        Assert.Contains(manualBuild.Diagnostics, fun diagnostic -> diagnostic.Code = "FS0026")

        File.WriteAllText(workSourceFile, source)
        let result =
            buildCustomMutationBatchUntilCompilesWith
                buildMutationBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                projectFile
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected the shadowed replacement to be reported as a candidate build failure: {error}")
        | Result.Ok buildState ->
            Assert.Equal<int list>([ 1 ], buildState.FailedRuntimeIndexes)
            Assert.Empty(buildState.ActiveBatchFiles)
            let failedResult = Assert.Single(buildState.FailedResults)
            Assert.Equal(MutationStatus.BuildFailed, failedResult.Outcome.Status)
            Assert.Contains("FS0026", failedResult.Outcome.Interpretation)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

[<Fact>]
let ``47. custom batch returns a clear error for unsupported partial range overlaps`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let source = "module Use\n\nlet value = alpha beta"
    let candidates =
        [ createCustomCandidate workspace.SourceFile source 1 "AlphaBetaToGamma" "alpha beta" "gamma"
          createCustomCandidate workspace.SourceFile source 2 "AlphaToDelta" "alpha" "delta" ]
    let batchFiles =
        assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]

    try
        let result =
            buildCustomMutationBatchUntilCompilesWith
                (fun _ _ _ _ -> failwith "The compiler must not run when mutation-site ranges overlap.")
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                workspace.TestProject
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Ok _ -> Assert.Fail("Expected a partial overlap error before building the custom batch.")
        | Result.Error error ->
            Assert.Contains("could not be applied safely", error)
            Assert.Contains("overlap", error)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

let private customDiagnosticForRuntimeIndex (workspace: CustomRecoveryTestWorkspace) runtimeIndex =
    let workFile = Path.Combine(workspace.WorkSolutionDir, "Use.fs")
    let generatedSource = File.ReadAllText workFile
    let marker = $"GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"{runtimeIndex}\""
    let offset = generatedSource.IndexOf(marker, StringComparison.Ordinal)
    if offset < 0 then
        failwithf "Runtime index %d was not applied in %s." runtimeIndex workFile

    let prefix = generatedSource.Substring(0, offset)
    let line = prefix |> Seq.filter ((=) '\n') |> Seq.length |> (+) 1
    let column = offset - prefix.LastIndexOf('\n')
    let rawText = $"{workFile}({line},{column}): error FS0039: Missing replacement for runtime index {runtimeIndex}."
    parseCompilerDiagnostics rawText |> List.exactlyOne

[<Fact>]
let ``48. custom recovery removes only implicated candidates as later diagnostics surface`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let source =
        String.concat Environment.NewLine
            ([ "module Use"; ""; "open Product"; ""; "let first = Alpha"; "let second = Beta" ]
             @ List.replicate 40 ""
             @ [ "let third = Gamma" ])
    let candidates =
        [ createCustomCandidate workspace.SourceFile source 1 "AlphaToMissing" "Alpha" "MissingAlpha"
          createCustomCandidate workspace.SourceFile source 2 "BetaToMissing" "Beta" "MissingBeta"
          createCustomCandidate workspace.SourceFile source 3 "GammaToMissing" "Gamma" "MissingGamma" ]
        |> List.map (fun candidate ->
            let unionTypeName = if candidate.Id = 3 then "Product.SecondChoice" else "Product.Choice"
            { candidate with CustomUnionTypeName = Some unionTypeName })
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]
    let attempts = ResizeArray<int list>()
    let workFile = Path.Combine(workspace.WorkSolutionDir, "Use.fs")

    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        let generatedSource = File.ReadAllText workFile
        let activeRuntimeIndexes =
            [ 1; 2; 3 ]
            |> List.filter (fun runtimeIndex ->
                generatedSource.Contains($"GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"{runtimeIndex}\"", StringComparison.Ordinal))
        attempts.Add activeRuntimeIndexes

        let success: RunnerBatchResult =
            { Failure = None
              StandardOutput = ""
              StandardError = ""
              Diagnostics = [] }

        let failAt runtimeIndexes =
            let diagnostics = runtimeIndexes |> List.map (customDiagnosticForRuntimeIndex workspace)
            { Failure = Some RunnerOutcome.OutcomeBuildFailed
              StandardOutput = diagnostics |> List.map _.RawText |> String.concat Environment.NewLine
              StandardError = ""
              Diagnostics = diagnostics }

        match activeRuntimeIndexes with
        | [ 1; 2; 3 ] -> failAt [ 1 ]
        | [ 2; 3 ] -> failAt [ 2 ]
        | [ 3 ] -> success
        | indexes -> failwithf "Unexpected custom recovery build with active runtime indexes %A." indexes

    try
        let result =
            buildCustomMutationBatchUntilCompilesWith
                buildBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                workspace.TestProject
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected recovery to remove only mapped candidates: {error}")
        | Result.Ok recoveryState ->
            Assert.Equal<int list>([ 1; 2 ], recoveryState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 3 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                             ActivationId
                )
            Assert.Equal<int list>([ 1; 2 ], recoveryState.FailedResults |> List.map _.MutationId)
            Assert.Contains("let first = Alpha", recoveryState.FailedResults.Head.PreviewOriginal)
            Assert.Contains("let second = Beta", recoveryState.FailedResults[1].PreviewOriginal)

            Assert.Equal<int list list>([ [ 1; 2; 3 ]; [ 2; 3 ]; [ 3 ] ], List.ofSeq attempts)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

[<Fact>]
let ``49. custom recovery keeps unrelated candidates with unresolved DU identity active`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let batchFiles =
        workspace.BatchFiles
        |> List.map (fun batchFile ->
            { batchFile with
                Candidates =
                    batchFile.Candidates
                    |> List.map (fun indexed ->
                        if indexed.ActivationId = 3 then
                            { indexed with
                                Candidate = { indexed.Candidate with CustomUnionTypeName = None } }
                        else
                            indexed) })
    let attempts = ResizeArray<int list>()
    let workFile = Path.Combine(workspace.WorkSolutionDir, "Use.fs")

    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        let generatedSource = File.ReadAllText workFile
        let activeRuntimeIndexes =
            [ 1; 2; 3 ]
            |> List.filter (fun runtimeIndex ->
                generatedSource.Contains($"GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"{runtimeIndex}\"", StringComparison.Ordinal))
        attempts.Add activeRuntimeIndexes

        let success: RunnerBatchResult =
            { Failure = None
              StandardOutput = ""
              StandardError = ""
              Diagnostics = [] }

        match activeRuntimeIndexes with
        | [ 1; 2; 3 ]
        | [ 1; 2 ] ->
            let diagnostic = customDiagnosticForRuntimeIndex workspace 1
            { Failure = Some RunnerOutcome.OutcomeBuildFailed
              StandardOutput = diagnostic.RawText
              StandardError = ""
              Diagnostics = [ diagnostic ] }
        | [ 2 ]
        | [ 2; 3 ] -> success
        | indexes -> failwithf "Unexpected custom recovery build with active runtime indexes %A." indexes

    try
        let result =
            buildCustomMutationBatchUntilCompilesWith
                buildBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                workspace.TestProject
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected recovery to ignore the unrelated unresolved DU identity: {error}")
        | Result.Ok recoveryState ->
            Assert.Equal<int list>([ 1 ], recoveryState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 2; 3 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                                ActivationId
                )
            Assert.Equal<int list list>([ [ 1; 2; 3 ]; [ 2; 3 ] ], List.ofSeq attempts)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

[<Fact>]
let ``50. custom recovery reports failures from separate sites on the same DU`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let source =
        String.concat Environment.NewLine
            [ "module Use"
              ""
              "open Product"
              ""
              "let first = Alpha"
              "let second = Beta"
              "let third = Gamma"
              "let fourth = Delta"
              "let fifth = Epsilon" ]
    let candidates =
        [ "AlphaToMissing", "Alpha", "MissingAlpha"
          "BetaToMissing", "Beta", "MissingBeta"
          "GammaToMissing", "Gamma", "MissingGamma"
          "DeltaToMissing", "Delta", "MissingDelta"
          "EpsilonToMissing", "Epsilon", "MissingEpsilon" ]
        |> List.mapi (fun index (name, original, replacement) ->
            createCustomCandidate workspace.SourceFile source (index + 1) name original replacement)
    let batchFiles =
        candidates
        |> List.map (fun candidate ->
            let unionTypeName =
                match candidate.Id with
                | 1
                | 2
                | 3 -> "Product.FailingChoice"
                | 4 -> "Product.UnrelatedChoice"
                | _ -> "Product.AnotherUnrelatedChoice"
            { candidate with CustomUnionTypeName = Some unionTypeName })
        |> fun candidates -> assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]
    let attempts = ResizeArray<int list>()
    let workFile = Path.Combine(workspace.WorkSolutionDir, "Use.fs")

    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        let generatedSource = File.ReadAllText workFile
        let activeRuntimeIndexes =
            [ 1; 2; 3; 4; 5 ]
            |> List.filter (fun runtimeIndex ->
                generatedSource.Contains($"GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"{runtimeIndex}\"", StringComparison.Ordinal))
        attempts.Add activeRuntimeIndexes

        let success: RunnerBatchResult =
            { Failure = None
              StandardOutput = ""
              StandardError = ""
              Diagnostics = [] }

        let failAt runtimeIndexes =
            let diagnostics = runtimeIndexes |> List.map (customDiagnosticForRuntimeIndex workspace)
            { Failure = Some RunnerOutcome.OutcomeBuildFailed
              StandardOutput = diagnostics |> List.map _.RawText |> String.concat Environment.NewLine
              StandardError = ""
              Diagnostics = diagnostics }

        match activeRuntimeIndexes with
        | [ 1; 2; 3; 4; 5 ]
        | [ 1; 2; 3 ] -> failAt [ 1; 2; 3 ]
        | [ 2; 3 ] -> failAt [ 2; 3 ]
        | [ 3 ] -> failAt [ 3 ]
        | [ 2 ] -> failAt [ 2 ]
        | [ 1 ] -> failAt [ 1 ]
        | []
        | [ 4; 5 ] -> success
        | indexes -> failwithf "Unexpected custom recovery build with active runtime indexes %A." indexes

    try
        let result =
            buildCustomMutationBatchUntilCompilesWith
                buildBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                workspace.TestProject
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected recovery to isolate the three implicated candidates: {error}")
        | Result.Ok recoveryState ->
            Assert.Equal<int list>([ 1; 2; 3 ], recoveryState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 4; 5 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                                ActivationId
                )
            Assert.Equal<int list>([ 1; 2; 3 ], recoveryState.FailedResults |> List.map _.MutationId)
            Assert.All(recoveryState.FailedResults, fun result -> Assert.Equal(MutationStatus.BuildFailed, result.Outcome.Status))
            Assert.Equal<int list list>([ [ 1; 2; 3; 4; 5 ]; [ 4; 5 ] ], List.ofSeq attempts)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

[<Fact>]
let ``51. custom recovery triages failures at separate sites even when they share a DU`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let source =
        String.concat Environment.NewLine
            [ "module Use"
              ""
              "open Product"
              ""
              "let first = Alpha"
              "let second = Beta"
              "let third = Gamma"
              "let fourth = Delta" ]
    let candidates =
        [ createCustomCandidate workspace.SourceFile source 1 "AlphaToMissing" "Alpha" "MissingAlpha"
          createCustomCandidate workspace.SourceFile source 2 "BetaToMissing" "Beta" "MissingBeta"
          createCustomCandidate workspace.SourceFile source 3 "GammaToDelta" "Gamma" "Delta"
          createCustomCandidate workspace.SourceFile source 4 "DeltaToMissing" "Delta" "MissingDelta" ]
        |> List.map (fun candidate ->
            let unionTypeName =
                match candidate.Id with
                | 1 -> "Product.SingleAlpha"
                | 2
                | 3 -> "Product.MultiChoice"
                | _ -> "Product.SingleDelta"
            { candidate with CustomUnionTypeName = Some unionTypeName })
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]
    let attempts = ResizeArray<int list>()
    let workFile = Path.Combine(workspace.WorkSolutionDir, "Use.fs")

    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        let generatedSource = File.ReadAllText workFile
        let activeRuntimeIndexes =
            [ 1; 2; 3; 4 ]
            |> List.filter (fun runtimeIndex ->
                generatedSource.Contains($"GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"{runtimeIndex}\"", StringComparison.Ordinal))
        attempts.Add activeRuntimeIndexes

        let success: RunnerBatchResult =
            { Failure = None
              StandardOutput = ""
              StandardError = ""
              Diagnostics = [] }

        let failAt runtimeIndexes =
            let diagnostics = runtimeIndexes |> List.map (customDiagnosticForRuntimeIndex workspace)
            { Failure = Some RunnerOutcome.OutcomeBuildFailed
              StandardOutput = diagnostics |> List.map _.RawText |> String.concat Environment.NewLine
              StandardError = ""
              Diagnostics = diagnostics }

        match activeRuntimeIndexes with
        | [ 1; 2; 3; 4 ] -> failAt [ 1; 2; 4 ]
        | [ 2; 3 ] -> failAt [ 2 ]
        | [ 3 ] -> success
        | indexes -> failwithf "Unexpected custom recovery build with active runtime indexes %A." indexes

    try
        let result =
            buildCustomMutationBatchUntilCompilesWith
                buildBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                workspace.TestProject
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected all diagnostic-mapped candidates to be excluded before the combined retry: {error}")
        | Result.Ok recoveryState ->
            Assert.Equal<int list>([ 1; 2; 4 ], recoveryState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 3 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                             ActivationId
                )
            Assert.Equal<int list>([ 1; 2; 4 ], recoveryState.FailedResults |> List.map _.MutationId)
            Assert.Equal<int list list>([ [ 1; 2; 3; 4 ]; [ 3 ] ], List.ofSeq attempts)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

[<Fact>]
let ``52. custom recovery removes every diagnostic-mapped candidate across match sites`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let source =
        String.concat Environment.NewLine
            [ "module Use"
              ""
              "let first value = match value with | Alpha -> 1"
              "let second value = match value with | Beta -> 2"
              "let third value = match value with | Gamma -> 3"
              "let unrelated value = Delta" ]
    let candidates =
        [ createCustomMatchSiteCandidate workspace.SourceFile source 1 "AlphaToFirst" "Alpha" "AlphaFirst"
          createCustomMatchSiteCandidate workspace.SourceFile source 2 "AlphaToSecond" "Alpha" "AlphaSecond"
          createCustomMatchSiteCandidate workspace.SourceFile source 3 "BetaToFirst" "Beta" "BetaFirst"
          createCustomMatchSiteCandidate workspace.SourceFile source 4 "BetaToSecond" "Beta" "BetaSecond"
          createCustomMatchSiteCandidate workspace.SourceFile source 5 "GammaToFirst" "Gamma" "GammaFirst"
          createCustomMatchSiteCandidate workspace.SourceFile source 6 "GammaToSecond" "Gamma" "GammaSecond"
          createCustomCandidate workspace.SourceFile source 7 "DeltaToOther" "Delta" "Other" ]
        |> List.map (fun candidate ->
            let unionTypeName = if candidate.Id = 7 then "Product.OtherChoice" else "Product.Choice"
            { candidate with CustomUnionTypeName = Some unionTypeName })
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]
    let attempts = ResizeArray<int list>()
    let workFile = Path.Combine(workspace.WorkSolutionDir, "Use.fs")

    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        let generatedSource = File.ReadAllText workFile
        let activeRuntimeIndexes =
            [ 1..7 ]
            |> List.filter (fun runtimeIndex ->
                generatedSource.Contains($"GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"{runtimeIndex}\"", StringComparison.Ordinal))
        attempts.Add activeRuntimeIndexes

        let success: RunnerBatchResult =
            { Failure = None
              StandardOutput = ""
              StandardError = ""
              Diagnostics = [] }

        let failAt runtimeIndexes =
            let diagnostics = runtimeIndexes |> List.map (customDiagnosticForRuntimeIndex workspace)
            { Failure = Some RunnerOutcome.OutcomeBuildFailed
              StandardOutput = diagnostics |> List.map _.RawText |> String.concat Environment.NewLine
              StandardError = ""
              Diagnostics = diagnostics }

        match activeRuntimeIndexes with
        | [ 1; 2; 3; 4; 5; 6; 7 ] -> failAt [ 1; 3; 5 ]
        | [ 2; 4; 6; 7 ] -> success
        | indexes -> failwithf "Expected one combined retry after the initial diagnostics; got active runtime indexes %A." indexes

    try
        let result =
            buildCustomMutationBatchUntilCompilesWith
                buildBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                workspace.TestProject
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected the combined survivor batch to compile: {error}")
        | Result.Ok recoveryState ->
            Assert.Equal<int list>([ 1; 3; 5 ], recoveryState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 2; 4; 6; 7 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                                      ActivationId
                )
            Assert.Equal<int list>([ 1; 3; 5 ], recoveryState.FailedResults |> List.map _.MutationId)
            Assert.All(recoveryState.FailedResults, fun result -> Assert.Equal(MutationStatus.BuildFailed, result.Outcome.Status))
            let expectedAttempts =
                [ [ 1; 2; 3; 4; 5; 6; 7 ]
                  [ 2; 4; 6; 7 ] ]
            let formatAttempts (attemptGroups: int list list) =
                attemptGroups |> List.map (fun indexes -> String.Join(",", indexes)) |> String.concat ";"
            Assert.Equal(formatAttempts expectedAttempts, formatAttempts (List.ofSeq attempts))
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

let private runScriptedSameSiteCustomRecovery (workspace: CustomRecoveryTestWorkspace) =
    let source =
        String.concat Environment.NewLine
            [ "module Use"
              ""
              "let choose value = match value with | Alpha -> 1" ]
    let candidates =
        [ createCustomMatchSiteCandidate workspace.SourceFile source 1 "AlphaToMissing" "Alpha" "MissingAlpha"
          createCustomMatchSiteCandidate workspace.SourceFile source 2 "BetaToMissing" "Alpha" "MissingBeta"
          createCustomMatchSiteCandidate workspace.SourceFile source 3 "AlphaToGamma" "Alpha" "Gamma" ]
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]
    let attempts = ResizeArray<int list>()
    let workFile = Path.Combine(workspace.WorkSolutionDir, "Use.fs")

    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        let generatedSource = File.ReadAllText workFile
        let activeRuntimeIndexes =
            [ 1; 2; 3 ]
            |> List.filter (fun runtimeIndex ->
                generatedSource.Contains($"GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"{runtimeIndex}\"", StringComparison.Ordinal))
        attempts.Add activeRuntimeIndexes

        let success: RunnerBatchResult =
            { Failure = None
              StandardOutput = ""
              StandardError = ""
              Diagnostics = [] }

        let failAt runtimeIndex =
            let diagnostic = customDiagnosticForRuntimeIndex workspace runtimeIndex
            { Failure = Some RunnerOutcome.OutcomeBuildFailed
              StandardOutput = diagnostic.RawText
              StandardError = ""
              Diagnostics = [ diagnostic ] }

        match activeRuntimeIndexes with
        | [ 1; 2; 3 ] -> failAt 1
        | [ 2; 3 ] -> failAt 2
        | [ 3 ] -> success
        | indexes -> failwithf "Unexpected custom recovery build with active runtime indexes %A." indexes

    let result =
        buildCustomMutationBatchUntilCompilesWith buildBatch workspace.SolutionRoot workspace.WorkFolder workspace.WorkSolutionDir workspace.TestProject 60 batchFiles (
            instrumentCreateTimeCollector ())

    result, attempts, workFile, buildBatch, batchFiles

[<Fact>]
let ``53. custom recovery does not reintroduce failed alternatives from the same site`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    try
        let result, attempts, workFile, _, _ = runScriptedSameSiteCustomRecovery workspace

        match result with
        | Result.Error error -> Assert.Fail($"Expected the combined remaining alternatives to compile: {error}")
        | Result.Ok buildState ->
            Assert.Equal<int list>([ 1; 2 ], buildState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 3 ], buildState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                          ActivationId)
            Assert.Equal<int list>([ 1; 2 ], buildState.FailedResults |> List.map _.MutationId)
            Assert.All(buildState.FailedResults, fun failure ->
                Assert.Equal(MutationStatus.BuildFailed, failure.Outcome.Status)
                Assert.Contains("FS0039", failure.Outcome.Interpretation))
            Assert.Equal("Alpha", buildState.FailedResults.Head.Original)
            Assert.Equal("MissingAlpha", buildState.FailedResults.Head.Mutated)
            Assert.Contains("let choose value", buildState.FailedResults.Head.PreviewOriginal)
            Assert.Equal<int list list>([ [ 1; 2; 3 ]; [ 2; 3 ]; [ 3 ] ], List.ofSeq attempts)

            let generatedSource = File.ReadAllText workFile
            Assert.DoesNotContain("= \"1\"", generatedSource)
            Assert.DoesNotContain("= \"2\"", generatedSource)
            Assert.Contains("= \"3\"", generatedSource)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

[<Fact>]
let ``54. custom recovery stops when a compiler diagnostic cannot be mapped`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    try
        let mutable buildCount = 0
        let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
            buildCount <- buildCount + 1
            let rawText = "Outside.fs(1,1): error FS0001: Unmapped compiler failure."
            let diagnostic = parseCompilerDiagnostics rawText |> List.exactlyOne
            { Failure = Some RunnerOutcome.OutcomeBuildFailed
              StandardOutput = rawText
              StandardError = ""
              Diagnostics = [ diagnostic ] }

        let result =
            buildCustomMutationBatchUntilCompilesWith buildBatch workspace.SolutionRoot workspace.WorkFolder workspace.WorkSolutionDir workspace.TestProject 60 workspace.BatchFiles (
                instrumentCreateTimeCollector ())

        match result with
        | Result.Ok _ -> Assert.Fail("Expected an unmapped diagnostic to stop custom recovery.")
        | Result.Error error ->
            Assert.Contains("could not be attributed safely", error)
            Assert.Contains("Outside.fs(1,1): error FS0001", error)
            Assert.Equal(1, buildCount)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

[<Fact>]
let ``55. successful initial custom build returns active candidates after one build`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let mutable buildCount = 0
    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        buildCount <- buildCount + 1
        { Failure = None
          StandardOutput = ""
          StandardError = ""
          Diagnostics = [] }

    try
        let result =
            buildCustomMutationBatchUntilCompilesWith
                buildBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                workspace.TestProject
                60
                workspace.BatchFiles
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected the initial custom batch to compile: {error}")
        | Result.Ok buildState ->
            Assert.Empty(buildState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 1; 2; 3 ], buildState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.ActivationId)
            Assert.Equal(1, buildCount)
            let rewrittenSource = File.ReadAllText(Path.Combine(workspace.WorkSolutionDir, "Use.fs"))
            Assert.Contains("SABOTA_CUSTOM", rewrittenSource)
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

[<Fact>]
let ``56. custom batch with no candidates skips build and leaves work source unchanged`` () =
    let workspace = createCustomRecoveryTestWorkspace ()
    let mutable buildCount = 0
    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        buildCount <- buildCount + 1
        failwith "The compiler must not run when there are no custom mutation candidates."

    try
        let result =
            buildCustomMutationBatchUntilCompilesWith
                buildBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                workspace.TestProject
                60
                []
                (instrumentCreateTimeCollector ())

        match result with
        | Result.Error error -> Assert.Fail($"Expected an empty custom batch to complete without building: {error}")
        | Result.Ok buildState ->
            Assert.Empty(buildState.ActiveBatchFiles)
            Assert.Empty(buildState.FailedRuntimeIndexes)
            Assert.Empty(buildState.FailedResults)
            Assert.Equal(0, buildCount)
            Assert.Equal(workspace.BatchFiles.Head.Source, File.ReadAllText(Path.Combine(workspace.WorkSolutionDir, "Use.fs")))
    finally
        TestApp.CleanSimulatedEnvironment workspace.BaseDirectory

[<Fact(Skip="TODO too slow")>]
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
            Assert.All(runResult.runResult, fun mutation -> Assert.Equal(MutationStatus.Killed, mutation.Outcome.Status))

        Assert.DoesNotContain("Building rewritten mutation test project:", capturedOutput.ToString())
        Assert.Contains("\r  [", capturedOutput.ToString())
        Assert.Contains("[TrueToFalse Overall 1/3]", capturedOutput.ToString())
        Assert.Contains("Overall 3/3]", capturedOutput.ToString())
        Assert.False(
            System.Text.RegularExpressions.Regex.IsMatch(
                capturedOutput.ToString(),
                $@"ETA: [^\r\n]*{System.Text.RegularExpressions.Regex.Escape(Environment.NewLine)}\r  \["))
        Assert.True(
            System.Text.RegularExpressions.Regex.IsMatch(
                capturedOutput.ToString(),
                @"\[TrueToFalse Overall 1/3\] ln\. \d+ {2,}-> KILLED"))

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
            System.Text.RegularExpressions.Regex.Matches(relationalOutput.ToString(), "Building rewritten mutation test project:").Count
        Assert.Equal(0, relationalBuildCount)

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
            System.Text.RegularExpressions.Regex.Matches(relationalReversalOutput.ToString(), "Building rewritten mutation test project:").Count
        Assert.Equal(0, relationalReversalBuildCount)

        let arithmeticWorkspace =
            match createWorkspace { config with TimeoutSeconds = defaultTestTimeoutSeconds - 1; Categories = [ MutationCategory.Arithmetic ] } with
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
            System.Text.RegularExpressions.Regex.Matches(arithmeticOutput.ToString(), "Building rewritten mutation test project:").Count
        Assert.Equal(1, arithmeticBuildCount)
        Assert.Contains("  [", arithmeticOutput.ToString())
        Assert.DoesNotContain("\r  [", arithmeticOutput.ToString())
        Assert.DoesNotContain("\rPreparing isolated batch", arithmeticOutput.ToString())
        Assert.DoesNotContain("\rBuilding rewritten mutation test project:", arithmeticOutput.ToString())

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
            System.Text.RegularExpressions.Regex.Matches(conditionalOutput.ToString(), "Building rewritten mutation test project:").Count
        Assert.Equal(0, conditionalBuildCount)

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
            System.Text.RegularExpressions.Regex.Matches(optionOutput.ToString(), "Building rewritten mutation test project:").Count
        Assert.Equal(0, optionBuildCount)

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
            System.Text.RegularExpressions.Regex.Matches(returnListOutput.ToString(), "Building rewritten mutation test project:").Count
        Assert.Equal(0, returnListBuildCount)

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
            System.Text.RegularExpressions.Regex.Matches(controlFlowOutput.ToString(), "Building rewritten mutation test project:").Count
        Assert.Equal(0, controlFlowBuildCount)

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
            System.Text.RegularExpressions.Regex.Matches(failureOutput.ToString(), "Building rewritten mutation test project:").Count
        Assert.Equal(0, failedBuildCount)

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
            System.Text.RegularExpressions.Regex.Matches(controlFlowFailureOutput.ToString(), "Building rewritten mutation test project:").Count
        Assert.Equal(0, failedControlFlowBuildCount)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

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

        let rewrittenSource = applyBuiltInMutations batchFile
        let script = rewrittenSource + "\nprintfn \"%b,%b,%b,%b\" (greater 1 1) (greaterOrEqual 1 1) (less 1 1) (lessOrEqual 1 1)\n"
        File.WriteAllText(scriptPath, script)

        let runtimeIndex mutationKind =
            batchFile.Candidates
            |> List.find (fun indexed -> indexed.Candidate.Kind = BuiltIn mutationKind)
            |> fun indexed -> string indexed.ActivationId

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
            Sabota.Report.createMutationResult greaterCandidate source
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

        let rewrittenSource = applyBuiltInMutations batchFile
        let script =
            rewrittenSource
            + "\nprintfn \"%b,%b,%b,%b,%b,%b\" (greater 2 1) (greater 1 1) (greater 1 2) (less 1 2) (less 1 1) (less 2 1)\n"
        File.WriteAllText(scriptPath, script)

        let runtimeIndex mutationKind =
            batchFile.Candidates
            |> List.find (fun indexed -> indexed.Candidate.Kind = BuiltIn mutationKind)
            |> fun indexed -> string indexed.ActivationId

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
            Sabota.Report.createMutationResult greaterCandidate source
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

        let rewrittenSource = applyBuiltInMutations batchFile
        let script = rewrittenSource + "\nprintfn \"%d,%d,%d\" (calculate 2 3 4) (subtract 2 1) (divide 8 2)\n"
        File.WriteAllText(scriptPath, script)

        let runtimeIndex line mutationKind =
            batchFile.Candidates
            |> List.find (fun indexed ->
                indexed.Candidate.Kind = BuiltIn mutationKind
                && indexed.Candidate.Range.StartLine = line)
            |> fun indexed -> string indexed.ActivationId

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
            Sabota.Report.createMutationResult originalCandidate source
                { Status = Killed
                  Interpretation = originalCandidate.SurvivorInterpretation }

        Assert.Equal("+", result.Original)
        Assert.Equal("-", result.Mutated)
        Assert.DoesNotContain("SABOTA_", result.PreviewOriginal)
        Assert.DoesNotContain("SABOTA_", result.PreviewMutated)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact(Skip="TODO too slow")>]
let ``31. crossing Arithmetic mutation-site ranges fail clearly`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let file = Path.Combine(baseDir, "crossing-arithmetic.fs")
    let source = "let calculate x y z = x + y * z"

    try
        File.WriteAllText(file, source)
        let candidates =
            Sabota.Discovery.discoverMutationsForFile Map.empty file [ MutationCategory.Arithmetic ]

        let withMutationSiteRange (candidate: Mutation) startColumn endColumn : Mutation =
            { candidate with
                MutationSiteRange = Some(Range.mkRange file (Position.mkPos 1 startColumn) (Position.mkPos 1 endColumn)) }

        let plusCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.PlusToMinus)
        let timesCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.TimesToDivide)
        let discoveries: SourceFileWithDiscoveredCandidates list =
            [ { File = file
                Source = source
                Candidates =
                    [ withMutationSiteRange plusCandidate 23 29
                      withMutationSiteRange timesCandidate 27 31 ] } ]
        let batchFile = assignActivationIds discoveries |> List.head

        let error = Assert.Throws<ArgumentException>(fun () -> applyBuiltInMutations batchFile |> ignore)

        Assert.Contains("overlap", error.Message)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``34. crossing Conditional mutation-site ranges fail clearly`` () =
    let file = "crossing-conditional.fs"
    let source = "let combine left middle right = left && middle || right"
    let candidates =
        TestApp.parseSource source
        |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories file
        |> List.map (enrich Map.empty)

    let andCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.AndToOr)
    let orCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.OrToAnd)
    let andStart = source.IndexOf("&&", StringComparison.Ordinal)
    let orStart = source.IndexOf("||", StringComparison.Ordinal)
    let withMutationSiteRange (candidate: Mutation) startOffset endOffset : Mutation =
        { candidate with
            MutationSiteRange = Some(Range.mkRange file (Position.mkPos 1 startOffset) (Position.mkPos 1 endOffset)) }

    let discoveries: SourceFileWithDiscoveredCandidates list =
        [ { File = file
            Source = source
            Candidates =
                [ withMutationSiteRange andCandidate andStart (orStart + 1)
                  withMutationSiteRange orCandidate (andStart + 1) source.Length ] } ]
    let batchFile = assignActivationIds discoveries |> List.head

    let error = Assert.Throws<ArgumentException>(fun () -> applyBuiltInMutations batchFile |> ignore)

    Assert.Contains("Conditional", error.Message)
    Assert.Contains("overlap", error.Message)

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
        let rewrittenSource = applyBuiltInMutations batchFile
        File.WriteAllText(scriptPath, rewrittenSource + "\nprintfn \"%A,%d\" (nested 1) evaluations\n")

        Assert.Equal("Some (Some 1),1", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Option None)
        Assert.Equal("Some (Some 1),1", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Option (Some "999"))
        Assert.Equal("None,0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Option (Some(string outerCandidate.
                                                                                                                    ActivationId
                                                                                                        )))
        Assert.Equal("Some None,0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.Option (Some(string innerCandidate.
                                                                                                                         ActivationId
                                                                                                             )))
    finally
        TestApp.CleanSimulatedEnvironment baseDir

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
        let rewrittenSource = applyBuiltInMutations batchFile
        File.WriteAllText(scriptPath, rewrittenSource)

        Assert.Equal("[[1; 2]],1", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ReturnListValue None)
        Assert.Equal("[[1; 2]],1", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ReturnListValue (Some "999"))
        Assert.Equal("[],0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ReturnListValue (Some(string outerCandidate.
                                                                                                                           ActivationId
                                                                                                               )))
        Assert.Equal("[[]],0", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ReturnListValue (Some(string innerCandidate.
                                                                                                                             ActivationId
                                                                                                                 )))
    finally
        TestApp.CleanSimulatedEnvironment baseDir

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

        let rewrittenSource = applyBuiltInMutations batchFile
        File.WriteAllText(
            scriptPath,
            rewrittenSource
            + "\nprintfn \"%A,%A,%A,%A\" (observeNested false false) (observeNested true true) (observeNegated true) (observeNegated false)\n")

        Assert.Equal("(0, 1),(1, 2),(0, 1),(1, 1)", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ControlFlow None)
        Assert.Equal("(0, 1),(1, 2),(0, 1),(1, 1)", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ControlFlow (Some "999"))
        Assert.Equal("(1, 1),(0, 2),(0, 1),(1, 1)", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ControlFlow (Some(string outerCandidate.
                                                                                                                                              ActivationId
                                                                                                                                  )))
        Assert.Equal("(0, 2),(0, 1),(0, 1),(1, 1)", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ControlFlow (Some(string innerCandidate.
                                                                                                                                              ActivationId
                                                                                                                                  )))
        Assert.Equal("(0, 1),(1, 2),(1, 1),(0, 1)", runFSharpScriptWithMutationIndex scriptPath MutationCategory.ControlFlow (Some(string notCandidate.
                                                                                                                                              ActivationId
                                                                                                                                  )))
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``console status messages are suppressed in overwrite mode and appended otherwise`` () =
    let originalOutput = Console.Out
    use capturedOutput = new StringWriter()

    try
        Console.SetOut(capturedOutput)
        Sabota.Console.configureOutput true
        Sabota.Console.printMessage ConsoleColor.Cyan "Long setup message"
        Sabota.Console.printMessage ConsoleColor.Cyan "Short"
        Sabota.Console.finishOutputLine ()
        Sabota.Console.configureOutput false
        Sabota.Console.printMessage ConsoleColor.Cyan "Append"
    finally
        Sabota.Console.configureOutput false
        Console.SetOut(originalOutput)

    Assert.Equal($"Append{Environment.NewLine}", capturedOutput.ToString())

