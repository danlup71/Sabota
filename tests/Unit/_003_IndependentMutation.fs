module Tests._003_IndependentMutation

open System
open System.IO
open FSharp.Compiler.Text
open Sabota.MutationTypes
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
open Sabota.Files
open Sabota.FilesTypes
open Sabota.CompilerDiagnosticsTypes
open TestApp
open Mock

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
                 |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name |]
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent [| "let x = 1" |]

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
        |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name |]
        |> IoMock.AddDirectory Stub.TestSourceDirectory
        |> IoMock.AddFileToPrj Stub.TestProjectContent [| originalContent |]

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
                 |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name |]
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent [| "let value = 1" |]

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
                 |> IoMock.InitializeSource Stub.TestProjectName [| Stub.SourceFile1Name |]
                 |> IoMock.AddDirectory Stub.TestSourceDirectory
                 |> IoMock.AddFileToPrj Stub.TestProjectContent [| source |]
    let mutation = TestApp.GenerateMutation source ioMock.File[0] (BuiltIn BuiltInMutation.TrueToFalse)

    // Act
    applyMutationWithIO ioMock.InMemoryFileSystem.IO mutation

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
    applyMutationWithIO ioMock.InMemoryFileSystem.IO mutation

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
    applyMutationWithIO ioMock.InMemoryFileSystem.IO mutation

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
    applyMutationWithIO ioMock.InMemoryFileSystem.IO mutation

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
    let workProject = copyProjectToWorkFolderWithIO ioMock.InMemoryFileSystem.IO ioMock.Project Stub.TestWorkFolder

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
        |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories Stub.CustomFsName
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
    |> applyMutationWithIO ioMock.InMemoryFileSystem.IO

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
    |> applyMutationWithIO ioMock.InMemoryFileSystem.IO

    // Assert
    IoMock.Assert_File_Content_Contains ioMock.Project Stub.TestFsName "returnCollection = []" ioMock

[<Fact>]
let ``17. when candidates span files, runtime selectors are unique and reports keep original metadata`` () =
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
    let result = mockMutationResult originalCandidate Stub.RuntimeSelectorFirstSource MutationStatus.Survived
    TestApp.Assert_Mutation_Result originalCandidate result Stub.RuntimeSelectorFirstPreview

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
let ``32. custom batch returns a clear error for unsupported partial range overlaps`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
    let source = "module Use\n\nlet value = alpha beta"
    let candidates =
        [ createCustomCandidate workspace.SourceFile source 1 "AlphaBetaToGamma" "alpha beta" "gamma"
          createCustomCandidate workspace.SourceFile source 2 "AlphaToDelta" "alpha" "delta" ]
    let batchFiles =
        assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]

    try
        // Act
        let result =
            buildCustomMutationBatchUntilCompilesWithIO
                workspace.IO
                (fun _ _ _ _ -> failwith "The compiler must not run when mutation-site ranges overlap.")
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                workspace.TestProject
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        // Assert
        match result with
        | Result.Ok _ -> Assert.Fail("Expected a partial overlap error before building the custom batch.")
        | Result.Error error ->
            Assert.Contains("could not be applied safely", error)
            Assert.Contains("overlap", error)
    finally
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``33. custom recovery removes only implicated candidates as later diagnostics surface`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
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
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"

    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        let generatedSource = workspace.IO.File.ReadAllText workFile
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
        // Act
        let result =
            buildCustomMutationBatchUntilCompilesWithIO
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
            Assert.Equal<int list>([ 3 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                             ActivationId
                )
            Assert.Equal<int list>([ 1; 2 ], recoveryState.FailedResults |> List.map _.MutationId)
            Assert.Contains("let first = Alpha", recoveryState.FailedResults.Head.PreviewOriginal)
            Assert.Contains("let second = Beta", recoveryState.FailedResults[1].PreviewOriginal)

            Assert.Equal<int list list>([ [ 1; 2; 3 ]; [ 2; 3 ]; [ 3 ] ], List.ofSeq attempts)
    finally
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``34. custom recovery keeps unrelated candidates with unresolved DU identity active`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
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
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"

    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        let generatedSource = workspace.IO.File.ReadAllText workFile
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
        // Act
        let result =
            buildCustomMutationBatchUntilCompilesWithIO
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
            Assert.Equal<int list>([ 2; 3 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                                ActivationId
                )
            Assert.Equal<int list list>([ [ 1; 2; 3 ]; [ 2; 3 ] ], List.ofSeq attempts)
    finally
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``35. custom recovery reports failures from separate sites on the same DU`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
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
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"

    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        let generatedSource = workspace.IO.File.ReadAllText workFile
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
        // Act
        let result =
            buildCustomMutationBatchUntilCompilesWithIO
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
            Assert.Equal<int list>([ 4; 5 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                                ActivationId
                )
            Assert.Equal<int list>([ 1; 2; 3 ], recoveryState.FailedResults |> List.map _.MutationId)
            Assert.All(recoveryState.FailedResults, fun result -> Assert.Equal(MutationStatus.BuildFailed, result.Outcome.Status))
            Assert.Equal<int list list>([ [ 1; 2; 3; 4; 5 ]; [ 4; 5 ] ], List.ofSeq attempts)
    finally
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``36. custom recovery triages failures at separate sites even when they share a DU`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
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
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"

    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        let generatedSource = workspace.IO.File.ReadAllText workFile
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
        // Act
        let result =
            buildCustomMutationBatchUntilCompilesWithIO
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
            Assert.Equal<int list>([ 3 ], recoveryState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.
                                                                                                             ActivationId
                )
            Assert.Equal<int list>([ 1; 2; 4 ], recoveryState.FailedResults |> List.map _.MutationId)
            Assert.Equal<int list list>([ [ 1; 2; 3; 4 ]; [ 3 ] ], List.ofSeq attempts)
    finally
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``37. custom recovery removes every diagnostic-mapped candidate across match sites`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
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
    let workFile = workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"

    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        let generatedSource = workspace.IO.File.ReadAllText workFile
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
        // Act
        let result =
            buildCustomMutationBatchUntilCompilesWithIO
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
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``38. custom recovery does not reintroduce failed alternatives from the same site`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
    try
        // Act
        let result, attempts, workFile, _, _ = runScriptedSameSiteCustomRecovery workspace

        // Assert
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

            let generatedSource = workspace.IO.File.ReadAllText workFile
            Assert.DoesNotContain("= \"1\"", generatedSource)
            Assert.DoesNotContain("= \"2\"", generatedSource)
            Assert.Contains("= \"3\"", generatedSource)
    finally
        cleanCustomRecoveryTestWorkspace workspace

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
            buildCustomMutationBatchUntilCompilesWithIO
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
    let mutable buildCount = 0
    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        buildCount <- buildCount + 1
        { Failure = None
          StandardOutput = ""
          StandardError = ""
          Diagnostics = [] }

    try
        // Act
        let result =
            buildCustomMutationBatchUntilCompilesWithIO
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
            Assert.Equal(1, buildCount)
            let rewrittenSource = workspace.IO.File.ReadAllText(workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs")
            Assert.Contains("SABOTA_CUSTOM", rewrittenSource)
    finally
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``41. custom batch with no candidates skips build and leaves work source unchanged`` () =
    // Arrange
    let workspace = createInMemoryCustomRecoveryTestWorkspace ()
    let mutable buildCount = 0
    let buildBatch _testProject _workingDirectory _timeoutSeconds _collector =
        buildCount <- buildCount + 1
        failwith "The compiler must not run when there are no custom mutation candidates."

    try
        // Act
        let result =
            buildCustomMutationBatchUntilCompilesWithIO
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
            Assert.Equal(0, buildCount)
            Assert.Equal(workspace.BatchFiles.Head.Source, workspace.IO.File.ReadAllText(workspace.IO.Path.Combine workspace.WorkSolutionDir "Use.fs"))
    finally
        cleanCustomRecoveryTestWorkspace workspace

[<Fact(Skip="TODO too slow")>]
let ``42. crossing Arithmetic mutation-site ranges fail clearly`` () =
    // Arrange
    let file = "crossing-arithmetic.fs"
    let source = "let calculate x y z = x + y * z"
    let ioMock = IoMock.Create()
    ioMock.InMemoryFileSystem.AddFile file source
    let candidates =
        discoverMutationsForFileWithIO
            ioMock.InMemoryFileSystem.IO
            Map.empty
            file
            [ MutationCategory.Arithmetic ]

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

    // Act
    let applyMutationBatch () = applyBuiltInMutations batchFile

    // Assert
    TestApp.Assert_ThrowErrors applyMutationBatch [ "overlap" ]

[<Fact>]
let ``43. crossing Conditional mutation-site ranges fail clearly`` () =
    // Arrange
    let file = "crossing-conditional.fs"
    let source = "let combine left middle right = left && middle || right"
    let candidates =
        TestApp.GenerateMutations source file
            [ BuiltIn BuiltInMutation.AndToOr
              BuiltIn BuiltInMutation.OrToAnd ]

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
        Sabota.Console.configureOutput true
        Sabota.Console.printMessage ConsoleColor.Cyan "Long setup message"
        Sabota.Console.printMessage ConsoleColor.Cyan "Short"
        Sabota.Console.finishOutputLine ()
        Sabota.Console.configureOutput false
        Sabota.Console.printMessage ConsoleColor.Cyan "Append"
    finally
        Sabota.Console.configureOutput false
        Console.SetOut(originalOutput)

    // Assert
    Assert.Equal($"Append{Environment.NewLine}", capturedOutput.ToString())

