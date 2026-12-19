module Tests._008_MutationDiscovery

open System
open Sabota.MutationTypes
open Xunit
open Sabota.MutationCandidates
open TestApp

// --- discoverMutationsForFile tests ---

[<Fact>]
let ``01. when file contains boolean literals, discovery returns matching candidates`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = "let flag = true\nlet other = false"
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)

    try
        // Act
        let candidates = Sabota.Discovery.discoverMutationsForFile Map.empty filePath Stub.AllMutationCategories

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 2
        |> TestApp.Assert_MutationKind_Has BuiltInMutation.TrueToFalse
        |> TestApp.Assert_MutationKind_Has BuiltInMutation.FalseToTrue
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``02. when file has no mutatable code, discovery returns empty list`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = "let x = 42\nlet y = \"hello\""
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)

    try
        // Act
        let candidates = Sabota.Discovery.discoverMutationsForFile Map.empty filePath Stub.AllMutationCategories

        // Assert
        candidates
        |> TestApp.Assert_NoCandidates
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``03. when file contains multiple mutation types, all are discovered`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = """
    let isEqual x y = x = y
    let flag = true
    let add a b = a + b
    """
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)

    try
        // Act
        let candidates = Sabota.Discovery.discoverMutationsForFile Map.empty filePath Stub.AllMutationCategories

        // Assert
        candidates
        |> TestApp.Assert_MutationKind_Has BuiltInMutation.EqualityToInequality
        |> TestApp.Assert_MutationKind_Has BuiltInMutation.TrueToFalse
        |> TestApp.Assert_MutationKind_Has BuiltInMutation.PlusToMinus
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``04. when file contains string concatenation, discovery excludes arithmetic mutation`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = "let imageUrl (url: string) = url + \".webp\""
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)

    try
        let candidates = Sabota.Discovery.discoverMutationsForFile Map.empty filePath [ MutationCategory.Arithmetic ]

        Assert.DoesNotContain(candidates, fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.PlusToMinus)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``05. when file contains numeric addition, discovery keeps arithmetic mutation`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = "let add (left: int) (right: int) = left + right"
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)

    try
        let candidates = Sabota.Discovery.discoverMutationsForFile Map.empty filePath [ MutationCategory.Arithmetic ]

        Assert.Contains(candidates, fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.PlusToMinus)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``06. when file contains generic addition, discovery keeps arithmetic mutation`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = "let add left right = left + right"
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)

    try
        let candidates = Sabota.Discovery.discoverMutationsForFile Map.empty filePath [ MutationCategory.Arithmetic ]

        Assert.Contains(candidates, fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.PlusToMinus)
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``07. when semantic check results are unavailable, discovery excludes arithmetic but keeps boolean mutations`` () =
    let source = "let add (left: int) (right: int) = left + right\nlet enabled = true"
    let parsedInput = TestApp.parseSource source

    let candidates =
        Sabota.Visitor.findMutationCandidatesWithSemanticCheck
            []
            Map.empty
            [ MutationCategory.Arithmetic; MutationCategory.Boolean ]
            "semantic-check-unavailable.fs"
            source
            parsedInput
            None

    Assert.DoesNotContain(candidates, fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.PlusToMinus)
    Assert.Contains(candidates, fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.TrueToFalse)

[<Fact>]
let ``08. when discovery is limited to one category, only that category is returned`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = """
    let isEqual x y = x = y
    let flag = true
    """
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)
    let categories = [ MutationCategory.Equality ]

    try
        // Act
        let candidates = Sabota.Discovery.discoverMutationsForFile Map.empty filePath categories

        // Assert
        candidates
        |> TestApp.Assert_MutationKind_Has BuiltInMutation.EqualityToInequality
        |> fun c ->
            let hasNonEquality = c |> List.exists (fun cand -> cand.Kind <> BuiltIn BuiltInMutation.EqualityToInequality)
            Assert.False(hasNonEquality, "Expected only Equality category mutations")
            c
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``09. when discovered candidates are enriched, original and replacement are set`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = "let flag = true"
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)

    try
        // Act
        let candidates = Sabota.Discovery.discoverMutationsForFile Map.empty filePath Stub.AllMutationCategories

        // Assert
        let candidate = candidates |> List.find (fun c -> c.Kind = BuiltIn BuiltInMutation.TrueToFalse)
        candidate
        |> TestApp.Assert_Enriched_Original "true"
        |> TestApp.Assert_Enriched_Replacement "false"
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``10. when discovered candidates include file path, it matches the input file`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = "let flag = true"
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.CustomFsName, source)

    try
        // Act
        let candidates = Sabota.Discovery.discoverMutationsForFile Map.empty filePath Stub.AllMutationCategories

        // Assert
        candidates
        |> TestApp.Assert_AllCandidatesFile filePath
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

// --- discoverAllMutations tests ---

[<Fact>]
let ``11. when multiple files are scanned, summary reports correct file count`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let file1 = TestApp.CreateFileWithContent(baseDir, Stub.SourceFile1Name, "let a = true")
    let file2 = TestApp.CreateFileWithContent(baseDir, Stub.SourceFile2Name, "let b = false")
    let files = [ file1; file2 ]

    try
        // Act
        let summary = Sabota.Discovery.discoverAllMutations Map.empty files Stub.AllMutationCategories

        // Assert
        summary
        |> TestApp.Assert_Discovery_TotalFiles 2
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``12. when multiple files are scanned, summary reports correct total mutations`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let file1 = TestApp.CreateFileWithContent(baseDir, Stub.SourceFile1Name, "let a = true")
    let file2 = TestApp.CreateFileWithContent(baseDir, Stub.SourceFile2Name, "let b = false")
    let files = [ file1; file2 ]

    try
        // Act
        let summary = Sabota.Discovery.discoverAllMutations Map.empty files Stub.AllMutationCategories

        // Assert
        summary
        |> TestApp.Assert_Discovery_TotalMutations 2
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``13. when one file has no mutations, summary reflects only the mutations that exist`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let file1 = TestApp.CreateFileWithContent(baseDir, Stub.SourceFile1Name, "let a = true")
    let file2 = TestApp.CreateFileWithContent(baseDir, Stub.SourceFile2Name, "let x = 42")
    let files = [ file1; file2 ]

    try
        // Act
        let summary = Sabota.Discovery.discoverAllMutations Map.empty files Stub.AllMutationCategories

        // Assert
        summary
        |> TestApp.Assert_Discovery_TotalFiles 2
        |> TestApp.Assert_Discovery_TotalMutations 1
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``14. when all files are empty of mutations, summary reports zero mutations`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let file1 = TestApp.CreateFileWithContent(baseDir, Stub.SourceFile1Name, "let x = 42")
    let file2 = TestApp.CreateFileWithContent(baseDir, Stub.SourceFile2Name, "let y = \"hello\"")
    let files = [ file1; file2 ]

    try
        // Act
        let summary = Sabota.Discovery.discoverAllMutations Map.empty files Stub.AllMutationCategories

        // Assert
        summary
        |> TestApp.Assert_Discovery_TotalFiles 2
        |> TestApp.Assert_Discovery_TotalMutations 0
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``15. when files are scanned, per-file entries list each file with its mutation count`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let file1 = TestApp.CreateFileWithContent(baseDir, Stub.SourceFile1Name, "let a = true\nlet b = false")
    let file2 = TestApp.CreateFileWithContent(baseDir, Stub.SourceFile2Name, "let x = 42")
    let files = [ file1; file2 ]

    try
        // Act
        let summary = Sabota.Discovery.discoverAllMutations Map.empty files Stub.AllMutationCategories

        // Assert
        summary
        |> TestApp.Assert_Discovery_FileExists file1
        |> TestApp.Assert_Discovery_FileExists file2
        |> fun s ->
            let entry1 = s.Files |> List.find (fun fs -> fs.File = file1)
            entry1 |> TestApp.Assert_FileMutation_Count 2 |> ignore
            let entry2 = s.Files |> List.find (fun fs -> fs.File = file2)
            entry2 |> TestApp.Assert_FileMutation_Count 0 |> ignore
            s
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``16. when empty file list is scanned, summary reports zero files and mutations`` () =
    // Act
    let summary = Sabota.Discovery.discoverAllMutations Map.empty [] Stub.AllMutationCategories

    // Assert
    summary
    |> TestApp.Assert_Discovery_TotalFiles 0
    |> TestApp.Assert_Discovery_TotalMutations 0
    |> ignore

[<Fact>]
let ``17. when category filter is applied to multiple files, only matching mutations are counted`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let file1 = TestApp.CreateFileWithContent(baseDir, Stub.SourceFile1Name, "let a = true\nlet isEqual x y = x = y")
    let files = [ file1 ]
    let categories = [ MutationCategory.Boolean ]

    try
        // Act
        let summary = Sabota.Discovery.discoverAllMutations Map.empty files categories

        // Assert
        summary
        |> TestApp.Assert_Discovery_TotalFiles 1
        |> TestApp.Assert_Discovery_TotalMutations 1
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``18. when file contains complex expressions, all mutation candidates are discovered`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = """
    module TestModule
    let check x y =
        if x > 0 && y <> 0 then
            Some (x + y)
        else
            None
    """
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)

    try
        // Act
        let candidates = Sabota.Discovery.discoverMutationsForFile Map.empty filePath Stub.AllMutationCategories

        // Assert
        candidates
        |> TestApp.Assert_MutationKind_Has BuiltInMutation.GreaterToGreaterOrEqual
        |> TestApp.Assert_MutationKind_Has BuiltInMutation.InequalityToEquality
        |> TestApp.Assert_MutationKind_Has BuiltInMutation.AndToOr
        |> TestApp.Assert_MutationKind_Has BuiltInMutation.SomeToNone
        |> TestApp.Assert_MutationKind_Has BuiltInMutation.PlusToMinus
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``19. when an enabled custom definition matches source text, the candidate is enriched and applicable`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = Stub.ConfiguredCustomMutationSource
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                Stub.ConfiguredCustomMutationDefinitions
                filePath
                Stub.AllMutationCategories

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 1
        |> TestApp.Assert_CustomMutationKind_Has Stub.ConfiguredCustomMutationDescription
        |> List.head
        |> TestApp.Assert_Enriched_Original Stub.ConfiguredCustomMutationOriginal
        |> TestApp.Assert_Enriched_Replacement Stub.ConfiguredCustomMutationReplacement
        |> TestApp.Assert_Enriched_SurvivorInterpretation Stub.ConfiguredCustomMutationSurvivorInterpretation
        |> ignore

        candidates
        |> List.head
        |> Sabota.Files.applyMutation

        filePath
        |> TestApp.Assert_FileContent_Equal Stub.ConfiguredCustomMutationExpectedSource
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``20. when a custom union case appears in code and text, only the syntax expression is mutated`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source = Stub.CustomUnionCaseSource
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)
    let expectedSource =
        String.concat "\n"
            [ Stub.CustomUnionCaseComment
              Stub.CustomUnionCaseStringLiteral
              Stub.CustomUnionCaseExpectedMutation ]

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                Stub.CustomUnionCaseMutationDefinitions
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 1
        |> TestApp.Assert_CustomMutationKind_Has Stub.CustomUnionCaseMutationName
        |> ignore

        candidates
        |> List.head
        |> Sabota.Files.applyMutation

        filePath
        |> TestApp.Assert_FileContent_Equal expectedSource
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``21. when a method and a union case share a name, only the union case is mutated`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.CustomUnionCaseMethodCollisionSource)

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                Stub.CustomUnionCaseMethodCollisionMutationDefinitions
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 1
        |> TestApp.Assert_CustomMutationKind_Has Stub.CustomUnionCaseMethodCollisionMutationName
        |> List.head
        |> Sabota.Files.applyMutation
        |> ignore

        filePath
        |> TestApp.Assert_FileContent_Equal Stub.CustomUnionCaseMethodCollisionExpectedSource
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``22. when a case label is shared across union types, only the qualified union case is mutated`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.CustomDuplicateUnionCaseSource)

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                Stub.CustomDuplicateUnionCaseMutationDefinitions
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 1
        |> TestApp.Assert_CustomMutationKind_Has Stub.CustomDuplicateUnionCaseMutationName
        |> List.head
        |> Sabota.Files.applyMutation
        |> ignore

        filePath
        |> TestApp.Assert_FileContent_Equal Stub.CustomDuplicateUnionCaseExpectedSource
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``23. when a payload-bearing union case is replaced by a compatible case, its payload is preserved`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.CustomPayloadUnionSource)

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                Stub.CustomPayloadUnionMutationDefinitions
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 1
        |> TestApp.Assert_CustomMutationKind_Has Stub.CustomPayloadUnionMutationName
        |> List.head
        |> Sabota.Files.applyMutation
        |> ignore

        filePath
        |> TestApp.Assert_FileContent_Equal Stub.CustomPayloadUnionExpectedSource
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``24. when a generated union mutation is applied at an external use site, tuple payload values are preserved`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.CustomExternalPayloadUnionSource)
    let declarationFilePath =
        TestApp.CreateFileWithContent(
            baseDir,
            Stub.CustomExternalPayloadUnionDeclarationFileName,
            Stub.CustomExternalPayloadUnionDeclarationSource)

    try
        // Act
        let summary =
            Sabota.Discovery.discoverAllMutations
                Stub.CustomExternalPayloadUnionMutationDefinitions
                [ filePath; declarationFilePath ]
                [ MutationCategory.Custom ]
        Assert.Equal(1, summary.TotalMutations)
        Assert.Equal(
            1,
            summary.Files
            |> List.find (fun fileSummary -> fileSummary.File = filePath)
            |> _.MutationCount)

        let discoveredUnionCases =
            [ filePath; declarationFilePath ]
            |> Sabota.UnionDiscovery.discoverUnionCases
        let candidates =
            Sabota.Discovery.getUnionCasesCandidates
                Stub.CustomExternalPayloadUnionMutationDefinitions
                discoveredUnionCases
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 1
        |> TestApp.Assert_CustomMutationKind_Has Stub.CustomExternalPayloadUnionMutationName
        |> List.head
        |> Sabota.Files.applyMutation
        |> ignore

        filePath
        |> TestApp.Assert_FileContent_Equal Stub.CustomExternalPayloadUnionExpectedSource
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``25. when a generated mutation matches a DU declaration, only executable uses are candidates`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.CustomNoOpUnionSource)

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                Stub.CustomNoOpUnionMutationDefinitions
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 2
        |> TestApp.Assert_CustomMutationKind_Count Stub.CustomNoOpUnionMutationName 2
        |> List.iter Sabota.Files.applyMutation

        filePath
        |> TestApp.Assert_FileContent_Equal Stub.CustomNoOpUnionExpectedSource
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``26. when a generated replacement belongs to another union, the original case is not a candidate`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.CustomCrossUnionSource)
    let replacementFilePath =
        TestApp.CreateFileWithContent(baseDir, Stub.CustomCrossUnionReplacementFileName, Stub.CustomCrossUnionReplacementSource)

    try
        // Act
        let discoveredUnionCases =
            [ filePath; replacementFilePath ]
            |> Sabota.UnionDiscovery.discoverUnionCases
        let candidates =
            Sabota.Discovery.getUnionCasesCandidates
                Stub.CustomNoOpUnionMutationDefinitions
                discoveredUnionCases
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 0
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``27. when a custom label does not follow the generated convention, a cross-union replacement is still rejected`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.CustomCrossUnionSource)
    let replacementFilePath =
        TestApp.CreateFileWithContent(baseDir, Stub.CustomCrossUnionReplacementFileName, Stub.CustomCrossUnionReplacementSource)
    let customMutations =
        Map.ofList [ "Manual label", Stub.CustomNoOpUnionMutationDefinition ]

    try
        // Act
        let discoveredUnionCases =
            [ filePath; replacementFilePath ]
            |> Sabota.UnionDiscovery.discoverUnionCases
        let candidates =
            Sabota.Discovery.getUnionCasesCandidates
                customMutations
                discoveredUnionCases
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 0
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``28. when generated mutation names repeat across modules, the scoped mutation targets only its union`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, Stub.InitScopedUnionSource)

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                Stub.CustomScopedUnionMutationDefinitions
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 1
        |> TestApp.Assert_CustomMutationKind_Has Stub.CustomScopedUnionMutationName
        |> List.head
        |> Sabota.Files.applyMutation
        |> ignore

        filePath
        |> TestApp.Assert_FileContent_Equal Stub.CustomScopedUnionExpectedSource
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``29. when a custom union case appears in a match pattern, the case label is a candidate`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source =
        "type PayloadResult = | PayloadSuccess of string | PayloadAlternative of string\n"
        + "let value result =\n"
        + "    match result with\n"
        + "    | PayloadSuccess text -> text\n"
        + "    | PayloadAlternative text -> text"
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)
    let mutationName = "PayloadSuccessToPayloadAlternative"
    let mutationDefinition =
        { Original = "PayloadSuccess"
          Replacement = "PayloadAlternative"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that PayloadSuccess became PayloadAlternative." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                mutations
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 1
        |> TestApp.Assert_CustomMutationKind_Has mutationName
        |> List.head
        |> fun candidate ->
            Assert.Equal(Some "PayloadResult", candidate.CustomUnionTypeName)
            Sabota.Files.applyMutation candidate
        |> ignore

        filePath
        |> TestApp.Assert_FileContent_Equal (
            source.Replace("| PayloadSuccess text ->", "| PayloadAlternative text ->"))
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``30. when a legacy unqualified case name is ambiguous, compatible same-union mutations are still candidates`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source =
        "type FirstResult = | LegacyOriginal | FirstReplacement\n"
        + "type SecondResult = | LegacyOriginal | SecondOnly\n"
        + "let value : FirstResult = LegacyOriginal"
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)
    let mutationName = "LegacyOriginalToFirstReplacement"
    let mutationDefinition =
        { Original = "LegacyOriginal"
          Replacement = "FirstReplacement"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that LegacyOriginal became FirstReplacement." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                mutations
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 1
        |> TestApp.Assert_CustomMutationKind_Has mutationName
        |> List.head
        |> Sabota.Files.applyMutation
        |> ignore

        filePath
        |> TestApp.Assert_FileContent_Equal (
            source.Replace("= LegacyOriginal", "= FirstReplacement"))
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``31. when a qualified custom case name is used unqualified, only its module case is a candidate`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source =
        "module Core.IdentificationStep\n"
        + "type IdentificationEvent = | VerifyEmailResponse | LogoutRequested\n"
        + "let value = VerifyEmailResponse\n"
        + "module Other =\n"
        + "    type OtherEvent = | VerifyEmailResponse | LogoutRequested\n"
        + "    let otherValue = VerifyEmailResponse"
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)
    let mutationName = "VerifyEmailResponseToLogoutRequested"
    let mutationDefinition =
        { Original = "VerifyEmailResponse"
          Replacement = "Core.IdentificationStep.IdentificationEvent.LogoutRequested"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that VerifyEmailResponse became LogoutRequested." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                mutations
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 1
        |> TestApp.Assert_CustomMutationKind_Has mutationName
        |> List.head
        |> Sabota.Files.applyMutation
        |> ignore

        filePath
        |> TestApp.Assert_FileContent_Equal (
            source.Replace(
                "let value = VerifyEmailResponse",
                "let value = IdentificationEvent.LogoutRequested"))
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``32. a qualified case from another union is not a custom mutation candidate`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source =
        "module Core.IdentificationStep\n"
        + "type EventName = | VerifyEmailResponse | OtherEvent\n"
        + "type IdentificationEvent = | VerifyEmailResponse | LogoutRequested\n"
        + "let decode (eventName: EventName) =\n"
        + "    match eventName with\n"
        + "    | EventName.VerifyEmailResponse -> 0"
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)
    let mutationName = "VerifyEmailResponseToLogoutRequested"
    let mutationDefinition =
        { Original = "VerifyEmailResponse"
          Replacement = "Core.IdentificationStep.IdentificationEvent.LogoutRequested"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that VerifyEmailResponse became LogoutRequested." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                mutations
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 0
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``33. an ambiguous unqualified case in another union's match is not a custom mutation candidate`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source =
        "module Core.IdentificationStep\n"
        + "type EventName = | VerifyEmailResponse | OtherEvent\n"
        + "type IdentificationEvent = | VerifyEmailResponse | LogoutRequested\n"
        + "let decode (eventName: EventName) =\n"
        + "    match eventName with\n"
        + "    | VerifyEmailResponse -> 0"
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)
    let mutationName = "VerifyEmailResponseToLogoutRequested"
    let mutationDefinition =
        { Original = "VerifyEmailResponse"
          Replacement = "Core.IdentificationStep.IdentificationEvent.LogoutRequested"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that VerifyEmailResponse became LogoutRequested." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                mutations
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 0
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir


[<Fact>]
let ``34. a qualified custom case replacement is shortened inside an Ok expression`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let source =
        "module Core.IdentificationStep\n"
        + "type EventName = | VerifyEmailResponse\n"
        + "type IdentificationEvent = | VerifyEmailResponse | LogoutRequested\n"
        + "let decode (eventName: EventName) : Result<IdentificationEvent, string> =\n"
        + "    match eventName with\n"
        + "    | EventName.VerifyEmailResponse -> Ok VerifyEmailResponse"
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)
    let mutationName = "VerifyEmailResponseToLogoutRequested"
    let mutationDefinition =
        { Original = "VerifyEmailResponse"
          Replacement = "Core.IdentificationStep.IdentificationEvent.LogoutRequested"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect that VerifyEmailResponse became LogoutRequested." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    try
        // Act
        let candidates =
            Sabota.Discovery.discoverMutationsForFile
                mutations
                filePath
                [ MutationCategory.Custom ]

        // Assert
        candidates
        |> TestApp.Assert_Candidates_Count 1
        |> List.head
        |> Sabota.Files.applyMutation
        |> ignore

        filePath
        |> TestApp.Assert_FileContent_Equal (
            source.Replace(
                "Ok VerifyEmailResponse",
                "Ok IdentificationEvent.LogoutRequested"))
        |> ignore
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``35. custom candidate resolves its DU identity when configured case names are ambiguous`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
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
    let filePath = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)
    let mutationName = "AlphaToBeta"
    let mutationDefinition =
        { Original = "Alpha"
          Replacement = "Beta"
          Description = mutationName
          SurvivorInterpretation = "The tests did not detect Alpha becoming Beta." }
    let mutations = Map.ofList [ mutationName, mutationDefinition ]

    try
        let discoveredUnionCases = Sabota.UnionDiscovery.discoverUnionCases [ filePath ]
        let candidates =
            Sabota.Discovery.getUnionCasesCandidates
                mutations
                discoveredUnionCases
                filePath
                [ MutationCategory.Custom ]

        Assert.Single(candidates) |> ignore
        Assert.Equal(Some "Root.First.Choice", candidates.Head.CustomUnionTypeName)
    finally
        TestApp.CleanSimulatedEnvironment baseDir
