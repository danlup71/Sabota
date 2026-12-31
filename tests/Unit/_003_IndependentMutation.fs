[<Xunit.Collection("Console output")>]
module Tests._003_IndependentMutation

open System
open System.Collections.Concurrent
open System.Diagnostics
open System.IO
open System.Threading
open System.Threading.Tasks
open FSharp.Compiler.Text
open Sabota.Types.AliasTypes
open Sabota.Types.MutationTypes
open Sabota.Types.DiagnosticTypes
open Sabota.Model.CompilerDiagnostics
open Sabota.Execution.Workspace
open Sabota.Types.WorkspaceTypes
open Xunit
open Sabota.Types.MutationCandidates
open Sabota.Mutation.Mutator
open Sabota.Types.MutatorTypes
open Sabota.Model.Performance
open Sabota.Model.Progress
open Sabota.Execution.WorkspaceParallel
open Sabota.Types.MutationDefinitions
open Sabota.Infrastructure.Files
open Sabota.Types.FilesTypes
open Sabota.Types.CompilerDiagnosticsTypes
open TestApp
open Mock

type private ProgressOutputCapture() =
    inherit StringWriter()

    let outputLock = obj ()
    let outputChanged = new AutoResetEvent(false)

    member this.Snapshot() = lock outputLock (fun () -> this.ToString())

    member this.WaitUntil(predicate: string -> bool, timeout: TimeSpan) =
        let stopwatch = Stopwatch.StartNew()
        let mutable matched = false

        while not matched && stopwatch.Elapsed < timeout do
            let output = this.Snapshot()

            if predicate output then
                matched <- true
            else
                let remaining = timeout - stopwatch.Elapsed
                if remaining > TimeSpan.Zero then
                    outputChanged.WaitOne remaining |> ignore

        matched

    override this.Write(value: string) =
        Monitor.Enter outputLock
        try
            base.Write(value)
        finally
            Monitor.Exit outputLock
        outputChanged.Set() |> ignore

    override this.Write(value: char) =
        Monitor.Enter outputLock
        try
            base.Write(value)
        finally
            Monitor.Exit outputLock
        outputChanged.Set() |> ignore

    override this.WriteLine() =
        Monitor.Enter outputLock
        try
            base.WriteLine()
        finally
            Monitor.Exit outputLock
        outputChanged.Set() |> ignore

    override this.WriteLine(value: string) =
        Monitor.Enter outputLock
        try
            base.WriteLine(value)
        finally
            Monitor.Exit outputLock
        outputChanged.Set() |> ignore

    override this.Dispose(disposing: bool) =
        if disposing then
            outputChanged.Dispose()

        base.Dispose(disposing)

let private etaValues (output: string) =
    output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
    |> Array.choose (fun line ->
        let etaPosition = line.IndexOf("ETA: ", StringComparison.Ordinal)
        if etaPosition < 0 then
            None
        else
            let eta = line.Substring(etaPosition + "ETA: ".Length)
            if String.IsNullOrWhiteSpace eta then None else Some eta)

// --- createWorkFolder tests ---

[<Fact>]
let ``01. when work folder is created, directory exists with run and sabota in path`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let fileSystem = ioMock.InMemoryFileSystem

    // Act
    let workFolder = createWorkFolder fileSystem.IO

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
    let workFolder = createWorkFolder fileSystem.IO

    // Assert
    Assert.True(fileSystem.IO.Directory.Exists sabotaDir)
    Assert.StartsWith(sabotaDir, workFolder)

// --- copyProjectToWorkFolder tests ---

[<Fact>]
let ``03. when project is copied to work folder, source files are present`` () =
    // Arrange
    let ioMock = IoMock.Create()
                 |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name |]
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent [| "let x = 1" |]

    // Act
    let workProject = copyProjectToWorkFolder ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestWorkFolder

    // Assert
    IoMock.Assert_Exist_Project workProject ioMock
    IoMock.Assert_Exist_File workProject Stub.SourceFile1Name ioMock

[<Fact>]
let ``04. when project is copied to work folder, file content is preserved`` () =
    // Arrange
    let originalContent = "let a = true\nlet b = false"
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj Stub.TestProjectContent [| originalContent |]

    // Act
    let workProject = copyProjectToWorkFolder ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestWorkFolder

    // Assert
    IoMock.Assert_File_Content workProject Stub.SourceFile1Name originalContent ioMock

// --- mapFileToWorkFolder tests ---

[<Fact>]
let ``05. when source file path is mapped to work folder, filename is preserved`` () =
    // Arrange
    let io = IoMock.Create().InMemoryFileSystem.IO
    let originalFile = Path.Combine(Stub.TestSourceDirectory, Stub.SourceFile1Name)
    let expectedWorkFile = Path.Combine(Stub.TestWorkFolder, Stub.SourceFile1Name)

    // Act
    let workFile = mapFileToWorkFolder io originalFile Stub.TestSourceDirectory Stub.TestWorkFolder

    // Assert
    Assert.Equal(expectedWorkFile, workFile)

// --- deleteWorkFolder tests ---

[<Fact>]
let ``06. when work folder is deleted, directory is removed`` () =
    // Arrange
    let ioMock = IoMock.Create()
                 |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name |]
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent [| "let value = 1" |]

    // Act
    deleteWorkFolder ioMock.InMemoryFileSystem.IO Stub.TestSourceDirectory

    // Assert
    IoMock.Assert_Not_Exist_Folder Stub.TestSourceDirectory ioMock

[<Fact>]
let ``07. when non-existent path is deleted, no error occurs`` () =
    // Arrange
    let ioMock = IoMock.Create()

    // Act & Assert - should not throw
    deleteWorkFolder ioMock.InMemoryFileSystem.IO Stub.TestWorkFolder

// --- applyMutation tests ---

[<Fact>]
let ``08. when true to false mutation is applied, file contains false`` () =
    // Arrange
    let source = "let flag = true"
    let ioMock = IoMock.Create()
                 |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name |]
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent [| source |]
    let mutation = TestApp.GenerateMutation source ioMock.File[0] (BuiltIn BuiltInMutation.TrueToFalse)

    // Act
    applyMutation ioMock.InMemoryFileSystem.IO mutation

    // Assert
    IoMock.Assert_File_Content ioMock.Project Stub.SourceFile1Name "let flag = false" ioMock

[<Fact>]
let ``09. when false to true mutation is applied, file contains true`` () =
    // Arrange
    let source = "let flag = false"
    let ioMock = IoMock.Create()
                 |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name |]
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent [| source |]
    let mutation = TestApp.GenerateMutation source ioMock.File[0] (BuiltIn BuiltInMutation.FalseToTrue)

    // Act
    applyMutation ioMock.InMemoryFileSystem.IO mutation

    // Assert
    IoMock.Assert_File_Content ioMock.Project Stub.SourceFile1Name "let flag = true" ioMock

[<Fact>]
let ``10. when equality to inequality mutation is applied, operator changes`` () =
    // Arrange
    let source = "let isEqual x y = x = y"
    let ioMock = IoMock.Create()
                 |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name |]
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent [| source |]
    let mutation = TestApp.GenerateMutation source ioMock.File[0] (BuiltIn BuiltInMutation.EqualityToInequality)

    // Act
    applyMutation ioMock.InMemoryFileSystem.IO mutation

    // Assert
    IoMock.Assert_File_Content ioMock.Project Stub.SourceFile1Name "let isEqual x y = x <> y" ioMock

[<Fact>]
let ``11. when mutation is applied, surrounding code is preserved`` () =
    // Arrange
    let source = "module TestModule\nlet a = 1\nlet flag = true\nlet b = 2"
    let ioMock = IoMock.Create()
                 |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name |]
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent [| source |]
    let mutation = TestApp.GenerateMutation source ioMock.File[0] (BuiltIn BuiltInMutation.TrueToFalse)

    // Act
    applyMutation ioMock.InMemoryFileSystem.IO mutation

    // Assert
    IoMock.Assert_File_Content ioMock.Project Stub.SourceFile1Name "module TestModule\nlet a = 1\nlet flag = false\nlet b = 2" ioMock

// --- Independent mutation execution tests ---

[<Fact>]
let ``12. when multiple files are copied to work folder, each maintains distinct content`` () =
    // Arrange
    let content1 = "let a = true"
    let content2 = "let b = false"
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name; Stub.SourceFile2Name |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj Stub.TestProjectContent [| content1; content2 |]

    // Act
    let workProject = copyProjectToWorkFolder ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestWorkFolder

    // Assert
    IoMock.Assert_File_Content workProject Stub.SourceFile1Name content1 ioMock
    IoMock.Assert_File_Content workProject Stub.SourceFile2Name content2 ioMock
    IoMock.Assert_File_Content ioMock.Project Stub.SourceFile1Name content1 ioMock
    IoMock.Assert_File_Content ioMock.Project Stub.SourceFile2Name content2 ioMock

[<Fact>]
let ``13. when candidate is enriched, original and replacement are set from mutation kind`` () =
    // Arrange Act
    TestApp.GenerateMutation "let flag = true" Stub.TestFsName (BuiltIn BuiltInMutation.TrueToFalse)
    // Assert
    |> TestApp.Assert_Enriched_Original "true"
    |> TestApp.Assert_Enriched_Replacement "false"

[<Fact>]
let ``14. when candidate is enriched, metadata fields are preserved`` () =
    // Arrange
    let candidate =
        "let isEqual x y = x = y"
        |> TestApp.parseSource
        |> Sabota.Discovery.Visitor.findMutationCandidates (IoMock.Create().InMemoryFileSystem.IO) Map.empty Stub.AllMutationCategories Stub.CustomFsName
        |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.EqualityToInequality)

    // Act
    candidate|> enrich Map.empty
    
    // Assert
    |> TestApp.Assert_Enriched_Metadata_Preserved candidate

// --- ReturnListValueToEmpty mutation tests ---

[<Fact>]
let ``15. when ReturnListValueToEmpty mutation is applied to a list argument, it becomes empty`` () =
    // Keep a space before [0]: without it, the brackets are parsed as indexing rather than a list argument.
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [| Stub.TestFsName |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj Stub.TestProjectContent [| Stub.ListArgumentSource |]
        |> IoMock.GenerateMutationList Stub.ListArgumentSource (BuiltIn BuiltInMutation.ReturnListValueToEmpty)

    // Act
    ioMock.Mutations
    |> List.head
    |> applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    IoMock.Assert_File_Content_Contains ioMock.Project Stub.TestFsName "returnCollection []" ioMock

[<Fact>]
let ``16. when ReturnListValueToEmpty mutation is applied on multiline source, leading identifier is preserved`` () =
    // Regression test: when the F# compiler range for ArrayOrListComputed spans
    // multiple lines, the mutation should still preserve the leading identifier
    // before the '[' bracket.
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName [| Stub.TestFsName |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj Stub.TestProjectContent [| Stub.MultilineListWithIndexedAccessSource |]
        |> IoMock.GenerateMutationList Stub.MultilineListWithIndexedAccessSource (BuiltIn BuiltInMutation.ReturnListValueToEmpty)

    // Act
    ioMock.Mutations
    |> List.head
    |> applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    IoMock.Assert_File_Content_Contains ioMock.Project Stub.TestFsName "returnCollection = []" ioMock

[<Fact>]
let ``17. when candidates span files, runtime selectors are unique and execution keeps original metadata`` () =
    // Arrange
    let firstCandidates =
        [ createBooleanCandidate Stub.RuntimeSelectorFirstFileName Stub.RuntimeSelectorFirstSource 1 BuiltInMutation.TrueToFalse "true" "false"
          createBooleanCandidate Stub.RuntimeSelectorFirstFileName Stub.RuntimeSelectorFirstSource 2 BuiltInMutation.FalseToTrue "false" "true" ]
    let secondCandidate =
        createBooleanCandidate Stub.RuntimeSelectorSecondFileName Stub.RuntimeSelectorSecondSource 1 BuiltInMutation.TrueToFalse "true" "false"
    let discoveries: SourceFileWithDiscoveredCandidates list =
        [ { File = Stub.RuntimeSelectorFirstFileName; Source = Stub.RuntimeSelectorFirstSource; Candidates = firstCandidates }
          { File = Stub.RuntimeSelectorSecondFileName; Source = Stub.RuntimeSelectorSecondSource; Candidates = [ secondCandidate ] } ]

    // Act
    let batchFiles = assignActivationIds discoveries
    let rewrittenFirst = applyBuiltInMutations batchFiles[0]
    let rewrittenSecond = applyBuiltInMutations batchFiles[1]

    // Assert
    let runtimeIndices = batchFiles |> List.collect _.Candidates |> List.map _.ActivationId
    Assert.Equal<int list>([ 1; 2; 3 ], runtimeIndices)
    Assert.Contains(Stub.RuntimeSelectorFirstOutput, rewrittenFirst)
    Assert.Contains(Stub.RuntimeSelectorSecondOutput, rewrittenFirst)
    Assert.Contains(Stub.RuntimeSelectorThirdOutput, rewrittenSecond)

    let originalCandidate = batchFiles[0].Candidates[0].Candidate
    let result = mockMutationResult originalCandidate MutationStatus.Survived
    Assert.Equal(originalCandidate.Id, result.MutationId)
    Assert.Equal(originalCandidate.File, result.File)
    Assert.Equal(originalCandidate.Original, result.Original)
    Assert.Equal(originalCandidate.Replacement, result.Mutated)

[<Fact>]
let ``18. when custom candidate source ranges partially overlap, mutation rewrites fail clearly`` () =
    // Arrange
    let batchFile =
        assignActivationIds
            [ { File = "overlap.fs"
                Source = "alpha-beta"
                Candidates =
                    [ createCustomCandidate "overlap.fs" "alpha-beta" 1 "AlphaToFirst" "alpha-" "first"
                      createCustomCandidate "overlap.fs" "alpha-beta" 2 "BetaToSecond" "-beta" "second" ] } ]
        |> List.head

    // Assert
    TestApp.Assert_ThrowErrors (fun () -> applyCustomMutations batchFile) [ "overlap"; "cannot be combined" ]

[<Fact>]
let ``19. nested-site mutation rejects crossing ranges separated by a nested range`` () =
    // Arrange
    let batchFile =
        createBatchFileWithFakeMutationRanges "crossing-nested-sites.fs" "abcdefghijklmnop"
            [ (1, 0, 10); (2, 2, 3); (3, 5, 12) ]

    // Assert
    TestApp.Assert_ThrowErrors (fun () -> applyBuiltInMutations batchFile) [ "1 and 3"; "crossing-nested-sites.fs" ]

[<Fact>]
let ``20. nested-site mutation rejects identical ranges`` () =
    // Arrange
    let batchFile =
        createBatchFileWithFakeMutationRanges "identical-nested-sites.fs" "abcdefgh" [ (7, 1, 5); (9, 1, 5) ]

    // Assert
    TestApp.Assert_ThrowErrors (fun () -> applyBuiltInMutations batchFile) [ "7 and 9"; "identical-nested-sites.fs" ]

[<Fact>]
let ``21. nested-site mutation allows nested shared boundaries and disjoint ranges`` () =
    // Arrange
    let batchFile =
        createBatchFileWithFakeMutationRanges "valid-nested-sites.fs" "abcdefghijklmnopqrst"
            [ (1, 0, 12)
              (2, 0, 9)
              (3, 3, 9)
              (4, 3, 6)
              (5, 12, 15)
              (6, 16, 19) ]

    // Act
    let rewrittenSource = applyBuiltInMutations batchFile

    // Assert
    for candidate in batchFile.Candidates do
        let expectedSelector =
            $"GetEnvironmentVariable(\"SABOTA_ARITHMETIC\") = \"{candidate.ActivationId}\""
        Assert.Contains(expectedSelector, rewrittenSource)

[<Fact>]
let ``22. nested-site mutation preserves exact output for nested and disjoint sites`` () =
    // Arrange
    let batchFile =
        createBatchFileWithFakeMutationRanges "nested-disjoint-sites.fs" Stub.NestedDisjointSitesSource
            [ (1, 2, 10); (2, 5, 7); (3, 12, 17) ]

    // Act
    let rewrittenSource = applyBuiltInMutations batchFile

    // Assert
    Assert.Equal(Stub.NestedDisjointSitesRewrittenSource, rewrittenSource)

[<Theory>]
[<InlineData("\n")>]
[<InlineData("\r\n")>]
let ``23. nested-site mutation preserves exact multiline output and source line endings`` (newline: string) =
    // Arrange
    let file = "nested-multiline-sites.fs"
    let source = $"first +{newline}    second"
    let parentRange = Range.mkRange file (Position.mkPos 1 0) (Position.mkPos 2 10)
    let childRange = Range.mkRange file (Position.mkPos 2 4) (Position.mkPos 2 10)
    let batchFile =
        assignActivationIds
            [ { File = file
                Source = source
                Candidates =
                    [ fakeCandidate file 1 parentRange source "mutated-1"
                      fakeCandidate file 2 childRange "second" "mutated-2" ] } ]
        |> List.head

    // Act
    let rewrittenSource = applyBuiltInMutations batchFile

    // Assert
    let selector = getMutationSelectorEnvironmentVariableName ReturnListValue
    let expectedSource =
        $"(if System.Environment.GetEnvironmentVariable(\"{selector}\") = \"1\" then{newline}    (mutated-1){newline} else{newline}    (first +{newline}        (if System.Environment.GetEnvironmentVariable(\"{selector}\") = \"2\" then (mutated-2) else (second))))"

    Assert.Equal(expectedSource, rewrittenSource)

[<Theory>]
[<InlineData("\n")>]
[<InlineData("\r\n")>]
let ``24. custom mutation preserves exact multiline alternatives and their source locations`` (newline: string) =
    // Arrange
    let file = "custom-multiline-alternatives.fs"
    let source = $"alpha +{newline}    beta"
    let siteRange = Range.mkRange file (Position.mkPos 1 0) (Position.mkPos 2 8)
    let candidates = [ fakeCustomCandidate file 1 siteRange "AlphaToBeta" "Product.Choice" source "beta"
                       fakeCustomCandidate file 2 siteRange "BetaToGamma" "Product.Choice" source "gamma" ]

    // Act
    let batchFile = assignActivationIds [ { File = file; Source = source; Candidates = candidates } ] |> List.head
    let rewrittenFile = applyCustomMutations batchFile

    // Assert
    let selector = getMutationSelectorEnvironmentVariableName MutationCategory.Custom
    Assert.Equal($"(if System.Environment.GetEnvironmentVariable(\"{selector}\") = \"1\" then{newline}    (beta){newline} else if System.Environment.GetEnvironmentVariable(\"{selector}\") = \"2\" then{newline}    (gamma){newline} else{newline}    (alpha +{newline}        beta))"
                 , rewrittenFile.Source)
    TestApp.Assert_ActivationIds [ 1; 2 ] rewrittenFile
    TestApp.Assert_ThrowErrors (fun () -> applyBuiltInMutations batchFile) [ "Custom"; "applyCustomMutations" ]

    let sourceMap = { File = file; RewrittenSource = rewrittenFile }
    for location in rewrittenFile.CandidateLocations do
        let expectedReplacement = if location.ActivationId = 1 then "beta" else "gamma"
        TestApp.Assert_locationExpression location expectedReplacement rewrittenFile
        TestApp.Assert_Diagnostic sourceMap location

[<Fact>]
let ``25. when Boolean candidates are discovered from source, rewrite selectors are valid F#`` () =
    // Arrange
    let file = Stub.TestFsName
    let source = "module TestModule\r\nlet first = true\r\nlet second = false"
    let candidates = TestApp.GenerateMutations source file
                        [ BuiltIn BuiltInMutation.TrueToFalse
                          BuiltIn BuiltInMutation.FalseToTrue ]

    // Act
    let batchFile = assignActivationIds [ { File = file; Source = source; Candidates = candidates } ]
                    |> List.head
    let rewrittenSource = applyBuiltInMutations batchFile

    // Assert
    Assert.Contains("then (false) else (true)", rewrittenSource)
    Assert.Contains("then (true) else (false)", rewrittenSource)
    TestApp.Assert_CanParse rewrittenSource file

[<Fact>]
let ``26. overlapping equality mutation-site ranges fail clearly`` () =
    // Arrange
    let file = "overlapping-equality.fs"
    let source = "let compare x y = x = y"
    let equalityCandidate = TestApp.GenerateMutation source file (BuiltIn BuiltInMutation.EqualityToInequality)
    let comparisonRange =
        equalityCandidate.MutationSiteRange
        |> Option.defaultWith (fun () -> failwith "Expected an equality mutation-site range.")
    let conflictingCandidate = fakeEqualityCandidate equalityCandidate comparisonRange "x = y" "true"
    let batchFile =
        assignActivationIds
            [ { File = file
                Source = source
                Candidates = [ equalityCandidate; conflictingCandidate ] } ]
        |> List.head

    // Act
    let applyMutationBatch () = applyBuiltInMutations batchFile

    // Assert
    TestApp.Assert_ThrowErrors applyMutationBatch [ "overlap" ]

[<Fact>]
let ``27. qualified Conditional operator functions receive matching function replacements`` () =
    let file = "qualified-conditional.fs"
    let source = "let qualified left right = LanguagePrimitives.op_BooleanAnd(left, right)"
    let batchFile = createMutationBatchFile file source [ MutationCategory.Conditional ]

    Assert.Single(batchFile.Candidates) |> ignore

    let rewrittenSource = applyBuiltInMutations batchFile

    Assert.Contains("LanguagePrimitives.op_BooleanAnd", rewrittenSource)
    Assert.Contains("Operators.op_BooleanOr", rewrittenSource)

[<Fact>]
let ``28. discovered candidates are partitioned by category without changing their source metadata`` () =
    // Arrange
    let file = "category-partition.fs"
    let source = "let enabled = true\nlet disabled = false\nlet equal = 1 = 1"
    let candidates = TestApp.GenerateMutations source file
                            [ BuiltIn BuiltInMutation.TrueToFalse
                              BuiltIn BuiltInMutation.FalseToTrue
                              BuiltIn BuiltInMutation.EqualityToInequality ]
    let discoveries: SourceFileWithDiscoveredCandidates list =
        [ { File = file; Source = source; Candidates = candidates }
          { File = "empty.fs"; Source = "let value = 42"; Candidates = [] } ]

    // Act
    let categoryDiscoveries = partitionMutationFilesByCategory discoveries

    // Assert
    Assert.Equal(2, categoryDiscoveries.Length)
    TestApp.Assert_PartitionedCategory_Candidates file source candidates categoryDiscoveries MutationCategory.Boolean
    TestApp.Assert_PartitionedCategory_Candidates file source candidates categoryDiscoveries MutationCategory.Equality

[<Fact>]
let ``29. custom definitions share one category batch and runtime index space`` () =
    // Arrange
    let file = "custom-category-batch.fs"
    let source = "let first = alpha\nlet second = beta\nlet enabled = true"
    let candidates = [ createCustomCandidate file source 1 "AlphaToBeta" "alpha" "beta"
                       createCustomCandidate file source 2 "BetaToGamma" "beta" "gamma"
                       createBooleanCandidate file source 1 TrueToFalse "true" "false" ]
    let discoveries: SourceFileWithDiscoveredCandidates list = [ { File = file; Source = source; Candidates = candidates } ]

    // Act
    let categoryDiscoveries = partitionMutationFilesByCategory discoveries

    // Assert
    Assert.Equal(2, categoryDiscoveries.Length)
    TestApp.Assert_Category_SelectorAndMutationKinds
        "SABOTA_CUSTOM" [ MutationKind.Custom "AlphaToBeta"; MutationKind.Custom "BetaToGamma" ] categoryDiscoveries MutationCategory.Custom
    TestApp.Assert_ActivationIds_From_DiscoveryList [ 1; 2 ] categoryDiscoveries MutationCategory.Custom
    TestApp.Assert_Category_SelectorAndMutationKinds
        "SABOTA_BOOLEAN" [ BuiltIn TrueToFalse ] categoryDiscoveries MutationCategory.Boolean

[<Fact>]
let ``30. custom rewrite locations map generated selector ranges to unique runtime indexes`` () =
    // Arrange
    let file = "custom-source-map.fs"
    let source = "let first = alpha\nlet second = beta"
    let candidates = [ createCustomCandidate file source 1 "AlphaToBeta" "alpha" "beta"
                       createCustomCandidate file source 2 "BetaToGamma" "beta" "gamma" ]
    let batchFile = assignActivationIds [ { File = file; Source = source; Candidates = candidates } ] |> List.head
                    
    // Act
    let rewrittenFile = applyCustomMutations batchFile

    // Assert
    TestApp.Assert_ActivationIds [ 1; 2 ] rewrittenFile
    let sourceMap = { File = file; RewrittenSource = rewrittenFile }
    for location in rewrittenFile.CandidateLocations do
        TestApp.Assert_locationExpression
            location $"GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"{location.ActivationId}\"" rewrittenFile
        TestApp.Assert_Diagnostic sourceMap location
    TestApp.Assert_Ambiguous_Diagnostic_Attribution sourceMap rewrittenFile.CandidateLocations.Head 99

[<Fact>]
let ``31. custom candidates sharing a source range keep separate selector and diagnostic locations`` () =
    // Arrange
    let file = "custom-same-range.fs"
    let source = "let value = alpha"
    let candidates = [ createCustomCandidate file source 1 "AlphaToBeta" "alpha" "beta"
                       createCustomCandidate file source 2 "AlphaToGamma" "alpha" "gamma" ]
    let batchFile = assignActivationIds [ { File = file; Source = source; Candidates = candidates } ]|> List.head

    // Act
    let rewrittenFile = applyCustomMutations batchFile

    // Assert
    Assert.Contains("GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"1\" then (beta)", rewrittenFile.Source)
    Assert.Contains("GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"2\" then (gamma)", rewrittenFile.Source)
    TestApp.Assert_ActivationIds [ 1; 2 ] rewrittenFile

    let sourceMap = { File = file; RewrittenSource = rewrittenFile }
    for location in rewrittenFile.CandidateLocations do
        let expectedReplacement = if location.ActivationId = 1 then "beta" else "gamma"
        TestApp.Assert_locationExpression location $"then ({expectedReplacement}" rewrittenFile
        TestApp.Assert_Diagnostic sourceMap location

    let firstGuardOffset = rewrittenFile.Source.IndexOf("if System.Environment.GetEnvironmentVariable", StringComparison.Ordinal)
    TestApp.Assert_Diagnostic_At_Offset (AttributedToCandidate 1) sourceMap firstGuardOffset

    let unmatchedParenthesisOffset = firstGuardOffset - 1
    TestApp.Assert_Diagnostic_At_Offset (AttributedToCandidate 1) sourceMap unmatchedParenthesisOffset

[<Fact>]
let ``32. custom batch rejects nested candidate ranges before building`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let source = "module Use\n\nlet value = alpha beta"
    let candidates =  [ createCustomCandidate Stub.CustomMutationBatchSourceFile source 1 "AlphaBetaToGamma" "alpha beta" "gamma"
                        createCustomCandidate Stub.CustomMutationBatchSourceFile source 2 "AlphaToDelta" "alpha" "delta" ]
    let batchFiles = assignActivationIds
                        [ { File = Stub.CustomMutationBatchSourceFile; Source = source; Candidates = candidates } ]

    // Act
    let result =
        buildCustomMutationBatchUntilCompiles
            ioMock.InMemoryFileSystem.IO
            (fun _ _ _ _ -> failwith "The compiler must not run when mutation-site ranges overlap.")
            Stub.TestSourceDirectory
            Stub.TestWorkFolder
            Stub.TestWorkFolder
            Stub.TestProjectName
            Stub.DefaultTestTimeoutSeconds
            batchFiles
            (instrumentCreateTimeCollector ())

    // Assert
    match result with
    | Result.Ok _ -> Assert.Fail("Expected a nested range error before building the custom batch.")
    | Result.Error error ->
        Assert.Contains("could not be applied safely", error)
        Assert.Contains("overlap", error)

[<Fact>]
let ``33. custom recovery removes only implicated candidates as later diagnostics surface`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
    let candidates =
        [ createCustomCandidate workspace.SourceFile Stub.CustomRecoveryThreeMutationSitesSource 1 "AlphaToMissing" "Alpha" "MissingAlpha"
          createCustomCandidate workspace.SourceFile Stub.CustomRecoveryThreeMutationSitesSource 2 "BetaToMissing" "Beta" "MissingBeta"
          createCustomCandidate workspace.SourceFile Stub.CustomRecoveryThreeMutationSitesSource 3 "GammaToMissing" "Gamma" "MissingGamma" ]
        |> List.map setCustomUnionTypeNameForCandidate
    let batchFiles = assignActivationIds
                        [ { File = workspace.SourceFile;Source = Stub.CustomRecoveryThreeMutationSitesSource; Candidates = candidates } ]
    let attempts = ResizeArray<int list>()
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"
    let buildBatch =
        createCustomRecoveryBuildBatch
            workspace
            workFile
            attempts
            [ 1; 2; 3 ]
            [ { ActiveRuntimeIndexes = [ 1; 2; 3 ]; Outcome = CustomRecoveryBuildFailsAt [ 1 ] }
              { ActiveRuntimeIndexes = [ 2; 3 ]; Outcome = CustomRecoveryBuildFailsAt [ 2 ] }
              { ActiveRuntimeIndexes = [ 3 ]; Outcome = CustomRecoveryBuildSucceeds } ]

    // Act
    let result =
        buildCustomMutationBatchUntilCompiles
            workspace.IO
            buildBatch
            workspace.SolutionRoot
            workspace.WorkFolder
            workspace.WorkSolutionDir
            workspace.TestProject
            60
            batchFiles
            (instrumentCreateTimeCollector ())

    // Assert
    match result with
    | Result.Error error -> Assert.Fail($"Expected recovery to remove only mapped candidates: {error}")
    | Result.Ok recoveryState ->
        Assert.Equal<int list>([ 1; 2 ], recoveryState.FailedRuntimeIndexes)
        Assert.Equal<int list>([ 3 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.ActivationId)
        Assert.Equal<int list>([ 1; 2 ], recoveryState.FailedResults |> List.map _.MutationId)
        Assert.Equal<int list list>([ [ 1; 2; 3 ]; [ 2; 3 ]; [ 3 ] ], List.ofSeq attempts)

[<Fact>]
let ``34. custom recovery keeps unrelated candidates with unresolved DU identity active`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
    let batchFiles = workspace.BatchFiles |> List.map (clearCustomUnionTypeNameForActivationId 3)
    let attempts = ResizeArray<int list>()
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"
    let buildBatch =
        createCustomRecoveryBuildBatch
            workspace
            workFile
            attempts
            [ 1; 2; 3 ]
            [ { ActiveRuntimeIndexes = [ 1; 2; 3 ]; Outcome = CustomRecoveryBuildFailsAt [ 1 ] }
              { ActiveRuntimeIndexes = [ 1; 2 ]; Outcome = CustomRecoveryBuildFailsAt [ 1 ] }
              { ActiveRuntimeIndexes = [ 2 ]; Outcome = CustomRecoveryBuildSucceeds }
              { ActiveRuntimeIndexes = [ 2; 3 ]; Outcome = CustomRecoveryBuildSucceeds } ]

    // Act
    let result =
        buildCustomMutationBatchUntilCompiles
            workspace.IO
            buildBatch
            workspace.SolutionRoot
            workspace.WorkFolder
            workspace.WorkSolutionDir
            workspace.TestProject
            60
            batchFiles
            (instrumentCreateTimeCollector ())

    // Assert
    match result with
    | Result.Error error -> Assert.Fail($"Expected recovery to ignore the unrelated unresolved DU identity: {error}")
    | Result.Ok recoveryState ->
        Assert.Equal<int list>([ 1 ], recoveryState.FailedRuntimeIndexes)
        Assert.Equal<int list>([ 2; 3 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.ActivationId)
        Assert.Equal<int list list>([ [ 1; 2; 3 ]; [ 2; 3 ] ], List.ofSeq attempts)

[<Fact>]
let ``35. custom recovery reports failures from separate sites on the same DU`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
    let candidates =
        [ createCustomCandidate workspace.SourceFile Stub.CustomRecoverySeparateSitesSameDUSource 1 "AlphaToMissing" "Alpha" "MissingAlpha"
          createCustomCandidate workspace.SourceFile Stub.CustomRecoverySeparateSitesSameDUSource 2 "BetaToMissing" "Beta" "MissingBeta"
          createCustomCandidate workspace.SourceFile Stub.CustomRecoverySeparateSitesSameDUSource 3 "GammaToMissing" "Gamma" "MissingGamma"
          createCustomCandidate workspace.SourceFile Stub.CustomRecoverySeparateSitesSameDUSource 4 "DeltaToMissing" "Delta" "MissingDelta"
          createCustomCandidate workspace.SourceFile Stub.CustomRecoverySeparateSitesSameDUSource 5 "EpsilonToMissing" "Epsilon" "MissingEpsilon" ]
    let batchFiles =
        candidates
        |> List.map setCustomRecoverySeparateSitesSameDUUnionTypeNameForCandidate
        |> fun candidates ->
            assignActivationIds
                [ { File = workspace.SourceFile; Source = Stub.CustomRecoverySeparateSitesSameDUSource; Candidates = candidates } ]
    let attempts = ResizeArray<int list>()
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"
    let buildBatch =
        createCustomRecoveryBuildBatch
            workspace
            workFile
            attempts
            [ 1; 2; 3; 4; 5 ]
            [ { ActiveRuntimeIndexes = [ 1; 2; 3; 4; 5 ]; Outcome = CustomRecoveryBuildFailsAt [ 1; 2; 3 ] }
              { ActiveRuntimeIndexes = [ 1; 2; 3 ]; Outcome = CustomRecoveryBuildFailsAt [ 1; 2; 3 ] }
              { ActiveRuntimeIndexes = [ 2; 3 ]; Outcome = CustomRecoveryBuildFailsAt [ 2; 3 ] }
              { ActiveRuntimeIndexes = [ 3 ]; Outcome = CustomRecoveryBuildFailsAt [ 3 ] }
              { ActiveRuntimeIndexes = [ 2 ]; Outcome = CustomRecoveryBuildFailsAt [ 2 ] }
              { ActiveRuntimeIndexes = [ 1 ]; Outcome = CustomRecoveryBuildFailsAt [ 1 ] }
              { ActiveRuntimeIndexes = []; Outcome = CustomRecoveryBuildSucceeds }
              { ActiveRuntimeIndexes = [ 4; 5 ]; Outcome = CustomRecoveryBuildSucceeds } ]

    // Act
    let result =
        buildCustomMutationBatchUntilCompiles
            workspace.IO
            buildBatch
            workspace.SolutionRoot
            workspace.WorkFolder
            workspace.WorkSolutionDir
            workspace.TestProject
            60
            batchFiles
            (instrumentCreateTimeCollector ())

    // Assert
    match result with
    | Result.Error error -> Assert.Fail($"Expected recovery to isolate the three implicated candidates: {error}")
    | Result.Ok recoveryState ->
        Assert.Equal<int list>([ 1; 2; 3 ], recoveryState.FailedRuntimeIndexes)
        Assert.Equal<int list>([ 4; 5 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.ActivationId)
        Assert.Equal<int list>([ 1; 2; 3 ], recoveryState.FailedResults |> List.map _.MutationId)
        Assert.All(recoveryState.FailedResults, fun result -> Assert.Equal(MutationStatus.BuildFailed, result.Outcome.Status))
        Assert.Equal<int list list>([ [ 1; 2; 3; 4; 5 ]; [ 4; 5 ] ], List.ofSeq attempts)

[<Fact>]
let ``36. custom recovery triages failures at separate sites even when they share a DU`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
    let candidates =
        Stub.CustomRecoverySeparateSitesSharedDUCandidateDefinitions
        |> List.mapi (fun index candidate ->
            createCustomCandidate
                workspace.SourceFile
                Stub.CustomRecoverySeparateSitesSharedDUSource
                (index + 1)
                candidate.Name
                candidate.Original
                candidate.Replacement)
        |> List.map setSharedDURecoveryUnionTypeForCandidate
    let batchFiles =
        assignActivationIds
            [ { File = workspace.SourceFile
                Source = Stub.CustomRecoverySeparateSitesSharedDUSource
                Candidates = candidates } ]
    let attempts = ResizeArray<int list>()
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"
    let buildBatch =
        createCustomRecoveryBuildBatch
            workspace
            workFile
            attempts
            [ 1; 2; 3; 4 ]
            [ { ActiveRuntimeIndexes = [ 1; 2; 3; 4 ]; Outcome = CustomRecoveryBuildFailsAt [ 1; 2; 4 ] }
              { ActiveRuntimeIndexes = [ 2; 3 ]; Outcome = CustomRecoveryBuildFailsAt [ 2 ] }
              { ActiveRuntimeIndexes = [ 3 ]; Outcome = CustomRecoveryBuildSucceeds } ]

    // Act
    let result =
        buildCustomMutationBatchUntilCompiles
            workspace.IO
            buildBatch
            workspace.SolutionRoot
            workspace.WorkFolder
            workspace.WorkSolutionDir
            workspace.TestProject
            60
            batchFiles
            (instrumentCreateTimeCollector ())

    // Assert
    match result with
    | Result.Error error -> Assert.Fail($"Expected all diagnostic-mapped candidates to be excluded before the combined retry: {error}")
    | Result.Ok recoveryState ->
        Assert.Equal<int list>([ 1; 2; 4 ], recoveryState.FailedRuntimeIndexes)
        Assert.Equal<int list>([ 3 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.ActivationId)
        Assert.Equal<int list>([ 1; 2; 4 ], recoveryState.FailedResults |> List.map _.MutationId)
        Assert.Equal<int list list>([ [ 1; 2; 3; 4 ]; [ 3 ] ], List.ofSeq attempts)

[<Fact>]
let ``37. custom recovery removes every diagnostic-mapped candidate across match sites`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
    let candidates =
        [ createCustomMatchSiteCandidate workspace.SourceFile Stub.CustomRecoveryMatchSitesAndStandaloneValueSource 1 "AlphaToFirst" "Alpha" "AlphaFirst"
          createCustomMatchSiteCandidate workspace.SourceFile Stub.CustomRecoveryMatchSitesAndStandaloneValueSource 2 "AlphaToSecond" "Alpha" "AlphaSecond"
          createCustomMatchSiteCandidate workspace.SourceFile Stub.CustomRecoveryMatchSitesAndStandaloneValueSource 3 "BetaToFirst" "Beta" "BetaFirst"
          createCustomMatchSiteCandidate workspace.SourceFile Stub.CustomRecoveryMatchSitesAndStandaloneValueSource 4 "BetaToSecond" "Beta" "BetaSecond"
          createCustomMatchSiteCandidate workspace.SourceFile Stub.CustomRecoveryMatchSitesAndStandaloneValueSource 5 "GammaToFirst" "Gamma" "GammaFirst"
          createCustomMatchSiteCandidate workspace.SourceFile Stub.CustomRecoveryMatchSitesAndStandaloneValueSource 6 "GammaToSecond" "Gamma" "GammaSecond"
          createCustomCandidate workspace.SourceFile Stub.CustomRecoveryMatchSitesAndStandaloneValueSource 7 "DeltaToOther" "Delta" "Other" ]
        |> List.map (fun candidate ->
            let unionTypeName = if candidate.Id = 7 then "Product.OtherChoice" else "Product.Choice"
            { candidate with CustomUnionTypeName = Some unionTypeName })
    let batchFiles =
        assignActivationIds
            [ { File = workspace.SourceFile
                Source = Stub.CustomRecoveryMatchSitesAndStandaloneValueSource
                Candidates = candidates } ]
    let attempts = ResizeArray<int list>()
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"
    let buildBatch =
        createCustomRecoveryBuildBatch
            workspace
            workFile
            attempts
            [ 1..7 ]
            [ { ActiveRuntimeIndexes = [ 1; 2; 3; 4; 5; 6; 7 ]; Outcome = CustomRecoveryBuildFailsAt [ 1; 3; 5 ] }
              { ActiveRuntimeIndexes = [ 2; 4; 6; 7 ]; Outcome = CustomRecoveryBuildSucceeds } ]

    // Act
    let result =
        buildCustomMutationBatchUntilCompiles
            workspace.IO
            buildBatch
            workspace.SolutionRoot
            workspace.WorkFolder
            workspace.WorkSolutionDir
            workspace.TestProject
            60
            batchFiles
            (instrumentCreateTimeCollector ())

    // Assert
    match result with
    | Result.Error error -> Assert.Fail($"Expected the combined survivor batch to compile: {error}")
    | Result.Ok recoveryState ->
        Assert.Equal<int list>([ 1; 3; 5 ], recoveryState.FailedRuntimeIndexes)
        Assert.Equal<int list>([ 2; 4; 6; 7 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.ActivationId)
        Assert.Equal<int list>([ 1; 3; 5 ], recoveryState.FailedResults |> List.map _.MutationId)
        Assert.All(recoveryState.FailedResults, fun result -> Assert.Equal(MutationStatus.BuildFailed, result.Outcome.Status))
        let expectedAttempts =
            [ [ 1; 2; 3; 4; 5; 6; 7 ]
              [ 2; 4; 6; 7 ] ]
        let formatAttempts (attemptGroups: int list list) =
            attemptGroups |> List.map (fun indexes -> String.Join(",", indexes)) |> String.concat ";"
        Assert.Equal(formatAttempts expectedAttempts, formatAttempts (List.ofSeq attempts))

[<Fact>]
let ``38. custom recovery does not reintroduce failed alternatives from the same site`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
    // Act
    let result, attempts, workFile, _, _ = runScriptedSameSiteCustomRecovery workspace

    // Assert
    match result with
    | Result.Error error -> Assert.Fail($"Expected the combined remaining alternatives to compile: {error}")
    | Result.Ok buildState ->
        Assert.Equal<int list>([ 1; 2 ], buildState.FailedRuntimeIndexes)
        Assert.Equal<int list>([ 3 ], buildState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.ActivationId)
        Assert.Equal<int list>([ 1; 2 ], buildState.FailedResults |> List.map _.MutationId)
        Assert.All(buildState.FailedResults, fun failure ->
            Assert.Equal(MutationStatus.BuildFailed, failure.Outcome.Status)
            Assert.Contains("FS0039", failure.Outcome.Interpretation))
        Assert.Equal("Alpha", buildState.FailedResults.Head.Original)
        Assert.Equal("MissingAlpha", buildState.FailedResults.Head.Mutated)
        Assert.Equal<int list list>([ [ 1; 2; 3 ]; [ 2; 3 ]; [ 3 ] ], List.ofSeq attempts)

        let generatedSource = workspace.IO.File.ReadAllText workFile
        Assert.DoesNotContain("= \"1\"", generatedSource)
        Assert.DoesNotContain("= \"2\"", generatedSource)
        Assert.Contains("= \"3\"", generatedSource)

[<Fact>]
let ``39. custom recovery stops when a compiler diagnostic cannot be mapped`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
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

        // Act
        let result =
            buildCustomMutationBatchUntilCompiles
                workspace.IO
                buildBatch
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                workspace.TestProject
                60
                workspace.BatchFiles
                (instrumentCreateTimeCollector ())

        // Assert
        match result with
        | Result.Ok _ -> Assert.Fail("Expected an unmapped diagnostic to stop custom recovery.")
        | Result.Error error ->
            Assert.Contains("could not be attributed safely", error)
            Assert.Contains("Outside.fs(1,1): error FS0001", error)
            Assert.Equal(1, buildCount)
    finally
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``40. successful initial custom build returns active candidates after one build`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
    let attempts = ResizeArray<int list>()
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"
    let buildBatch =
        createCustomRecoveryBuildBatch
            workspace
            workFile
            attempts
            [ 1; 2; 3 ]
            [ { ActiveRuntimeIndexes = [ 1; 2; 3 ]; Outcome = CustomRecoveryBuildSucceeds } ]

    // Act
    let result =
        buildCustomMutationBatchUntilCompiles
            workspace.IO
            buildBatch
            workspace.SolutionRoot
            workspace.WorkFolder
            workspace.WorkSolutionDir
            workspace.TestProject
            60
            workspace.BatchFiles
            (instrumentCreateTimeCollector ())

    // Assert
    match result with
    | Result.Error error -> Assert.Fail($"Expected the initial custom batch to compile: {error}")
    | Result.Ok buildState ->
        Assert.Empty(buildState.FailedRuntimeIndexes)
        Assert.Equal<int list>([ 1; 2; 3 ], buildState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.ActivationId)
        Assert.Equal<int list list>([ [ 1; 2; 3 ] ], List.ofSeq attempts)
        let rewrittenSource = workspace.IO.File.ReadAllText(workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs")
        Assert.Contains("SABOTA_CUSTOM", rewrittenSource)

[<Fact>]
let ``41. custom batch with no candidates skips build and leaves work source unchanged`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        failwith "The compiler must not run when there are no custom mutation candidates."

    // Act
    let result =
        buildCustomMutationBatchUntilCompiles
            workspace.IO
            buildBatch
            workspace.SolutionRoot
            workspace.WorkFolder
            workspace.WorkSolutionDir
            workspace.TestProject
            60
            []
            (instrumentCreateTimeCollector ())

    // Assert
    match result with
    | Result.Error error -> Assert.Fail($"Expected an empty custom batch to complete without building: {error}")
    | Result.Ok buildState ->
        Assert.Empty(buildState.ActiveBatchFiles)
        Assert.Empty(buildState.FailedRuntimeIndexes)
        Assert.Empty(buildState.FailedResults)
        Assert.Equal(workspace.BatchFiles.Head.Source, workspace.IO.File.ReadAllText(workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"))

[<Fact>]
let ``42. crossing Arithmetic mutation-site ranges fail clearly`` () =
    // Arrange
    let batchFile =
        createBatchFileWithFakeMutationRanges "crossing-arithmetic.fs" "let calculate x y z = x + y * z"
            [ (1, 23, 29); (2, 27, 31) ]

    // Act
    let applyMutationBatch () = applyBuiltInMutations batchFile

    // Assert
    TestApp.Assert_ThrowErrors applyMutationBatch [ "overlap" ]

[<Fact>]
let ``43. crossing Conditional mutation-site ranges fail clearly`` () =
    // Arrange
    let file = "crossing-conditional.fs"
    let source = "let combine left middle right = left && middle || right"
    let andStart = source.IndexOf("&&", StringComparison.Ordinal)
    let orStart = source.IndexOf("||", StringComparison.Ordinal)
    let candidates =
        [ fakeCandidateWithSiteRange file source
              { Id = 1
                Kind = BuiltIn BuiltInMutation.AndToOr
                StartOffset = andStart
                EndOffset = orStart + 1 }
          fakeCandidateWithSiteRange file source
              { Id = 2
                Kind = BuiltIn BuiltInMutation.OrToAnd
                StartOffset = andStart + 1
                EndOffset = source.Length } ]
    let batchFile =
        assignActivationIds [ { File = file; Source = source; Candidates = candidates } ]
        |> List.head

    // Act
    let applyMutationBatch () = applyBuiltInMutations batchFile

    // Assert
    TestApp.Assert_ThrowErrors applyMutationBatch [ "Conditional"; "overlap" ]

[<Fact>]
let ``44. console status messages are suppressed in overwrite mode and appended otherwise`` () =
    // Arrange
    let originalOutput = Console.Out
    use capturedOutput = new StringWriter()

    // Act
    try
        Console.SetOut(capturedOutput)
        Sabota.Infrastructure.Console.configureOutput true
        Sabota.Infrastructure.Console.printMessage ConsoleColor.Cyan "Long setup message"
        Sabota.Infrastructure.Console.printMessage ConsoleColor.Cyan "Short"
        Sabota.Infrastructure.Console.finishOutputLine ()
        Sabota.Infrastructure.Console.configureOutput false
        Sabota.Infrastructure.Console.printMessage ConsoleColor.Cyan "Append"
    finally
        Sabota.Infrastructure.Console.configureOutput false
        Console.SetOut(originalOutput)

    // Assert
    Assert.Equal($"Append{Environment.NewLine}", capturedOutput.ToString())

[<Fact>]
let ``45. console overwrite output renders the five-line progress display`` () =
    let originalOutput = Console.Out
    use capturedOutput = new StringWriter()
    let registry = ProgressRegistry()
    let workspaceId = WorkspaceId(Guid.NewGuid())
    registry.Register(workspaceId, 5, DateTimeOffset.UtcNow, TimeSpan.Zero)
    registry.Update(workspaceId, fun snapshot ->
        snapshot.With(
            ?category = Some "Initial",
            ?currentFile = Some "Initial.fs",
            ?currentMutation = Some "InitialMutation",
            ?isBuilding = Some true))
    let mutable stopProgressRenderer: unit -> unit = ignore

    try
        Console.SetOut(capturedOutput)
        Sabota.Infrastructure.Console.configureOutput true
        stopProgressRenderer <- Sabota.Infrastructure.Console.startProgressRenderer registry
        Sabota.Infrastructure.Console.writeBuilding ConsoleColor.Cyan "compiling mutation batch"
        registry.RecordBuildFailedMutations(workspaceId, 1)
        registry.Update(workspaceId, fun snapshot ->
            snapshot.With(
                ?category = Some "Arithmetic",
                ?currentFile = Some "Use.fs",
                ?currentMutation = Some "PlusToMinus"))
        registry.RecordCandidateOutcome(workspaceId, RunnerOutcome.OutcomeTestsFailed)
        registry.RecordCandidateOutcome(workspaceId, RunnerOutcome.OutcomeTestsPassed)
        registry.RecordCandidateOutcome(workspaceId, RunnerOutcome.OutcomeTestsTimedOut)
        registry.RecordCandidateOutcome(workspaceId, RunnerOutcome.OutcomeBuildTimedOut)
        Thread.Sleep(1100)
        stopProgressRenderer ()
        Sabota.Infrastructure.Console.printColor ConsoleColor.Cyan "Final report"
        Sabota.Infrastructure.Console.configureOutput false
        Sabota.Infrastructure.Console.writeBuilding ConsoleColor.Cyan "visible build message"
    finally
        stopProgressRenderer ()
        Sabota.Infrastructure.Console.configureOutput false
        Console.SetOut(originalOutput)

    let output = capturedOutput.ToString()
    Assert.Contains("Processing: Initial - Initial.fs", output)
    Assert.Contains("Processing: Arithmetic - Use.fs", output)
    Assert.DoesNotContain("Building:", output)
    Assert.DoesNotContain("compiling mutation batch", output)
    Assert.Contains("Mutation:   building", output)
    Assert.True(output.Contains("Mutation:   PlusToMinus", StringComparison.Ordinal), $"Updated dashboard output was not observed:{Environment.NewLine}{output}")
    Assert.DoesNotContain("Mutation: Arithmetic /", output)
    Assert.DoesNotContain("File currently being processed:", output)
    Assert.DoesNotContain("Use.fs | Arithmetic / PlusToMinus", output)
    Assert.Contains("5/5", output)
    Assert.Contains("Outcome:    Build failed:", output)
    Assert.DoesNotContain("Total [", output)
    Assert.Contains("Build failed: 1", output)
    Assert.Contains("Killed: 1", output)
    Assert.Contains("Survived: 1", output)
    Assert.Contains("Timed out: 2", output)
    Assert.Contains("Elapsed:    ", output)
    Assert.DoesNotContain("Overall elapsed:", output)
    Assert.Contains("ETA:", output)
    Assert.True(output.IndexOf("Final report", StringComparison.Ordinal) > output.LastIndexOf("Mutation:   PlusToMinus", StringComparison.Ordinal))
    Assert.EndsWith($"visible build message{Environment.NewLine}", output)

[<Fact>]
let ``46. progress registry keeps workspace snapshots distinct`` () =
    // Arrange
    let registry = ProgressRegistry()
    let firstWorkspace = WorkspaceId(Guid.NewGuid())
    let secondWorkspace = WorkspaceId(Guid.NewGuid())
    let runStartedAt = DateTimeOffset.UtcNow

    registry.Register(firstWorkspace, 3, runStartedAt, TimeSpan.Zero)
    registry.Register(secondWorkspace, 5, runStartedAt, TimeSpan.Zero)

    // Act
    registry.Update(firstWorkspace, fun snapshot ->
        snapshot.With(
            ?category = Some "Arithmetic",
            ?currentFile = Some "Arithmetic.fs",
            ?currentMutation = Some "PlusToMinus",
            ?completedCandidates = Some 2,
            ?outcomeCounts = Some { snapshot.OutcomeCounts with Killed = 2 }))

    registry.Update(secondWorkspace, fun snapshot ->
        snapshot.With(
            ?category = Some "ControlFlow",
            ?currentFile = Some "ControlFlow.fs",
            ?currentMutation = Some "AndToOr",
            ?completedCandidates = Some 1,
            ?outcomeCounts = Some { snapshot.OutcomeCounts with Survived = 1 }))

    registry.MarkCompleted(firstWorkspace)
    let snapshots = registry.ReadSnapshots()
    let firstSnapshot = registry.ReadSnapshot(firstWorkspace).Value
    let secondSnapshot = registry.ReadSnapshot(secondWorkspace).Value

    // Assert
    Assert.Equal(2, snapshots.Length)
    Assert.Equal("Arithmetic", firstSnapshot.Category)
    Assert.Equal("Arithmetic.fs", firstSnapshot.CurrentFile)
    Assert.Equal("PlusToMinus", firstSnapshot.CurrentMutation)
    Assert.Equal(2, firstSnapshot.CompletedCandidates)
    Assert.Equal(2, firstSnapshot.OutcomeCounts.Killed)
    Assert.True(firstSnapshot.IsComplete)
    Assert.Equal("ControlFlow", secondSnapshot.Category)
    Assert.Equal("ControlFlow.fs", secondSnapshot.CurrentFile)
    Assert.Equal("AndToOr", secondSnapshot.CurrentMutation)
    Assert.Equal(1, secondSnapshot.CompletedCandidates)
    Assert.Equal(1, secondSnapshot.OutcomeCounts.Survived)
    Assert.False(secondSnapshot.IsComplete)

[<Fact>]
let ``47. concurrent progress updates and reads preserve consistent snapshots`` () =
    // Arrange
    let registry = ProgressRegistry()
    let workspaceId = WorkspaceId(Guid.NewGuid())
    let workerCount = 4
    let updatesPerWorker = 500
    let totalUpdates = workerCount * updatesPerWorker
    let inconsistentSnapshots = ConcurrentQueue<WorkspaceProgressSnapshot>()
    let startTogether = new ManualResetEventSlim(false)

    registry.Register(workspaceId, totalUpdates, DateTimeOffset.UtcNow, TimeSpan.Zero)

    let writers =
        [| for worker in 0 .. workerCount - 1 ->
               Task.Run(
                   Action(fun () ->
                       startTogether.Wait()

                       for updateNumber in 1 .. updatesPerWorker do
                           let marker = $"{worker}-{updateNumber}"

                           registry.Update(workspaceId, fun snapshot ->
                               let completedCandidates = snapshot.CompletedCandidates + 1

                               snapshot.With(
                                   ?category = Some marker,
                                   ?currentMutation = Some marker,
                                   ?completedCandidates = Some completedCandidates)))) |]

    let reader =
        Task.Run(Action(fun () ->
            startTogether.Wait()

            for _ in 1 .. totalUpdates do
                registry.ReadSnapshots()
                |> List.iter (fun snapshot ->
                    if snapshot.Category <> snapshot.CurrentMutation then
                        inconsistentSnapshots.Enqueue snapshot)))

    // Act
    startTogether.Set()
    Task.WaitAll(Array.append writers [| reader |])
    let finalSnapshot = registry.ReadSnapshot(workspaceId).Value

    // Assert
    Assert.Empty(inconsistentSnapshots.ToArray())
    Assert.Equal(totalUpdates, finalSnapshot.CompletedCandidates)
    Assert.Equal(finalSnapshot.Category, finalSnapshot.CurrentMutation)

[<Fact>]
let ``48. progress registry accumulates build failures and classifies both timeouts`` () =
    // Arrange
    let registry = ProgressRegistry()
    let workspaceId = WorkspaceId(Guid.NewGuid())
    registry.Register(workspaceId, 5, DateTimeOffset.UtcNow, TimeSpan.Zero)

    // Act
    registry.RecordBuildFailedMutations(workspaceId, 1)
    registry.RecordCandidateOutcome(workspaceId, RunnerOutcome.OutcomeTestsFailed)
    registry.RecordCandidateOutcome(workspaceId, RunnerOutcome.OutcomeTestsPassed)
    registry.RecordCandidateOutcome(workspaceId, RunnerOutcome.OutcomeTestsTimedOut)
    registry.RecordCandidateOutcome(workspaceId, RunnerOutcome.OutcomeBuildTimedOut)
    let snapshot = registry.ReadSnapshot(workspaceId).Value

    // Assert
    Assert.Equal(5, snapshot.CompletedCandidates)
    Assert.Equal(1, snapshot.OutcomeCounts.BuildFailed)
    Assert.Equal(1, snapshot.OutcomeCounts.Killed)
    Assert.Equal(1, snapshot.OutcomeCounts.Survived)
    Assert.Equal(2, snapshot.OutcomeCounts.TimedOut)

[<Fact>]
let ``49. console progress renderer displays changed progress after startup`` () =
    // Arrange
    let originalOutput = Console.Out
    use capturedOutput = new ProgressOutputCapture()
    let registry = ProgressRegistry()
    let workspaceId = WorkspaceId(Guid.NewGuid())
    registry.Register(workspaceId, 2, DateTimeOffset.UtcNow.AddSeconds(5.0), TimeSpan.Zero)
    registry.Update(workspaceId, fun snapshot ->
        snapshot.With(
            ?category = Some "Initial",
            ?currentFile = Some "Initial.fs",
            ?currentMutation = Some "InitialMutation"))

    let mutable stopProgressRenderer: unit -> unit = ignore
    let mutable updatedProgressWasRendered = false

    // Act
    try
        Console.SetOut(capturedOutput)
        Sabota.Infrastructure.Console.configureOutput true
        stopProgressRenderer <- Sabota.Infrastructure.Console.startProgressRenderer registry

        registry.Update(workspaceId, fun snapshot -> snapshot.With(?category = Some "Updated"))
        updatedProgressWasRendered <-
            capturedOutput.WaitUntil(
                (fun output -> output.Contains("Processing: Updated - Initial.fs", StringComparison.Ordinal)),
                TimeSpan.FromSeconds 5.0)
        stopProgressRenderer ()
        Sabota.Infrastructure.Console.configureOutput false
    finally
        stopProgressRenderer ()
        Sabota.Infrastructure.Console.configureOutput false
        Console.SetOut(originalOutput)

    // Assert
    let output = capturedOutput.Snapshot()
    Assert.Contains("Processing: Initial - Initial.fs", output)
    Assert.True(updatedProgressWasRendered, $"Updated progress was not observed:{Environment.NewLine}{output}")

[<Fact>]
let ``50. console progress renderer keeps ETA stable until candidate progress changes`` () =
    // Arrange
    let originalOutput = Console.Out
    use capturedOutput = new ProgressOutputCapture()
    let registry = ProgressRegistry()
    let workspaceId = WorkspaceId(Guid.NewGuid())
    registry.Register(workspaceId, 5, DateTimeOffset.UtcNow, TimeSpan.FromSeconds 3600.0)
    registry.Update(workspaceId, fun snapshot ->
        snapshot.With(
            ?category = Some "Stable",
            ?currentFile = Some "Stable.fs",
            ?currentMutation = Some "StableMutation",
            ?completedCandidates = Some 1))

    let mutable stopProgressRenderer: unit -> unit = ignore
    let mutable repeatedEtaWasRendered = false
    let mutable updatedProgressWasRendered = false
    let mutable outputBeforeProgressChange = ""

    // Act
    try
        Console.SetOut(capturedOutput)
        Sabota.Infrastructure.Console.configureOutput true
        stopProgressRenderer <- Sabota.Infrastructure.Console.startProgressRenderer registry

        repeatedEtaWasRendered <-
            capturedOutput.WaitUntil(
                (fun output -> etaValues output |> Array.length >= 2),
                TimeSpan.FromSeconds 5.0)
        outputBeforeProgressChange <- capturedOutput.Snapshot()

        registry.Update(workspaceId, fun snapshot ->
            snapshot.With(
                ?category = Some "Updated",
                ?currentMutation = Some "UpdatedMutation",
                ?completedCandidates = Some 2))
        updatedProgressWasRendered <-
            capturedOutput.WaitUntil(
                (fun output -> output.Contains("Processing: Updated - Stable.fs", StringComparison.Ordinal)),
                TimeSpan.FromSeconds 5.0)
        stopProgressRenderer ()
        Sabota.Infrastructure.Console.configureOutput false
    finally
        stopProgressRenderer ()
        Sabota.Infrastructure.Console.configureOutput false
        Console.SetOut(originalOutput)

    // Assert
    let output = capturedOutput.Snapshot()
    Assert.True(repeatedEtaWasRendered, $"Repeated ETA was not observed:{Environment.NewLine}{output}")
    Assert.True(updatedProgressWasRendered, $"Updated progress was not observed:{Environment.NewLine}{output}")

    let etaValuesUntilProgressChanges = etaValues outputBeforeProgressChange
    let allEtaValues = etaValues output

    Assert.True(etaValuesUntilProgressChanges.Length >= 2, "Expected multiple renderer polls before progress changed.")
    Assert.Single(etaValuesUntilProgressChanges |> Array.distinct) |> ignore
    Assert.True(allEtaValues |> Array.distinct |> Array.length > 1, "ETA should be recalculated after candidate progress changes.")
    Assert.All(allEtaValues, fun eta -> Assert.Matches(@"^\d+h \d+m \d+s$", eta))

[<Fact>]
let ``51. progress registry keeps concurrent category outcomes in separate snapshots`` () =
    // Arrange
    let registry = ProgressRegistry()
    let runStartedAt = DateTimeOffset.UtcNow
    let arithmeticId = WorkspaceId(Guid.NewGuid())
    let controlFlowId = WorkspaceId(Guid.NewGuid())
    let updatesPerCategory = 50
    registry.RegisterCategory(arithmeticId, "Arithmetic", updatesPerCategory, runStartedAt, TimeSpan.Zero)
    registry.RegisterCategory(controlFlowId, "ControlFlow", updatesPerCategory, runStartedAt, TimeSpan.Zero)

    // Act
    let arithmeticWorker =
        Task.Run(Action(fun () ->
            for _ in 1 .. updatesPerCategory do
                registry.RecordCandidateOutcome(arithmeticId, RunnerOutcome.OutcomeTestsFailed)))
    let controlFlowWorker =
        Task.Run(Action(fun () ->
            for _ in 1 .. updatesPerCategory do
                registry.RecordCandidateOutcome(controlFlowId, RunnerOutcome.OutcomeTestsPassed)))
    Task.WaitAll [| arithmeticWorker; controlFlowWorker |]

    // Assert
    let snapshots = registry.ReadSnapshots() |> List.sortBy (fun snapshot -> snapshot.Category)
    let arithmetic, controlFlow = snapshots[0], snapshots[1]

    Assert.Equal("Arithmetic", arithmetic.Category)
    Assert.Equal(updatesPerCategory, arithmetic.CompletedCandidates)
    Assert.Equal(updatesPerCategory, arithmetic.OutcomeCounts.Killed)
    Assert.Equal(0, arithmetic.OutcomeCounts.Survived)
    Assert.Equal("ControlFlow", controlFlow.Category)
    Assert.Equal(updatesPerCategory, controlFlow.CompletedCandidates)
    Assert.Equal(0, controlFlow.OutcomeCounts.Killed)
    Assert.Equal(updatesPerCategory, controlFlow.OutcomeCounts.Survived)

[<Fact>]
let ``52. console aggregates category progress and shows the latest active category`` () =
    // Arrange
    let originalOutput = Console.Out
    use capturedOutput = new StringWriter()
    let registry = ProgressRegistry()
    let runStartedAt = DateTimeOffset.UtcNow
    let arithmeticId = WorkspaceId(Guid.NewGuid())
    let controlFlowId = WorkspaceId(Guid.NewGuid())
    registry.RegisterCategory(arithmeticId, "Arithmetic", 2, runStartedAt, TimeSpan.Zero)
    registry.RecordBuildFailedMutations(arithmeticId, 1)
    registry.RecordCandidateOutcome(arithmeticId, RunnerOutcome.OutcomeTestsFailed)
    registry.RegisterCategory(controlFlowId, "ControlFlow", 3, runStartedAt, TimeSpan.Zero)
    registry.RecordCandidateOutcome(controlFlowId, RunnerOutcome.OutcomeTestsPassed)
    registry.RecordCandidateOutcome(controlFlowId, RunnerOutcome.OutcomeTestsTimedOut)
    registry.Update(controlFlowId, fun snapshot ->
        snapshot.With(?currentFile = Some "Latest.fs", ?currentMutation = Some "LatestMutation"))

    let mutable stopProgressRenderer: unit -> unit = ignore

    // Act
    try
        Console.SetOut(capturedOutput)
        Sabota.Infrastructure.Console.configureOutput true
        stopProgressRenderer <- Sabota.Infrastructure.Console.startProgressRenderer registry
        stopProgressRenderer ()
        Sabota.Infrastructure.Console.configureOutput false
    finally
        stopProgressRenderer ()
        Sabota.Infrastructure.Console.configureOutput false
        Console.SetOut(originalOutput)

    // Assert
    let output = capturedOutput.ToString()
    Assert.Contains("Processing: ControlFlow - Latest.fs", output)
    Assert.Contains("Mutation:   LatestMutation", output)
    Assert.Contains("4/5", output)
    Assert.Contains("80%", output)
    Assert.Contains("Build failed: 1", output)
    Assert.Contains("Killed: 1", output)
    Assert.Contains("Survived: 1", output)
    Assert.Contains("Timed out: 1", output)
    Assert.Equal(5, output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length)

[<Fact>]
let ``53. timing collectors merge worker entries after completion`` () =
    // Arrange
    let runCollector = instrumentCreateTimeCollector ()
    let arithmeticCollector = instrumentCreateTimeCollector ()
    let controlFlowCollector = instrumentCreateTimeCollector ()
    record runCollector "discovery" (TimeSpan.FromSeconds 1.0)
    record arithmeticCollector "Arithmetic build" (TimeSpan.FromSeconds 2.0)
    record controlFlowCollector "ControlFlow tests" (TimeSpan.FromSeconds 3.0)

    // Act
    let merged = instrumentMergeTimingCollectors [ runCollector; arithmeticCollector; controlFlowCollector ]

    // Assert
    let phases = merged.entries |> Seq.map (fun entry -> entry.Phase) |> Seq.toList

    Assert.Equal<string list>([ "discovery"; "Arithmetic build"; "ControlFlow tests" ], phases)
    Assert.Equal(1, runCollector.entries.Count)
    Assert.Equal(1, arithmeticCollector.entries.Count)
    Assert.Equal(1, controlFlowCollector.entries.Count)

[<Theory>]
[<InlineData(2, 0, 0)>]
[<InlineData(1, 4, 1)>]
[<InlineData(4, 2, 2)>]
[<InlineData(2, 10, 2)>]
let ``54. configured cores cap the category worker count`` (cores: int) (categoryCount: int) (expectedWorkerCount: int) =
    // Act
    let workerCount = maxParallelFor cores categoryCount

    // Assert
    Assert.Equal(expectedWorkerCount, workerCount)

[<Fact>]
let ``55. bounded workers reuse slots and retain input result order`` () =
    // Arrange
    use initialWorkersStarted = new CountdownEvent(2)
    use releaseInitialWorkers = new ManualResetEventSlim(false)
    let activeLock = obj ()
    let mutable activeWorkers = 0
    let mutable maximumActiveWorkers = 0
    let startedItems = ConcurrentQueue<int>()
    let workItems = [ 0 .. 7 ]

    // Act
    let work =
        Task.Run(Func<Result<int list, string>>(fun () ->
            runBoundedWork 2 workItems (fun item ->
                lock activeLock (fun () ->
                    activeWorkers <- activeWorkers + 1
                    maximumActiveWorkers <- max maximumActiveWorkers activeWorkers)
                startedItems.Enqueue item

                if item < 2 then
                    initialWorkersStarted.Signal() |> ignore
                    releaseInitialWorkers.Wait()

                lock activeLock (fun () -> activeWorkers <- activeWorkers - 1)
                Result.Ok item)))

    let bothInitialWorkersStarted = initialWorkersStarted.Wait(TimeSpan.FromSeconds 5.0)
    releaseInitialWorkers.Set()
    let result = work.GetAwaiter().GetResult()

    // Assert
    Assert.True(bothInitialWorkersStarted, "Expected the initial bounded worker slots to start before releasing them.")
    Assert.Equal(2, maximumActiveWorkers)
    Assert.Equal<int list>(workItems, startedItems |> Seq.sort |> Seq.toList)
    Assert.Equal<Result<int list, string>>(Result.Ok workItems, result)

[<Fact>]
let ``56. bounded workers do not start later work after a category error`` () =
    // Arrange
    let startedItems = ConcurrentQueue<int>()

    // Act
    let result =
        runBoundedWork 1 [ 0 .. 5 ] (fun item ->
            startedItems.Enqueue item

            if item = 0 then
                Result.Error "category failed"
            else
                Result.Ok item)

    // Assert
    Assert.Equal<Result<int list, string>>(Result.Error "category failed", result)
    Assert.Equal<int list>([ 0 ], startedItems |> Seq.toList)

[<Fact>]
let ``57. bounded workers observe all running jobs before propagating exceptions`` () =
    // Arrange
    use initialWorkersStarted = new CountdownEvent(2)
    use exceptionWasRaised = new ManualResetEventSlim(false)
    use runningWorkerCleanedUp = new ManualResetEventSlim(false)

    // Act
    let error =
        Assert.Throws<InvalidOperationException>(fun () ->
            runBoundedWork 2 [ 0; 1 ] (fun item ->
                initialWorkersStarted.Signal() |> ignore

                if not (initialWorkersStarted.Wait(TimeSpan.FromSeconds 5.0)) then
                    invalidOp "Both workers should start before the failure is raised."

                if item = 0 then
                    try
                        raise (InvalidOperationException "worker failed")
                    finally
                        exceptionWasRaised.Set()
                else
                    try
                        if not (exceptionWasRaised.Wait(TimeSpan.FromSeconds 5.0)) then
                            invalidOp "The worker failure was not observed."

                        Result.Ok item
                    finally
                        runningWorkerCleanedUp.Set())
            |> ignore)

    // Assert
    Assert.Equal("worker failed", error.Message)
    Assert.True(runningWorkerCleanedUp.IsSet, "The active worker must finish its cleanup before the exception propagates.")

[<Fact>]
let ``58. category tests begin only after every category build succeeds`` () =
    let events = ConcurrentQueue<string>()
    let categories = [ "Arithmetic"; "Equality"; "Custom" ]

    let result =
        runBuildThenTestStages
            1
            2
            categories
            (fun category ->
                events.Enqueue $"build:{category}"
                Result.Ok category)
            (fun category ->
                events.Enqueue $"test:{category}"
                Result.Ok category)

    let observedEvents = events |> Seq.toList
    let lastBuildIndex = observedEvents |> List.findIndexBack (fun event -> event.StartsWith("build:", StringComparison.Ordinal))
    let firstTestIndex = observedEvents |> List.findIndex (fun event -> event.StartsWith("test:", StringComparison.Ordinal))

    Assert.True(lastBuildIndex < firstTestIndex, "All category builds must finish before the first category test starts.")
    Assert.Equal<Result<string list, string>>(Result.Ok categories, result)

[<Fact>]
let ``59. a category build failure prevents the test stage`` () =
    let events = ConcurrentQueue<string>()

    let result =
        runBuildThenTestStages
            1
            2
            [ "Arithmetic"; "Equality"; "Custom" ]
            (fun category ->
                events.Enqueue $"build:{category}"
                if category = "Equality" then Result.Error "build failed" else Result.Ok category)
            (fun category ->
                events.Enqueue $"test:{category}"
                Result.Ok category)

    Assert.Equal<Result<string list, string>>(Result.Error "build failed", result)
    Assert.DoesNotContain(events, fun event -> event.StartsWith("test:", StringComparison.Ordinal))

[<Fact>]
let ``60. category builds and tests prioritize larger workloads while keeping ties stable`` () =
    let discoveredCategories =
        [ "Custom", 296
          "ReturnListValue", 128
          "Option", 50
          "RelationalBoundary", 2
          "ControlFlow", 24
          "Equality", 34
          "RelationalReversal", 2
          "Boolean", 77
          "Conditional", 10
          "Arithmetic", 3 ]

    let prioritizedCategories = prioritizeByWorkload snd discoveredCategories
    let events = ConcurrentQueue<string>()

    let result =
        runBuildThenTestStages
            1
            1
            prioritizedCategories
            (fun category ->
                events.Enqueue $"build:{fst category}"
                Result.Ok category)
            (fun category ->
                events.Enqueue $"test:{fst category}"
                Result.Ok category)

    let expectedCategoryOrder =
        [ "Custom"
          "ReturnListValue"
          "Boolean"
          "Option"
          "Equality"
          "ControlFlow"
          "Conditional"
          "Arithmetic"
          "RelationalBoundary"
          "RelationalReversal" ]

    let expectedEvents =
        List.append
            (expectedCategoryOrder |> List.map (fun category -> $"build:{category}"))
            (expectedCategoryOrder |> List.map (fun category -> $"test:{category}"))

    Assert.Equal<string list>(expectedEvents, events |> Seq.toList)
    Assert.Equal<Result<(string * int) list, string>>(Result.Ok prioritizedCategories, result)

[<Fact>]
let ``61. Count allows zero and rejects negative values`` () =
    // Arrange
    let registry = ProgressRegistry()
    let emptyWorkspace = WorkspaceId(Guid.NewGuid())
    let runStartedAt = DateTimeOffset.UtcNow

    // Act
    registry.Register(emptyWorkspace, 0, runStartedAt, TimeSpan.Zero)
    let error = Assert.Throws<ArgumentException>(fun () -> Count.create -1 |> ignore)

    // Assert
    Assert.Equal(0, registry.ReadSnapshot(emptyWorkspace).Value.TotalCandidates)
    Assert.Contains("Count cannot be negative.", error.Message)

[<Fact>]
let ``62. progress snapshot constructor rejects invalid state`` () =
    let workspaceId = WorkspaceId(Guid.NewGuid())
    let emptyCounts = WorkspaceProgressOutcomeCounts.empty()
    let createSnapshot totalCandidates completedCandidates outcomeCounts elapsedBeforeStart =
        WorkspaceProgressSnapshot(
            workspaceId = workspaceId,
            category = "",
            isBuilding = false,
            isActive = false,
            currentFile = "",
            currentMutation = "",
            completedCandidates = completedCandidates,
            totalCandidates = totalCandidates,
            outcomeCounts = outcomeCounts,
            runStartedAt = DateTimeOffset.UtcNow,
            elapsedBeforeStart = elapsedBeforeStart,
            lastUpdatedAt = DateTimeOffset.MinValue,
            isComplete = false)

    Assert.Throws<ArgumentException>(fun () -> createSnapshot -1 0 emptyCounts TimeSpan.Zero |> ignore) |> ignore
    Assert.Throws<ArgumentException>(fun () -> createSnapshot 1 -1 emptyCounts TimeSpan.Zero |> ignore) |> ignore
    Assert.Throws<ArgumentException>(fun () -> createSnapshot 1 2 emptyCounts TimeSpan.Zero |> ignore) |> ignore

    [ { emptyCounts with BuildFailed = -1 }
      { emptyCounts with Killed = -1 }
      { emptyCounts with Survived = -1 }
      { emptyCounts with TimedOut = -1 } ]
    |> List.iter (fun outcomeCounts ->
        Assert.Throws<ArgumentException>(fun () -> createSnapshot 0 0 outcomeCounts TimeSpan.Zero |> ignore)
        |> ignore)

    Assert.Throws<ArgumentException>(fun () -> createSnapshot 0 0 emptyCounts (TimeSpan.FromTicks -1L) |> ignore)
    |> ignore

[<Fact>]
let ``63. progress renderer displays registry updates when output is not overwritten`` () =
    let originalOutput = Console.Out
    use capturedOutput = new ProgressOutputCapture()
    let registry = ProgressRegistry()
    let workspaceId = WorkspaceId(Guid.NewGuid())
    registry.Register(workspaceId, 1, DateTimeOffset.UtcNow, TimeSpan.Zero)
    let mutable stopProgressRenderer: unit -> unit = ignore

    let rendered =
        try
            Console.SetOut(capturedOutput)
            Sabota.Infrastructure.Console.configureOutput false
            stopProgressRenderer <- Sabota.Infrastructure.Console.startProgressRenderer registry
            registry.Update(workspaceId, fun snapshot ->
                snapshot.With(?currentFile = Some "Use.fs", ?currentMutation = Some "PlusToMinus"))
            registry.RecordCandidateOutcome(workspaceId, RunnerOutcome.OutcomeTestsFailed)
            capturedOutput.WaitUntil(
                (fun output -> output.Contains("Mutation:   PlusToMinus", StringComparison.Ordinal)),
                TimeSpan.FromSeconds 2.0)
        finally
            stopProgressRenderer ()
            Sabota.Infrastructure.Console.configureOutput false
            Console.SetOut(originalOutput)

    Assert.True(rendered, "Expected the renderer to display the registry update in non-overwrite mode.")
    Assert.Contains("1/1", capturedOutput.ToString())

[<Fact>]
let ``64. overall analysis timer remains active after file discovery`` () =
    // Arrange
    let io = IoMock.Create().InMemoryFileSystem.IO
    let sourceDirectory = Stub.TestSourceDirectory
    let sourceFile = io.Path.Combine sourceDirectory "Timing.fs"
    io.Directory.Create sourceDirectory
    io.File.WriteAllText sourceFile "module Timing\nlet value = 1"
    let config =
        { Sabota.Types.MutationTypes.ConfigDefaults.Default with
            SolutionRoot = sourceDirectory
            Categories = [] }
    let workspace =
        { Folder = Stub.TestWorkFolder
          Config = config
          Target = Sabota.Types.MutationTypes.Files [ sourceFile ] }

    // Act
    let analysisRun = beginMutationAnalysis io workspace

    // Assert
    try
        Assert.True(analysisRun.Timer.IsRunning)
    finally
        analysisRun.Timer.Stop()

[<Fact>]
let ``65. timing measurements return grouped summary data for console presentation`` () =
    let originalOutput = Console.Out
    use capturedOutput = new StringWriter()
    let collector = instrumentCreateTimeCollector ()

    try
        Console.SetOut(capturedOutput)
        Sabota.Infrastructure.Console.configureOutput false
        record collector "build" (TimeSpan.FromSeconds 2.0)
        record collector "test" (TimeSpan.FromSeconds 1.0)
        record collector "build" (TimeSpan.FromSeconds 4.0)
        let summary = createTimingSummary collector (TimeSpan.FromSeconds 10.0)

        Assert.Equal("", capturedOutput.ToString())
        Assert.Equal(TimeSpan.FromSeconds 10.0, summary.OverallElapsed)
        Assert.Equal(TimeSpan.FromSeconds 3.0, summary.UnmeasuredOverhead)
        Assert.Equal<string list>([ "build"; "test" ], summary.Phases |> List.map _.Phase)
        let buildSummary = List.head summary.Phases
        Assert.Equal(2, buildSummary.Count)
        Assert.Equal(TimeSpan.FromSeconds 6.0, buildSummary.Total)
        Assert.Equal(TimeSpan.FromSeconds 3.0, buildSummary.Average)

        Sabota.Infrastructure.Console.printTimingSummary summary
    finally
        Sabota.Infrastructure.Console.configureOutput false
        Console.SetOut(originalOutput)

    let output = capturedOutput.ToString()
    Assert.Contains("Performance Summary", output)
    Assert.Contains("build", output)
    Assert.Contains("Unmeasured overhead", output)

