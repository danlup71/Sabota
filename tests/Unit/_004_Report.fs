module Tests._004_Report

open System
open Sabota.Types.WorkspaceTypes
open Xunit
open FSharp.Compiler.Text
open Sabota.Types.MutationTypes
open Sabota.Types.MutationCandidates
open Sabota.Types.MutationDefinitions
open Sabota.Report
open TestApp

// --- US-006: Link to surviving mutation location ---

[<Fact>]
let ``01. generateLink produces file URL with line number`` () =
    // Arrange
    let file = "SampleProject/Calculator.fs"
    let range = Range.mkRange file (Position.mkPos 42 13) (Position.mkPos 42 14)
    // Act
    generateLink file range
    // Assert
    |> TestApp.Assert_Contains "Calculator.fs"
    |> TestApp.Assert_Contains "L42"
    |> ignore

[<Fact>]
let ``02. generateLink uses StartLine from range`` () =
    // Arrange
    let file = "test.fs"
    let range = Range.mkRange file (Position.mkPos 5 1) (Position.mkPos 5 10)
    // Act
    generateLink file range
    // Assert
    |> TestApp.Assert_Contains "L5"
    |> ignore

// --- US-007: Original and mutated code previews ---

[<Fact>]
let ``03. generatePreviewOriginal shows current line with > prefix`` () =
    // Arrange
    let source = """
let x = 1
let flag = true
let y = 2
"""
    let range = Range.mkRange "test.fs" (Position.mkPos 3 11) (Position.mkPos 3 15) // "true" on line 3
    // Act
    generatePreviewOriginal source range
    // Assert
    |> TestApp.Assert_Contains "> let flag = true"
    |> ignore

[<Fact>]
let ``04. generatePreviewOriginal includes previous line`` () =
    // Arrange
    let source = """
let x = 1
let flag = true
let y = 2
"""
    let range = Range.mkRange "test.fs" (Position.mkPos 3 11) (Position.mkPos 3 15)
    // Act
    generatePreviewOriginal source range
    // Assert
    |> TestApp.Assert_Contains "let x = 1"
    |> ignore

[<Fact>]
let ``05. generatePreviewOriginal includes next line`` () =
    // Arrange
    let source = """
let x = 1
let flag = true
let y = 2
"""
    let range = Range.mkRange "test.fs" (Position.mkPos 3 11) (Position.mkPos 3 15)
    // Act
    generatePreviewOriginal source range
    // Assert
    |> TestApp.Assert_Contains "let y = 2"
    |> ignore

[<Fact>]
let ``06. generatePreviewOriginal omits previous line when on first line`` () =
    // Arrange
    let source = """
let flag = true
let y = 2
"""
    let range = Range.mkRange "test.fs" (Position.mkPos 2 11) (Position.mkPos 2 15)
    // Act
    generatePreviewOriginal source range
    // Assert
    |> TestApp.Assert_Contains "> let flag = true"
    |> TestApp.Assert_Contains "let y = 2"
    |> fun p ->
        let lines = p.Split('\n')
        Assert.Equal(2, lines.Length)
        p
    |> ignore

[<Fact>]
let ``07. generatePreviewOriginal omits next line when on last line`` () =
    // Arrange
    let source = """
let x = 1
let flag = true
"""
    let range = Range.mkRange "test.fs" (Position.mkPos 3 11) (Position.mkPos 3 15)
    // Act
    generatePreviewOriginal source range
    // Assert
    |> TestApp.Assert_Contains "let x = 1"
    |> TestApp.Assert_Contains "> let flag = true"
    |> ignore

[<Fact>]
let ``08. generatePreviewMutated highlights mutation in red bold`` () =
    // Arrange
    let source = "let flag = true"
    let range = Range.mkRange "test.fs" (Position.mkPos 1 11) (Position.mkPos 1 15)
    // Act
    generatePreviewMutated source range "true" "false"
    // Assert
    |> TestApp.Assert_Contains "<span class=\"mutation-highlight\">"
    |> TestApp.Assert_Contains "</span>"
    |> TestApp.Assert_Contains "false"
    |> ignore

[<Fact>]
let ``09. generatePreviewMutated replaces original with mutated token`` () =
    // Arrange
    let source = "let isEqual x y = x = y"
    let range = Range.mkRange "test.fs" (Position.mkPos 1 20) (Position.mkPos 1 21) // "=" operator
    // Act
    generatePreviewMutated source range "=" "<>"
    // Assert
    |> TestApp.Assert_Contains "<span class=\"mutation-highlight\"><>"
    |> TestApp.Assert_Contains "</span>"
    |> ignore

[<Fact>]
let ``10. generatePreviewMutated includes surrounding lines`` () =
    // Arrange
    let source = """
let x = 1
let flag = true
let y = 2
"""
    let range = Range.mkRange "test.fs" (Position.mkPos 3 11) (Position.mkPos 3 15)
    // Act
    generatePreviewMutated source range "true" "false"
    // Assert
    |> TestApp.Assert_Contains "let x = 1"
    |> TestApp.Assert_Contains "let y = 2"
    |> ignore

// --- US-008: Summary of mutation results ---

[<Fact>]
let ``11. MutationResult contains all required fields`` () =
    // Arrange
    let source = "let flag = true"
    let range = Range.mkRange "test.fs" (Position.mkPos 1 11) (Position.mkPos 1 15)
    let outcome = { Status = Killed; Interpretation = "Test detected change." }
    // Act
    {
        MutationId = 1
        MutationType = BuiltIn TrueToFalse
        File = "test.fs"
        Range = range
        Original = "true"
        Mutated = "false"
        Outcome = outcome
        PreviewOriginal = generatePreviewOriginal source range
        PreviewMutated = generatePreviewMutated source range "true" "false"
        Link = generateLink "test.fs" range
    }
    // Assert
    |> TestApp.Assert_MutationResult_MutationId_Equal 1
    |> TestApp.Assert_MutationResult_Type_Equal TrueToFalse
    |> TestApp.Assert_MutationResult_File_Equal "test.fs"
    |> TestApp.Assert_MutationResult_OutcomeStatus_Equal Killed
    |> TestApp.Assert_MutationResult_PreviewOriginal_NonEmpty
    |> TestApp.Assert_MutationResult_PreviewMutated_NonEmpty
    |> TestApp.Assert_MutationResult_Link_NonEmpty
    |> ignore

[<Fact>]
let ``12. full pipeline generates MutationResult with previews`` () =
    // Arrange
    let source = """
    module TestModule
    let x = 1
    let flag = true
    let y = 2
    """
    // Act
    let parsed = TestApp.parseSource source
    let candidates =
        Sabota.Discovery.Visitor.findMutationCandidatesWithSource
            []
            Map.empty
            Stub.AllMutationCategories
            Stub.TestFsName
            source
            parsed
        |> List.map (enrich Map.empty)
    let candidate = candidates |> List.find (fun c -> c.Kind = BuiltIn BuiltInMutation.TrueToFalse)
    let outcome = { Status = Survived; Interpretation = "Tests did not detect the change." }

    {
        MutationId = candidate.Id
        MutationType = candidate.Kind
        File = candidate.File
        Range = candidate.Range
        Original = candidate.Original
        Mutated = candidate.Replacement
        Outcome = outcome
        PreviewOriginal = generatePreviewOriginal source candidate.Range
        PreviewMutated = generatePreviewMutated source candidate.Range candidate.Original candidate.Replacement
        Link = generateLink candidate.File candidate.Range
    }
    // Assert
    |> TestApp.Assert_MutationResult_PreviewOriginal_NonEmpty
    |> TestApp.Assert_MutationResult_PreviewMutated_NonEmpty
    |> TestApp.Assert_MutationResult_Link_NonEmpty
    |> TestApp.Assert_MutationResult_Link_Contains "file://"
    |> TestApp.Assert_MutationResult_PreviewOriginal_Contains "true"
    |> TestApp.Assert_MutationResult_PreviewMutated_Contains "<span class=\"mutation-highlight\">"
    |> ignore

[<Fact>]
let ``13. getLine returns empty string for out of bounds`` () =
    // Arrange
    let source = """
line1
line2
"""
    // Act & Assert
    Assert.Equal("", getLine source 0)
    Assert.Equal("", getLine source 4)
    Assert.Equal("", getLine source -1)

[<Fact>]
let ``14. getLine returns correct line for valid index`` () =
    // Arrange
    let source = """
line1
line2
line3
"""
    // Act & Assert
    Assert.Equal("line1", getLine source 2)
    Assert.Equal("line2", getLine source 3)
    Assert.Equal("line3", getLine source 4)

[<Fact>]
let ``15. getLine handles CRLF line endings`` () =
    let source = "line1\r\nline2\r\n"

    Assert.Equal("line1", getLine source 1)
    Assert.Equal("line2", getLine source 2)

// --- ControlFlow preview tests ---

[<Fact>]
let ``16. generatePreviewMutated wraps ControlFlow condition with not`` () =
    // Arrange
    // The F# parser includes the leading space in the condition's range
    // "if x > 0 then"
    //    12345678901234567890
    // Range covers " x > 0" (columns 4-9, 1-based: start=4, end=9 exclusive)
    let source = "if x > 0 then 1 else 0"
    let range = Range.mkRange "test.fs" (Position.mkPos 1 4) (Position.mkPos 1 9)
    let redBold = "<span class=\"mutation-highlight\">"
    let reset = "</span>"
    // Act
    generatePreviewMutated source range "if condition then" "if not condition then"
    // Assert
    // Should contain " not (x > 0)" with only "not" highlighted in red span
    |> TestApp.Assert_Contains $"{redBold}not{reset}"
    // The condition should NOT be highlighted
    |> TestApp.Assert_NotContains $"{redBold}not ({redBold}"
    |> TestApp.Assert_NotContains "ifnot"
    |> TestApp.Assert_NotContains "if not condition then"
    |> ignore

[<Fact>]
let ``17. generatePreviewMutated removes not from negated ControlFlow condition`` () =
    // Arrange
    // "if not (x > 0) then 1 else 0"
    //    1234567890123456789
    // The F# parser includes the leading space in the range
    // Range covers " not (x > 0)" (columns 4-15, 1-based)
    let source = "if not (x > 0) then 1 else 0"
    let range = Range.mkRange "test.fs" (Position.mkPos 1 4) (Position.mkPos 1 15)
    let redBold = "<span class=\"mutation-highlight\">"
    let reset = "</span>"
    // Act
    generatePreviewMutated source range "if not condition then" "if condition then"
    // Assert
    // Should contain " x > 0" highlighted in red span (the condition where not was removed)
    |> TestApp.Assert_Contains $"{redBold}x > 0{reset}"
    |> TestApp.Assert_NotContains "if condition then"
    |> ignore

[<Fact>]
let ``18. ControlFlow mutation range includes leading space`` () =
    // Arrange
    // Test with actual parsed source to get the real range
    let source = """
module TestModule
let check x =
    if x > 0 then
        1
    else
        0
"""
    let parsed = TestApp.parseSource source
    let candidates =
        Sabota.Discovery.Visitor.findMutationCandidatesWithSource [] Map.empty Stub.AllMutationCategories "test.fs" source parsed
        |> List.map (enrich Map.empty)

    // Act
    let conditionToNot = candidates |> List.filter (fun c -> c.Kind = BuiltIn BuiltInMutation.ConditionToNotCondition)
    Assert.Single conditionToNot |> ignore

    let candidate = conditionToNot[0]
    let range = candidate.Range
    
    // Assert
    // The line is "    if x > 0 then" (line 4, 1-based)
    Assert.Equal(4, range.StartLine)
    
    // Extract the line text
    let line = getLine source range.StartLine
    Assert.Equal("    if x > 0 then", line)
    
    // The F# parser includes the leading space in the condition's range
    let startCol0 = range.StartColumn - 1  // convert to 0-based
    let endCol = range.EndColumn            // already exclusive   
    let rangeText = line.Substring(startCol0, endCol - startCol0)
    // The range includes the leading space: " x > 0"
    Assert.Equal(" x > 0", rangeText)
    
    // The enriched candidate should have the placeholder strings
    Assert.Equal("if condition then", candidate.Original)
    Assert.Equal("if not condition then", candidate.Replacement)
    
    // The preview should preserve the space and show "if not (x > 0)" with only "not" highlighted
    let redBold = "<span class=\"mutation-highlight\">"
    let reset = "</span>"
    generatePreviewMutated source range candidate.Original candidate.Replacement
    |> TestApp.Assert_NotContains "ifnot"
    |> TestApp.Assert_Contains $"{redBold}not{reset}"
    |> ignore

[<Fact>]
let ``19. when a mutation times out, the report shows its status and treats it like a survivor for scoring`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let createResult mutationId status =
        let range = Range.mkRange Stub.TestFsName (Position.mkPos 1 1) (Position.mkPos 1 2)
        {
            MutationId = mutationId
            MutationType = BuiltIn TrueToFalse
            File = Stub.TestFsName
            Range = range
            Original = "true"
            Mutated = "false"
            Outcome = { Status = status; Interpretation = "" }
            PreviewOriginal = ""
            PreviewMutated = ""
            Link = ""
        }
    let results = [ createResult 1 TimedOut; createResult 2 Killed ]

    // Act
    let reportPath =
        generateHtmlReportToDirectory
            ioMock.InMemoryFileSystem.IO
            Stub.TestWorkFolder
            results
            TimeSpan.Zero

    // Assert
    ioMock.InMemoryFileSystem.IO.File.ReadAllText reportPath
    |> TestApp.Assert_Contains "Timed Out"
    |> TestApp.Assert_Contains "data-status=\"timed-out\""
    |> TestApp.Assert_Contains "class=\"summary-card timed-out\""
    |> TestApp.Assert_Contains "50.00"
    |> ignore

[<Fact>]
let ``20. when a union case mutation is previewed, surrounding parentheses and payload remain visible`` () =
    // Arrange
    let ioMock =
        IoMock.Create()
        |> IoMock.InitializeSource Stub.TestProjectName
            [| Stub.TestFsName; Stub.CustomExternalPayloadUnionDeclarationFileName |]
    let sourceFile = ioMock.File[0]
    let declarationFile = ioMock.File[1]
    ioMock.InMemoryFileSystem.AddFile sourceFile Stub.CustomExternalPayloadUnionSource
    ioMock.InMemoryFileSystem.AddFile declarationFile Stub.CustomExternalPayloadUnionDeclarationSource
    let discoveredUnionCases =
        [ sourceFile; declarationFile ]
        |> Sabota.Discovery.UnionDiscovery.discoverUnionCases ioMock.InMemoryFileSystem.IO
    let candidate =
        Sabota.Discovery.Visitor.findMutationCandidatesWithSource
            discoveredUnionCases
            Stub.CustomExternalPayloadUnionMutationDefinitions
            [ MutationCategory.Custom ]
            sourceFile
            Stub.CustomExternalPayloadUnionSource
            (TestApp.parseSource Stub.CustomExternalPayloadUnionSource)
        |> List.map (enrich Stub.CustomExternalPayloadUnionMutationDefinitions)
        |> TestApp.Assert_Candidates_Count 1
        |> List.head

    // Act
    generatePreviewMutated
        Stub.CustomExternalPayloadUnionSource
        candidate.Range
        candidate.Original
        candidate.Replacement
    // Assert
    |> TestApp.Assert_Contains "Ok (<span class=\"mutation-highlight\">RecoverPasswordVerificationResult</span> ev, session)"
    |> ignore

[<Fact>]
let ``21. equality mutation reports retain operator identity and operator-level previews`` () =
    let source = "module TestModule\nlet isEqual x y = x = y\nlet isNotEqual x y = x <> y\n"
    let candidates =
        TestApp.GenerateMutations source "test.fs"
            [ BuiltIn BuiltInMutation.EqualityToInequality
              BuiltIn BuiltInMutation.InequalityToEquality ]

    let expectedMutations =
        [ BuiltInMutation.EqualityToInequality, "=", "<>"
          BuiltInMutation.InequalityToEquality, "<>", "=" ]

    for mutation, originalOperator, replacementOperator in expectedMutations do
        let candidate =
            candidates
            |> List.find (fun candidate -> candidate.Kind = BuiltIn mutation)
            |> TestApp.Assert_MutationCandidate_Expression_Equal source originalOperator
        let highlightStart = "<span class=\"mutation-highlight\">"
        let highlightEnd = "</span>"

        createMutationResult candidate source
            { Status = Survived
              Interpretation = candidate.SurvivorInterpretation }
        // Assert
        |> TestApp.Assert_MutationResult_MutationId_Equal candidate.Id
        |> TestApp.Assert_MutationResult_Type_Equal mutation
        |> TestApp.Assert_MutationResult_Range_Equal candidate.Range
        |> TestApp.Assert_MutationResult_OriginalAndMutated_Equal originalOperator replacementOperator
        |> TestApp.Assert_MutationResult_PreviewOriginal_Contains $"x {originalOperator} y"
        |> TestApp.Assert_MutationResult_PreviewMutated_Contains $"{highlightStart}{replacementOperator}{highlightEnd}"
        |> TestApp.Assert_MutationResult_Previews_NotContain "SABOTA_"
        |> ignore

[<Fact>]
let ``22. Option mutation reports retain candidate identity and whole expression previews`` () =
    let source = "let nested value = Some (Some value)"
    let candidate =
        TestApp.GenerateMutations source "test.fs" [ BuiltIn BuiltInMutation.SomeToNone ]
        |> List.maxBy (fun candidate -> candidate.Range.EndColumn - candidate.Range.StartColumn)
        |> TestApp.Assert_MutationCandidate_Expression_Equal source "Some (Some value)"
    createMutationResult candidate source
        { Status = Survived
          Interpretation = candidate.SurvivorInterpretation }
    // Assert
    |> TestApp.Assert_MutationResult_MutationId_Equal candidate.Id
    |> TestApp.Assert_MutationResult_Range_Equal candidate.Range
    |> TestApp.Assert_MutationResult_OriginalAndMutated_Equal "Some" "None"
    |> TestApp.Assert_MutationResult_PreviewOriginal_Contains "let nested value = Some (Some value)"
    |> TestApp.Assert_MutationResult_PreviewMutated_Contains "<span class=\"mutation-highlight\">None</span>"
    |> TestApp.Assert_MutationResult_PreviewMutated_NotContain "Some (Some value)"
    |> TestApp.Assert_MutationResult_Previews_NotContain "SABOTA_"
    |> ignore

[<Fact>]
let ``23. ReturnListValue reports retain candidate identity and original list previews`` () =
    let source = "let returnValues value = [value]"
    let candidate =
        TestApp.GenerateMutation source "test.fs" (BuiltIn BuiltInMutation.ReturnListValueToEmpty)
        |> TestApp.Assert_MutationCandidate_Expression_Equal source "[value]"
    createMutationResult candidate source
        { Status = Survived
          Interpretation = candidate.SurvivorInterpretation }
    // Assert
    |> TestApp.Assert_MutationResult_MutationId_Equal candidate.Id
    |> TestApp.Assert_MutationResult_Range_Equal candidate.Range
    |> TestApp.Assert_MutationResult_OriginalAndMutated_Equal "[...]" "[]"
    |> TestApp.Assert_MutationResult_PreviewOriginal_Contains "let returnValues value = [value]"
    |> TestApp.Assert_MutationResult_PreviewMutated_Contains "<span class=\"mutation-highlight\">[]</span>"
    |> TestApp.Assert_MutationResult_Previews_NotContain "SABOTA_"
    |> ignore

[<Fact>]
let ``24. ControlFlow reports retain candidate identity and condition previews`` () =
    let source =
        "let condition value = if value then 1 else 0\n"
        + "let negated value = if not value then 1 else 0"
    let candidates =
        TestApp.GenerateMutations source "test.fs"
            [ BuiltIn BuiltInMutation.ConditionToNotCondition
              BuiltIn BuiltInMutation.NotConditionToCondition ]

    let assertReport mutationKind original replacement sourceLine mutationPreview =
        let candidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn mutationKind)
        createMutationResult candidate source
            { Status = Survived
              Interpretation = candidate.SurvivorInterpretation }
        // Assert
        |> TestApp.Assert_MutationResult_MutationId_Equal candidate.Id
        |> TestApp.Assert_MutationResult_Type_Equal mutationKind
        |> TestApp.Assert_MutationResult_Range_Equal candidate.Range
        |> TestApp.Assert_MutationResult_OriginalAndMutated_Equal original replacement
        |> TestApp.Assert_MutationResult_PreviewOriginal_Contains sourceLine
        |> TestApp.Assert_MutationResult_PreviewMutated_Contains mutationPreview
        |> TestApp.Assert_MutationResult_Previews_NotContain "SABOTA_"
        |> ignore

    assertReport
        BuiltInMutation.ConditionToNotCondition
        "if condition then"
        "if not condition then"
        "let condition value = if value then 1 else 0"
        "<span class=\"mutation-highlight\">not</span> (value)"

    assertReport
        BuiltInMutation.NotConditionToCondition
        "if not condition then"
        "if condition then"
        "let negated value = if not value then 1 else 0"
        "<span class=\"mutation-highlight\">value</span>"

[<Fact>]
let ``25. html report groups results by original file and source location`` () =
    // Arrange
    let ioMock = IoMock.Create()

    let createResult mutationId file line =
        { MutationId = mutationId
          MutationType = BuiltIn TrueToFalse
          File = file
          Range = Range.mkRange file (Position.mkPos line 1) (Position.mkPos line 5)
          Original = "true"
          Mutated = "false"
          Outcome = { Status = Killed; Interpretation = "" }
          PreviewOriginal = $"original-preview-{mutationId}"
          PreviewMutated = $"mutated-preview-{mutationId}"
          Link = "" }

    let results =
        [ createResult 1 "z.fs" 8
          createResult 2 "a.fs" 10
          createResult 3 "a.fs" 2
          createResult 4 "z.fs" 1 ]
    let orderedRows = [ "a.fs", 2; "a.fs", 10; "z.fs", 1; "z.fs", 8 ]

    // Act
    generateHtmlReportToDirectory
        ioMock.InMemoryFileSystem.IO
        Stub.TestWorkFolder
        results
        TimeSpan.Zero
    |> ioMock.InMemoryFileSystem.IO.File.ReadAllText
    // Assert
    |> TestApp.Assert_ReportRows_Ordered orderedRows
    |> TestApp.Assert_Contains "original-preview-3"
    |> TestApp.Assert_Contains "mutated-preview-3"
    |> ignore

[<Fact>]
let ``26. custom build failures render original previews and compiler diagnostics`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let file = "Use.fs"
    let source = "let selected = Alpha"
    let startColumn = source.IndexOf("Alpha", StringComparison.Ordinal)
    let candidate: Mutation =
        { Id = 7
          Kind = MutationKind.Custom "AlphaToMissing"
          File = file
          Range = Range.mkRange file (Position.mkPos 1 startColumn) (Position.mkPos 1 (startColumn + "Alpha".Length))
          MutationSiteRange = None
          CustomMatchClauseContext = None
          CustomUnionTypeName = Some "Product.Choice"
          Original = "Alpha"
          Replacement = "Missing"
          SurvivorInterpretation = "The tests did not detect the custom mutation." }
    let result =
        createMutationResult candidate source
            { Status = MutationStatus.BuildFailed
              Interpretation = "Custom mutation failed to compile: Use.fs(1,20): error FS0039: Missing is not defined." }

    // Act
    generateHtmlReportToDirectory
        ioMock.InMemoryFileSystem.IO
        Stub.TestWorkFolder
        [ result ]
        TimeSpan.Zero
    |> ioMock.InMemoryFileSystem.IO.File.ReadAllText
    // Assert
    |> TestApp.Assert_Contains "build-failed"
    |> TestApp.Assert_Contains "Custom: AlphaToMissing"
    |> TestApp.Assert_Contains "FS0039"
    |> TestApp.Assert_Contains "let selected = Alpha"
    |> TestApp.Assert_Contains "<span class=\"mutation-highlight\">Missing</span>"
    |> ignore
    result
    |> TestApp.Assert_MutationResult_MutationId_Equal 7
    |> TestApp.Assert_MutationResult_File_Equal file
    |> TestApp.Assert_MutationResult_OriginalAndMutated_Equal "Alpha" "Missing"
    |> ignore
