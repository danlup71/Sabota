module Tests._008_MutationDiscovery

open System
open Sabota.Types.AliasTypes
open Sabota.Types.MutationTypes
open Xunit
open Sabota.Types.MutationCandidates
open TestApp

// --- discoverMutationsForFile tests ---

[<Fact>]
let ``01. when file contains boolean literals, discovery returns matching candidates`` () =
    // Arrange
    let source = "let flag = true\nlet other = false"
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source

    // Act
    Sabota.Discovery.Discovery.discoverMutationsForFile
        ioMock.InMemoryFileSystem.IO
        Map.empty
        filePath
        Stub.AllMutationCategories

    // Assert
    |> TestApp.Assert_Candidates_Count 2
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.TrueToFalse
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.FalseToTrue
    |> ignore


[<Fact>]
let ``02. when file has no mutatable code, discovery returns empty list`` () =
    // Arrange
    let source = "let x = 42\nlet y = \"hello\""
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source

    // Act
    Sabota.Discovery.Discovery.discoverMutationsForFile
        ioMock.InMemoryFileSystem.IO
        Map.empty
        filePath
        Stub.AllMutationCategories

    // Assert
    |> TestApp.Assert_NoCandidates
    |> ignore

[<Fact>]
let ``03. when file contains multiple mutation types, all are discovered`` () =
    // Arrange
    let source = """
    let isEqual x y = x = y
    let flag = true
    let add a b = a + b
    """
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source

    // Act
    Sabota.Discovery.Discovery.discoverMutationsForFile
        ioMock.InMemoryFileSystem.IO
        Map.empty
        filePath
        Stub.AllMutationCategories

    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.EqualityToInequality
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.TrueToFalse
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.PlusToMinus
    |> ignore

[<Fact>]
let ``04. when file contains string concatenation, discovery excludes arithmetic mutation`` () =
    // Arrange
    let source = "let imageUrl (url: string) = url + \".webp\""
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            Map.empty
            filePath
            [ MutationCategory.Arithmetic ]

    // Assert
    Assert.DoesNotContain(candidates, fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.PlusToMinus)

[<Fact>]
let ``05. when file contains numeric addition, discovery keeps arithmetic mutation`` () =
    // Arrange
    let source = "let add (left: int) (right: int) = left + right"
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source

    // Act
    Sabota.Discovery.Discovery.discoverMutationsForFile
        ioMock.InMemoryFileSystem.IO
        Map.empty
        filePath
        [ MutationCategory.Arithmetic ]

    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.PlusToMinus
    |> ignore

[<Fact>]
let ``06. when file contains generic addition, discovery keeps arithmetic mutation`` () =
    // Arrange
    let source = "let add left right = left + right"
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source

    // Act
    Sabota.Discovery.Discovery.discoverMutationsForFile
        ioMock.InMemoryFileSystem.IO
        Map.empty
        filePath
        [ MutationCategory.Arithmetic ]

    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.PlusToMinus
    |> ignore

[<Fact>]
let ``07. when semantic check results are unavailable, discovery excludes arithmetic but keeps boolean mutations`` () =
    // Arrange
    let source = "let add (left: int) (right: int) = left + right\nlet enabled = true"
    let parsedInput = TestApp.parseSource source

    // Act
    let candidates =
        Sabota.Discovery.Visitor.findMutationCandidatesWithSemanticCheck
            []
            Map.empty
            [ MutationCategory.Arithmetic; MutationCategory.Boolean ]
            "semantic-check-unavailable.fs"
            source
            parsedInput
            None

    // Assert
    Assert.DoesNotContain(candidates, fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.PlusToMinus)
    Assert.Contains(candidates, fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.TrueToFalse)

[<Fact>]
let ``08. when discovery is limited to one category, only that category is returned`` () =
    // Arrange
    let source = """
    let isEqual x y = x = y
    let flag = true
    """
    let filePath = Stub.TestFsName
    let categories = [ MutationCategory.Equality ]
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source

    // Act
    Sabota.Discovery.Discovery.discoverMutationsForFile
        ioMock.InMemoryFileSystem.IO
        Map.empty
        filePath
        categories

    // Assert
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.EqualityToInequality
    |> ignore

[<Fact>]
let ``09. when discovered candidates are enriched, original and replacement are set`` () =
    // Arrange
    let source = "let flag = true"
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source

    // Act
    Sabota.Discovery.Discovery.discoverMutationsForFile
        ioMock.InMemoryFileSystem.IO
        Map.empty
        filePath
        Stub.AllMutationCategories

    // Assert
    |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.TrueToFalse)
    |> TestApp.Assert_Enriched_Original "true"
    |> TestApp.Assert_Enriched_Replacement "false"
    |> ignore

[<Fact>]
let ``10. when discovered candidates include file path, it matches the input file`` () =
    // Arrange
    let source = "let flag = true"
    let filePath = Stub.CustomFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source

    // Act
    Sabota.Discovery.Discovery.discoverMutationsForFile
        ioMock.InMemoryFileSystem.IO
        Map.empty
        filePath
        Stub.AllMutationCategories

    // Assert
    |> TestApp.Assert_AllCandidatesFile filePath
    |> ignore

// --- discoverAllMutations tests ---

[<Fact>]
let ``11. when multiple files are scanned, summary reports correct file count`` () =
    // Arrange
    let file1 = Stub.SourceFile1Name
    let file2 = Stub.SourceFile2Name
    let files = [ file1; file2 ]
    let ioMock =
        IoMock.Create()
        |> IoMock.AddFile file1 "let a = true"
        |> IoMock.AddFile file2 "let b = false"

    // Act
    Sabota.Discovery.Discovery.discoverAllMutations
        ioMock.InMemoryFileSystem.IO
        Map.empty
        files
        Stub.AllMutationCategories

    // Assert
    |> TestApp.Assert_Discovery_TotalFiles 2
    |> ignore

[<Fact>]
let ``12. when multiple files are scanned, summary reports correct total mutations`` () =
    // Arrange
    let file1 = Stub.SourceFile1Name
    let file2 = Stub.SourceFile2Name
    let files = [ file1; file2 ]
    let ioMock =
        IoMock.Create()
        |> IoMock.AddFile file1 "let a = true"
        |> IoMock.AddFile file2 "let b = false"

    // Act
    Sabota.Discovery.Discovery.discoverAllMutations
        ioMock.InMemoryFileSystem.IO
        Map.empty
        files
        Stub.AllMutationCategories

    // Assert
    |> TestApp.Assert_Discovery_TotalMutations 2
    |> ignore

[<Fact>]
let ``13. when one file has no mutations, summary reflects only the mutations that exist`` () =
    // Arrange
    let file1 = Stub.SourceFile1Name
    let file2 = Stub.SourceFile2Name
    let files = [ file1; file2 ]
    let ioMock =
        IoMock.Create()
        |> IoMock.AddFile file1 "let a = true"
        |> IoMock.AddFile file2 "let x = 42"

    // Act
    Sabota.Discovery.Discovery.discoverAllMutations
        ioMock.InMemoryFileSystem.IO
        Map.empty
        files
        Stub.AllMutationCategories

    // Assert
    |> TestApp.Assert_Discovery_TotalFiles 2
    |> TestApp.Assert_Discovery_TotalMutations 1
    |> ignore

[<Fact>]
let ``14. when all files are empty of mutations, summary reports zero mutations`` () =
    // Arrange
    let file1 = Stub.SourceFile1Name
    let file2 = Stub.SourceFile2Name
    let files = [ file1; file2 ]
    let ioMock =
        IoMock.Create()
        |> IoMock.AddFile file1 "let x = 42"
        |> IoMock.AddFile file2 "let y = \"hello\""

    // Act
    Sabota.Discovery.Discovery.discoverAllMutations
        ioMock.InMemoryFileSystem.IO
        Map.empty
        files
        Stub.AllMutationCategories

    // Assert
    |> TestApp.Assert_Discovery_TotalFiles 2
    |> TestApp.Assert_Discovery_TotalMutations 0
    |> ignore

[<Fact>]
let ``15. when files are scanned, per-file entries list each file with its mutation count`` () =
    // Arrange
    let file1 = Stub.SourceFile1Name
    let file2 = Stub.SourceFile2Name
    let files = [ file1; file2 ]
    let ioMock =
        IoMock.Create()
        |> IoMock.AddFile file1 "let a = true\nlet b = false"
        |> IoMock.AddFile file2 "let x = 42"

    // Act
    let summary =
        Sabota.Discovery.Discovery.discoverAllMutations
            ioMock.InMemoryFileSystem.IO
            Map.empty
            files
            Stub.AllMutationCategories

    // Assert
    summary
    |> TestApp.Assert_Discovery_FileExists file1
    |> TestApp.Assert_Discovery_FileExists file2
    |> ignore
    summary.Files
    |> List.find (fun fileSummary -> fileSummary.File = file1)
    |> TestApp.Assert_FileMutation_Count 2
    |> ignore
    summary.Files
    |> List.find (fun fileSummary -> fileSummary.File = file2)
    |> TestApp.Assert_FileMutation_Count 0
    |> ignore

[<Fact>]
let ``16. when empty file list is scanned, summary reports zero files and mutations`` () =
    // Arrange
    let files : string list = []
    let ioMock = IoMock.Create()

    // Act
    Sabota.Discovery.Discovery.discoverAllMutations
        ioMock.InMemoryFileSystem.IO
        Map.empty
        files
        Stub.AllMutationCategories

    // Assert
    |> TestApp.Assert_Discovery_TotalFiles 0
    |> TestApp.Assert_Discovery_TotalMutations 0
    |> ignore

[<Fact>]
let ``17. when category filter is applied to multiple files, only matching mutations are counted`` () =
    // Arrange
    let file1 = Stub.SourceFile1Name
    let files = [ file1 ]
    let categories = [ MutationCategory.Boolean ]
    let ioMock =
        IoMock.Create()
        |> IoMock.AddFile file1 "let a = true\nlet isEqual x y = x = y"

    // Act
    Sabota.Discovery.Discovery.discoverAllMutations
        ioMock.InMemoryFileSystem.IO
        Map.empty
        files
        categories

    // Assert
    |> TestApp.Assert_Discovery_TotalFiles 1
    |> TestApp.Assert_Discovery_TotalMutations 1
    |> ignore

[<Fact>]
let ``18. when file contains complex expressions, all mutation candidates are discovered`` () =
    // Arrange
    let source = """
    module TestModule
    let check x y =
        if x > 0 && y <> 0 then
            Some (x + y)
        else
            None
    """
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source

    // Act
    Sabota.Discovery.Discovery.discoverMutationsForFile
        ioMock.InMemoryFileSystem.IO
        Map.empty
        filePath
        Stub.AllMutationCategories

    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.GreaterToGreaterOrEqual
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.InequalityToEquality
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.AndToOr
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.SomeToNone
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.PlusToMinus
    |> ignore


[<Fact>]
let ``19. when an enabled custom definition matches source text, the candidate is enriched and applicable`` () =
    // Arrange
    let source = Stub.ConfiguredCustomMutationSource
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            Stub.ConfiguredCustomMutationDefinitions
            filePath
            Stub.AllMutationCategories
    candidates
    |> List.head
    |> Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_CustomMutationKind_Has Stub.ConfiguredCustomMutationDescription
    |> List.head
    |> TestApp.Assert_Enriched_Original Stub.ConfiguredCustomMutationOriginal
    |> TestApp.Assert_Enriched_Replacement Stub.ConfiguredCustomMutationReplacement
    |> TestApp.Assert_Enriched_SurvivorInterpretation Stub.ConfiguredCustomMutationSurvivorInterpretation
    |> ignore
    ioMock
    |> IoMock.Assert_File_Content_Equal filePath Stub.ConfiguredCustomMutationExpectedSource
    |> ignore


[<Fact>]
let ``20. when a custom union case appears in code and text, only the syntax expression is mutated`` () =
    // Arrange
    let source = Stub.CustomUnionCaseSource
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source
    let expectedSource =
        String.concat "\n"
            [ Stub.CustomUnionCaseComment
              Stub.CustomUnionCaseStringLiteral
              Stub.CustomUnionCaseExpectedMutation ]

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            Stub.CustomUnionCaseMutationDefinitions
            filePath
            [ MutationCategory.Custom ]
    candidates
    |> List.head
    |> Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_CustomMutationKind_Has Stub.CustomUnionCaseMutationName
    |> ignore
    Assert.Equal(Some expectedSource, ioMock.InMemoryFileSystem.GetFileContent filePath)


[<Fact>]
let ``21. when a method and a union case share a name, only the union case is mutated`` () =
    // Arrange
    let filePath = Stub.TestFsName
    let ioMock =
        IoMock.Create()
        |> IoMock.AddFile filePath Stub.CustomUnionCaseMethodCollisionSource

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            Stub.CustomUnionCaseMethodCollisionMutationDefinitions
            filePath
            [ MutationCategory.Custom ]
    candidates
    |> List.head
    |> Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_CustomMutationKind_Has Stub.CustomUnionCaseMethodCollisionMutationName
    |> ignore
    ioMock
    |> IoMock.Assert_File_Content_Equal filePath Stub.CustomUnionCaseMethodCollisionExpectedSource
    |> ignore


[<Fact>]
let ``22. when a case label is shared across union types, only the qualified union case is mutated`` () =
    // Arrange
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath Stub.CustomDuplicateUnionCaseSource

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            Stub.CustomDuplicateUnionCaseMutationDefinitions
            filePath
            [ MutationCategory.Custom ]
    candidates
    |> List.head
    |> Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_CustomMutationKind_Has Stub.CustomDuplicateUnionCaseMutationName
    |> ignore
    ioMock
    |> IoMock.Assert_File_Content_Equal filePath Stub.CustomDuplicateUnionCaseExpectedSource
    |> ignore


[<Fact>]
let ``23. when a payload-bearing union case is replaced by a compatible case, its payload is preserved`` () =
    // Arrange
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath Stub.CustomPayloadUnionSource

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            Stub.CustomPayloadUnionMutationDefinitions
            filePath
            [ MutationCategory.Custom ]
    candidates
    |> List.head
    |> Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_CustomMutationKind_Has Stub.CustomPayloadUnionMutationName
    |> ignore
    ioMock
    |> IoMock.Assert_File_Content_Equal filePath Stub.CustomPayloadUnionExpectedSource
    |> ignore


[<Fact>]
let ``24. when a generated union mutation is applied at an external use site, tuple payload values are preserved`` () =
    // Arrange
    let filePath = Stub.TestFsName
    let declarationFilePath = Stub.CustomExternalPayloadUnionDeclarationFileName
    let files = [ filePath; declarationFilePath ]
    let ioMock =
        IoMock.Create()
        |> IoMock.AddFile filePath Stub.CustomExternalPayloadUnionSource
        |> IoMock.AddFile declarationFilePath Stub.CustomExternalPayloadUnionDeclarationSource

    // Act
    let summary =
        Sabota.Discovery.Discovery.discoverAllMutations
            ioMock.InMemoryFileSystem.IO
            Stub.CustomExternalPayloadUnionMutationDefinitions
            files
            [ MutationCategory.Custom ]
    let discoveredUnionCases =
        files
        |> Sabota.Discovery.UnionDiscovery.discoverUnionCases ioMock.InMemoryFileSystem.IO
    let candidates =
        Sabota.Discovery.Discovery.getUnionCasesCandidates
            ioMock.InMemoryFileSystem.IO
            Stub.CustomExternalPayloadUnionMutationDefinitions
            discoveredUnionCases
            filePath
            [ MutationCategory.Custom ]
    candidates
    |> List.head
    |> Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    Assert.Equal(1, summary.TotalMutations)
    Assert.Equal(
        1,
        summary.Files
        |> List.find (fun fileSummary -> fileSummary.File = filePath)
        |> _.MutationCount)
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_CustomMutationKind_Has Stub.CustomExternalPayloadUnionMutationName
    |> ignore
    ioMock
    |> IoMock.Assert_File_Content_Equal filePath Stub.CustomExternalPayloadUnionExpectedSource
    |> ignore


[<Fact>]
let ``25. when a generated mutation matches a DU declaration, only executable uses are candidates`` () =
    // Arrange
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath Stub.CustomNoOpUnionSource

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            Stub.CustomNoOpUnionMutationDefinitions
            filePath
            [ MutationCategory.Custom ]
    candidates
    |> List.iter (Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO)

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 2
    |> TestApp.Assert_CustomMutationKind_Count Stub.CustomNoOpUnionMutationName 2
    |> ignore
    ioMock
    |> IoMock.Assert_File_Content_Equal filePath Stub.CustomNoOpUnionExpectedSource
    |> ignore


[<Fact>]
let ``26. when a generated replacement belongs to another union, the original case is not a candidate`` () =
    // Arrange
    let filePath = Stub.TestFsName
    let replacementFilePath = Stub.CustomCrossUnionReplacementFileName
    let files = [ filePath; replacementFilePath ]
    let source = Stub.CustomCrossUnionSource
    let ioMock =
        IoMock.Create()
        |> IoMock.AddFile filePath source
        |> IoMock.AddFile replacementFilePath Stub.CustomCrossUnionReplacementSource

    // Act
    let discoveredUnionCases =
        files
        |> Sabota.Discovery.UnionDiscovery.discoverUnionCases ioMock.InMemoryFileSystem.IO
    let parsedInput = Sabota.Model.CompilerDiagnostics.parseFile filePath source |> _.ParseTree
    
    Sabota.Discovery.Visitor.findMutationCandidatesWithSource
        discoveredUnionCases
        Stub.CustomNoOpUnionMutationDefinitions
        [ MutationCategory.Custom ]
        filePath
        source
        parsedInput

    // Assert
    |> TestApp.Assert_Candidates_Count 0
    |> ignore


[<Fact>]
let ``27. when a custom label does not follow the generated convention, a cross-union replacement is still rejected`` () =
    // Arrange
    let filePath = Stub.TestFsName
    let replacementFilePath = Stub.CustomCrossUnionReplacementFileName
    let files = [ filePath; replacementFilePath ]
    let source = Stub.CustomCrossUnionSource
    let ioMock =
        IoMock.Create()
        |> IoMock.AddFile filePath source
        |> IoMock.AddFile replacementFilePath Stub.CustomCrossUnionReplacementSource
    let customMutations =
        Map.ofList [ "Manual label", Stub.CustomNoOpUnionMutationDefinition ]

    // Act
    let discoveredUnionCases =
        files
        |> Sabota.Discovery.UnionDiscovery.discoverUnionCases ioMock.InMemoryFileSystem.IO
    let parsedInput = Sabota.Model.CompilerDiagnostics.parseFile filePath source |> _.ParseTree

    Sabota.Discovery.Visitor.findMutationCandidatesWithSource
        discoveredUnionCases
        customMutations
        [ MutationCategory.Custom ]
        filePath
        source
        parsedInput

    // Assert
    |> TestApp.Assert_Candidates_Count 0
    |> ignore


[<Fact>]
let ``28. when generated mutation names repeat across modules, the scoped mutation targets only its union`` () =
    // Arrange
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath Stub.InitScopedUnionSource

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            Stub.CustomScopedUnionMutationDefinitions
            filePath
            [ MutationCategory.Custom ]
    candidates
    |> List.head
    |> Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_CustomMutationKind_Has Stub.CustomScopedUnionMutationName
    |> ignore
    ioMock
    |> IoMock.Assert_File_Content_Equal filePath Stub.CustomScopedUnionExpectedSource
    |> ignore


[<Fact>]
let ``29. when a custom union case appears in a match pattern, the case label is a candidate`` () =
    // Arrange
    let source =
        "type PayloadResult = | PayloadSuccess of string | PayloadAlternative of string\n"
        + "let value result =\n"
        + "    match result with\n"
        + "    | PayloadSuccess text -> text\n"
        + "    | PayloadAlternative text -> text"
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source
    let mutationName = "PayloadSuccessToPayloadAlternative"
    let mutationDefinition =
        { Original = "PayloadSuccess"
          Replacement = "PayloadAlternative"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that PayloadSuccess became PayloadAlternative." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            mutations
            filePath
            [ MutationCategory.Custom ]
    candidates
    |> List.head
    |> Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_CustomMutationKind_Has mutationName
    |> ignore
    Assert.Equal(Some "PayloadResult", candidates.Head.CustomUnionTypeName)
    ioMock
    |> IoMock.Assert_File_Content_Equal
        filePath
        (source.Replace("| PayloadSuccess text ->", "| PayloadAlternative text ->"))
    |> ignore


[<Fact>]
let ``30. when a legacy unqualified case name is ambiguous, compatible same-union mutations are still candidates`` () =
    // Arrange
    let source =
        "type FirstResult = | LegacyOriginal | FirstReplacement\n"
        + "type SecondResult = | LegacyOriginal | SecondOnly\n"
        + "let value : FirstResult = LegacyOriginal"
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source
    let mutationName = "LegacyOriginalToFirstReplacement"
    let mutationDefinition =
        { Original = "LegacyOriginal"
          Replacement = "FirstReplacement"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that LegacyOriginal became FirstReplacement." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            mutations
            filePath
            [ MutationCategory.Custom ]
    candidates
    |> List.head
    |> Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_CustomMutationKind_Has mutationName
    |> ignore
    ioMock
    |> IoMock.Assert_File_Content_Equal
        filePath
        (source.Replace("= LegacyOriginal", "= FirstReplacement"))
    |> ignore


[<Fact>]
let ``31. when a qualified custom case name is used unqualified, only its module case is a candidate`` () =
    // Arrange
    let source =
        "module Core.IdentificationStep\n"
        + "type IdentificationEvent = | VerifyEmailResponse | LogoutRequested\n"
        + "let value = VerifyEmailResponse\n"
        + "module Other =\n"
        + "    type OtherEvent = | VerifyEmailResponse | LogoutRequested\n"
        + "    let otherValue = VerifyEmailResponse"
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source
    let mutationName = "VerifyEmailResponseToLogoutRequested"
    let mutationDefinition =
        { Original = "VerifyEmailResponse"
          Replacement = "Core.IdentificationStep.IdentificationEvent.LogoutRequested"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that VerifyEmailResponse became LogoutRequested." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            mutations
            filePath
            [ MutationCategory.Custom ]
    candidates
    |> List.head
    |> Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_CustomMutationKind_Has mutationName
    |> ignore
    ioMock
    |> IoMock.Assert_File_Content_Equal
        filePath
        (source.Replace(
            "let value = VerifyEmailResponse",
            "let value = IdentificationEvent.LogoutRequested"))
    |> ignore


[<Fact>]
let ``32. a qualified case from another union is not a custom mutation candidate`` () =
    // Arrange
    let source =
        "module Core.IdentificationStep\n"
        + "type EventName = | VerifyEmailResponse | OtherEvent\n"
        + "type IdentificationEvent = | VerifyEmailResponse | LogoutRequested\n"
        + "let decode (eventName: EventName) =\n"
        + "    match eventName with\n"
        + "    | EventName.VerifyEmailResponse -> 0"
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source
    let mutationName = "VerifyEmailResponseToLogoutRequested"
    let mutationDefinition =
        { Original = "VerifyEmailResponse"
          Replacement = "Core.IdentificationStep.IdentificationEvent.LogoutRequested"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that VerifyEmailResponse became LogoutRequested." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    // Act
    Sabota.Discovery.Discovery.discoverMutationsForFile
        ioMock.InMemoryFileSystem.IO
        mutations
        filePath
        [ MutationCategory.Custom ]

    // Assert
    |> TestApp.Assert_Candidates_Count 0
    |> ignore


[<Fact>]
let ``33. an ambiguous unqualified case in another union's match is not a custom mutation candidate`` () =
    // Arrange
    let source =
        "module Core.IdentificationStep\n"
        + "type EventName = | VerifyEmailResponse | OtherEvent\n"
        + "type IdentificationEvent = | VerifyEmailResponse | LogoutRequested\n"
        + "let decode (eventName: EventName) =\n"
        + "    match eventName with\n"
        + "    | VerifyEmailResponse -> 0"
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source
    let mutationName = "VerifyEmailResponseToLogoutRequested"
    let mutationDefinition =
        { Original = "VerifyEmailResponse"
          Replacement = "Core.IdentificationStep.IdentificationEvent.LogoutRequested"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that VerifyEmailResponse became LogoutRequested." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    // Act
    Sabota.Discovery.Discovery.discoverMutationsForFile
        ioMock.InMemoryFileSystem.IO
        mutations
        filePath
        [ MutationCategory.Custom ]

    // Assert
    |> TestApp.Assert_Candidates_Count 0
    |> ignore


[<Fact>]
let ``34. a qualified custom case replacement is shortened inside an Ok expression`` () =
    // Arrange
    let source =
        "module Core.IdentificationStep\n"
        + "type EventName = | VerifyEmailResponse\n"
        + "type IdentificationEvent = | VerifyEmailResponse | LogoutRequested\n"
        + "let decode (eventName: EventName) : Result<IdentificationEvent, string> =\n"
        + "    match eventName with\n"
        + "    | EventName.VerifyEmailResponse -> Ok VerifyEmailResponse"
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source
    let mutationName = "VerifyEmailResponseToLogoutRequested"
    let mutationDefinition =
        { Original = "VerifyEmailResponse"
          Replacement = "Core.IdentificationStep.IdentificationEvent.LogoutRequested"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that VerifyEmailResponse became LogoutRequested." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    // Act
    let candidates =
        Sabota.Discovery.Discovery.discoverMutationsForFile
            ioMock.InMemoryFileSystem.IO
            mutations
            filePath
            [ MutationCategory.Custom ]
    candidates
    |> List.head
    |> Sabota.Infrastructure.Files.applyMutation ioMock.InMemoryFileSystem.IO

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> ignore
    ioMock
    |> IoMock.Assert_File_Content_Equal
        filePath
        (source.Replace(
            "Ok VerifyEmailResponse",
            "Ok IdentificationEvent.LogoutRequested"))
    |> ignore

[<Fact>]
let ``35. custom candidate resolves its DU identity when configured case names are ambiguous`` () =
    // Arrange
    let source =
        String.concat Environment.NewLine
            [ "module Root"
              ""
              "module First ="
              "    type Choice = | Alpha | Beta"
              ""
              "module Second ="
              "    type Choice = | Alpha | Beta"
              ""
              "module Use ="
              "    open First"
              "    let selected: First.Choice = Alpha" ]
    let filePath = Stub.TestFsName
    let ioMock = IoMock.Create() |> IoMock.AddFile filePath source
    let mutationName = "AlphaToBeta"
    let mutationDefinition =
        { Original = "Alpha"
          Replacement = "Beta"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect Alpha becoming Beta." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    // Act
    let discoveredUnionCases =
        [ filePath ]
        |> Sabota.Discovery.UnionDiscovery.discoverUnionCases ioMock.InMemoryFileSystem.IO
    let candidates =
        Sabota.Discovery.Discovery.getUnionCasesCandidates
            ioMock.InMemoryFileSystem.IO
            mutations
            discoveredUnionCases
            filePath
            [ MutationCategory.Custom ]

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> ignore
    Assert.Equal(Some "Root.First.Choice", candidates.Head.CustomUnionTypeName)
