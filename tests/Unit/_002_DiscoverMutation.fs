module Tests._002_DiscoverMutation

open Sabota.MutationTypes
open Xunit
open Sabota.MutationCandidates
open TestApp
open FSharp.Compiler.Text

let private findArithmeticMutationCandidates (source: string) =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let file = TestApp.CreateFileWithContent(baseDir, Stub.TestFsName, source)

    try
        Sabota.Discovery.discoverMutationsForFile Map.empty file [ MutationCategory.Arithmetic ]
    finally
        TestApp.CleanSimulatedEnvironment baseDir

let private sourceSlice (source: string) (sourceRange: range) =
    let lines = source.Split('\n')
    let offset line column =
        let precedingLinesLength =
            lines
            |> Array.take (line - 1)
            |> Array.sumBy (fun text -> text.Length + 1)
        precedingLinesLength + column

    let startOffset = offset sourceRange.StartLine sourceRange.StartColumn
    let endOffset = offset sourceRange.EndLine sourceRange.EndColumn
    source.Substring(startOffset, endOffset - startOffset)

let private assertEqualitySpans (source: string) (kind: BuiltInMutation) (operatorText: string) =
    let candidate =
        source
        |> TestApp.parseSource
        |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
        |> List.find (fun candidate -> candidate.Kind = BuiltIn kind)

    Assert.Equal(operatorText, sourceSlice source candidate.Range)

    match candidate.MutationSiteRange with
    | Some comparisonRange ->
        let comparisonSource = sourceSlice source comparisonRange
        Assert.True(comparisonSource.Length > operatorText.Length)
        Assert.Contains(operatorText, comparisonSource)
        Assert.Contains("x", comparisonSource)
        Assert.Contains("y", comparisonSource)
        comparisonSource
    | None ->
        Assert.Fail("Expected the equality candidate to retain its full comparison range.")
        ""


// --- SynExpr tests: boolean constants ---

[<Fact>]
let ``01. discover TrueToFalse mutation in expression`` () =
    // Arrange
    """
    module TestModule
    let flag = true
    """    
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.TrueToFalse

[<Fact>]
let ``02. discover FalseToTrue mutation in expression`` () =
    // Arrange
    """
    module TestModule
    let flag = false
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.FalseToTrue

[<Fact>]
let ``03. discover both TrueToFalse and FalseToTrue in if-then-else`` () =
    // Arrange
    """
    module TestModule
    let check x =
        if x = 1 then
            true
        else
            false
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.TrueToFalse
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.FalseToTrue

// --- SynExpr tests: comparison operators ---

[<Fact>]
let ``04. discover EqualityToInequality mutation for = operator`` () =
    // Arrange
    """
    module TestModule
    let isEqual x y = x = y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.EqualityToInequality

[<Fact>]
let ``05. discover InequalityToEquality mutation for <> operator`` () =
    // Arrange
    """
    module TestModule
    let isNotEqual x y = x <> y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.InequalityToEquality

[<Fact>]
let ``06. discover GreaterToGreaterOrEqual mutation for > operator`` () =
    // Arrange
    """
    module TestModule
    let isGreater x y = x > y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.GreaterToGreaterOrEqual

[<Fact>]
let ``07. discover GreaterOrEqualToGreater mutation for >= operator`` () =
    // Arrange
    """
    module TestModule
    let isGreaterOrEqual x y = x >= y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.GreaterOrEqualToGreater

[<Fact>]
let ``08. discover LessToLessOrEqual mutation for < operator`` () =
    // Arrange
    """
    module TestModule
    let isLess x y = x < y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.LessToLessOrEqual

[<Fact>]
let ``09. discover LessOrEqualToLess mutation for <= operator`` () =
    // Arrange
    """
    module TestModule
    let isLessOrEqual x y = x <= y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.LessOrEqualToLess

// --- RelationalReversal mutation tests ---

[<Fact>]
let ``10. discover GreaterToLess mutation for > operator`` () =
    // Arrange
    """
    module TestModule
    let isGreater x y = x > y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.GreaterToLess

[<Fact>]
let ``11. discover GreaterToLessOrEqual mutation for > operator`` () =
    // Arrange
    """
    module TestModule
    let isGreater x y = x > y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.GreaterToLessOrEqual

[<Fact>]
let ``12. discover LessToGreater mutation for < operator`` () =
    // Arrange
    """
    module TestModule
    let isLess x y = x < y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.LessToGreater

[<Fact>]
let ``13. discover LessToGreaterOrEqual mutation for < operator`` () =
    // Arrange
    """
    module TestModule
    let isLess x y = x < y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.LessToGreaterOrEqual

[<Fact>]
let ``14. discover all 3 mutation candidates for > operator`` () =
    // Arrange
    """
    module TestModule
    let isGreater x y = x > y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.GreaterToGreaterOrEqual
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.GreaterToLess
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.GreaterToLessOrEqual

[<Fact>]
let ``15. discover all 3 mutation candidates for < operator`` () =
    // Arrange
    """
    module TestModule
    let isLess x y = x < y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.LessToLessOrEqual
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.LessToGreater
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.LessToGreaterOrEqual

// --- SynExpr tests: multiple candidates in one expression ---

[<Fact>]
let ``16. discover multiple mutation candidates in a single function`` () =
    // Arrange
    """
    module TestModule
    let compare x y =
        if x = y then
            true
        elif x <> y then
            false
        else
            true
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.EqualityToInequality
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.InequalityToEquality
    |> TestApp.Assert_MutationKind_Count BuiltInMutation.TrueToFalse 2

// --- SynModuleDecl tests: module-level let bindings ---

[<Fact>]
let ``17. discover mutation in module-level let binding`` () =
    // Arrange
    """
    module TestModule
    let result = 1 = 2
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.EqualityToInequality

[<Fact>]
let ``18. discover mutation in module-level expression`` () =
    // Arrange
    """
    module TestModule
    let x = 1
    let y = 2
    printfn "%b" (x = y)
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.EqualityToInequality

// --- SynModuleDecl tests: nested modules ---

[<Fact>]
let ``19. discover mutation in nested module`` () =
    // Arrange
    """
    module TestModule
    module Nested =
        let flag = true
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.TrueToFalse

// --- SynMemberDefn tests: class members ---

[<Fact>]
let ``20. discover mutation in class member`` () =
    // Arrange
    """
    module TestModule
    type MyClass() =
        member this.Check(x, y) =
            if x = y then true else false
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.EqualityToInequality
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.TrueToFalse
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.FalseToTrue

[<Fact>]
let ``21. discover mutation in class let binding`` () =
    // Arrange
    """
    module TestModule
    type MyClass() =
        let internalFlag = false
        member this.GetFlag() = internalFlag
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.FalseToTrue

[<Fact>]
let ``22. discover mutation in auto-property with default value`` () =
    // Arrange
    """
    module TestModule
    type Config() =
        member val Enabled = true with get, set
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.TrueToFalse

// --- Arithmetic mutation tests ---

[<Fact>]
let ``23. discover PlusToMinus mutation for + operator`` () =
    // Arrange
    """
    module TestModule
    let add x y = x + y
    """
    // Act
    |> findArithmeticMutationCandidates
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.PlusToMinus

[<Fact>]
let ``24. discover MinusToPlus mutation for - operator`` () =
    // Arrange
    """
    module TestModule
    let subtract x y = x - y
    """
    // Act
    |> findArithmeticMutationCandidates
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.MinusToPlus

[<Fact>]
let ``25. discover TimesToDivide mutation for * operator`` () =
    // Arrange
    """
    module TestModule
    let multiply x y = x * y
    """
    // Act
    |> findArithmeticMutationCandidates
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.TimesToDivide

[<Fact>]
let ``26. discover DivideToTimes mutation for / operator`` () =
    // Arrange
    """
    module TestModule
    let divide x y = x / y
    """
    // Act
    |> findArithmeticMutationCandidates
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.DivideToTimes

[<Fact>]
let ``27. discover all 4 arithmetic mutation candidates in one function`` () =
    // Arrange
    """
    module TestModule
    let calc x y =
        let a = x + y
        let b = x - y
        let c = x * y
        let d = x / y
        a + b + c + d
    """
    // Act
    |> findArithmeticMutationCandidates
    // Assert
    |> TestApp.Assert_MutationKind_Contains BuiltInMutation.PlusToMinus
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.MinusToPlus
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.TimesToDivide
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.DivideToTimes

// --- Conditional mutation tests ---

[<Fact>]
let ``28. discover AndToOr mutation for && operator`` () =
    // Arrange
    """
    module TestModule
    let check x y = x && y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.AndToOr

[<Fact>]
let ``29. discover OrToAnd mutation for || operator`` () =
    // Arrange
    """
    module TestModule
    let check x y = x || y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.OrToAnd

[<Fact>]
let ``30. discover both AndToOr and OrToAnd in one function`` () =
    // Arrange
    """
    module TestModule
    let check x y z = (x && y) || z
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.AndToOr
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.OrToAnd

// --- Option mutation tests ---

[<Fact>]
let ``31. discover SomeToNone mutation for Some constructor`` () =
    // Arrange
    """
    module TestModule
    let getValue x = Some x
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.SomeToNone

[<Fact>]
let ``32. discover SomeToNone mutation in Option return`` () =
    // Arrange
    """
    module TestModule
    let tryParse x =
        if x > 0 then Some x else None
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.SomeToNone

[<Fact>]
let ``33. discover SomeToNone in nested Option expression`` () =
    // Arrange
    """
    module TestModule
    let mapOption f opt =
        match opt with
        | Some x -> Some (f x)
        | None -> None
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Contains BuiltInMutation.SomeToNone

[<Fact>]
let ``34. Option candidates retain complete simple qualified and nested Some applications`` () =
    let source =
        "let simple value = Some value\n"
        + "let nested value = Some (Some value)\n"
        + "let qualified value = Option.Some value"
    let candidates =
        source
        |> TestApp.parseSource
        |> Sabota.Visitor.findMutationCandidates Map.empty [ MutationCategory.Option ] "test.fs"
    Assert.Equal(4, candidates.Length)

    let someExpressions =
        candidates
        |> List.filter (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.SomeToNone)
        |> List.map (fun candidate -> sourceSlice source candidate.Range)

    Assert.Equal<string list>([ "Some value"; "Some (Some value)"; "Some value"; "Option.Some value" ], someExpressions)

[<Fact>]
let ``35. discover SomeToNone in record update expression`` () =
    // Arrange
    """
    module TestModule
    type User = { name: string; email: string option }
    let setEmail f email = { f with email = Some email }
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.SomeToNone

[<Fact>]
let ``36. discover SomeToNone in record update inside lambda pipeline`` () =
    // Arrange
    """
    module TestModule
    type Field = { name: string; value: string option }
    let setEmail f email =
        textField "email" "Email"
        |> fun f -> { f with enabled = false }
        |> fun f -> { f with value = Some email }
    and textField name label = { name = name; value = None; enabled = true }
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.SomeToNone

[<Fact>]
let ``37. discover SomeToNone with qualified Option.Some`` () =
    // Arrange
    """
    module TestModule
    type Field = { name: string; value: string option }
    let setEmail f email = { f with value = Option.Some email }
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.SomeToNone

// --- Qualified operator tests ---

[<Fact>]
let ``38. exclude qualified LanguagePrimitives.op_Addition when its arithmetic symbol is unresolved`` () =
    let candidates = findArithmeticMutationCandidates "let add x y = LanguagePrimitives.op_Addition(x, y)"

    Assert.DoesNotContain(candidates, fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.PlusToMinus)

[<Fact>]
let ``39. discover AndToOr with qualified LanguagePrimitives.op_BooleanAnd`` () =
    // Arrange
    """
    module TestModule
    let check x y = LanguagePrimitives.op_BooleanAnd(x, y)
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.AndToOr

[<Fact>]
let ``40. discover GreaterToLess with qualified LanguagePrimitives.op_GreaterThan`` () =
    // Arrange
    """
    module TestModule
    let check x y = LanguagePrimitives.op_GreaterThan(x, y)
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.GreaterToLess

[<Fact>]
let ``41. discover TrueToFalse with qualified bool true`` () =
    // Arrange
    """
    module TestModule
    let flag = bool true
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.TrueToFalse

// --- ReturnValue mutation tests ---

[<Fact>]
let ``42. discover ListReturnValueToEmpty for list expression`` () =
    // Arrange
    """
    module TestModule
    let items = [1; 2; 3]
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.ReturnListValueToEmpty

[<Fact>]
let ``43. discover ListReturnValueToEmpty in function return`` () =
    // Arrange
    """
    module TestModule
    let getItems x =
        if x > 0 then [1; 2; 3] else []
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.ReturnListValueToEmpty

[<Fact>]
let ``44. discover ListReturnValueToEmpty in nested expression`` () =
    // Arrange
    """
    module TestModule
    let process items =
        let filtered = [for i in items do if i > 0 then yield i]
        filtered @ [0]
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Contains BuiltInMutation.ReturnListValueToEmpty

[<Fact>]
let ``45. ReturnListValue candidates retain complete list expressions including nested comprehensions`` () =
    let source =
        "let items = [1; 2; 3]\n"
        + "let nested items = [ for item in [ for nestedItem in items do yield nestedItem ] do yield item ]"
    let candidates =
        source
        |> TestApp.parseSource
        |> Sabota.Visitor.findMutationCandidates Map.empty [ MutationCategory.ReturnListValue ] "test.fs"

    Assert.Equal(3, candidates.Length)

    let expressions = candidates |> List.map (fun candidate -> sourceSlice source candidate.Range)
    Assert.Equal("[1; 2; 3]", List.head expressions)
    Assert.All(candidates, fun candidate -> Assert.Equal(BuiltIn BuiltInMutation.ReturnListValueToEmpty, candidate.Kind))

    let outerExpression = expressions[1]
    let innerExpression = expressions[2]
    Assert.StartsWith("[", outerExpression.Trim())
    Assert.EndsWith("]", outerExpression.Trim())
    Assert.Contains(innerExpression, outerExpression)
    Assert.StartsWith("[", innerExpression.Trim())
    Assert.EndsWith("]", innerExpression.Trim())

[<Fact>]
let ``46. ReturnListValue discovery does not treat an indexed access as a list value`` () =
    let source =
        "let returnCollection = [\"first\"; \"second\"]\n"
        + "let part = returnCollection[0]\n"
        + "let passed = id [\"argument\"]"
    let candidates =
        source
        |> TestApp.parseSource
        |> Sabota.Visitor.findMutationCandidates Map.empty [ MutationCategory.ReturnListValue ] "test.fs"

    let expressions = candidates |> List.map (fun candidate -> sourceSlice source candidate.Range)
    Assert.Equal<string list>([ "[\"first\"; \"second\"]"; "[\"argument\"]" ], expressions)

// --- Edge cases ---

[<Fact>]
let ``47. return empty list when no mutation candidates exist`` () =
    // Arrange
    """
    module TestModule
    let x = 42
    let y = "hello"
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_NoCandidates

[<Fact>]
let ``48. candidate file path matches the input file`` () =
    // Arrange
    let customFile = "customPath.fs"
    """
    module TestModule
    let flag = true
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories customFile
    // Assert
    |> TestApp.Assert_AllCandidatesFile customFile

[<Fact>]
let ``49. candidate IDs are unique and sequential`` () =
    // Arrange
    """
    module TestModule
    let a = true
    let b = false
    let c = 1 = 2
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> fun candidates ->
        let ids = candidates |> List.map (fun c -> c.Id)
        let sortedIds = ids |> List.sort
        (sortedIds = ids) |> Assert.True
        ((ids |> List.distinct |> List.length) = ids.Length) |> Assert.True

// --- ControlFlow mutation tests ---

[<Fact>]
let ``50. discover ConditionToNotCondition in simple if-then`` () =
    // Arrange
    """
    module TestModule
    let check x =
        if x > 0 then
            1
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.ConditionToNotCondition

[<Fact>]
let ``51. discover ConditionToNotCondition in if-then-else`` () =
    // Arrange
    """
    module TestModule
    let check x =
        if x > 0 then
            1
        else
            0
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.ConditionToNotCondition

[<Fact>]
let ``52. discover NotConditionToCondition in negated if`` () =
    // Arrange
    """
    module TestModule
    let check x =
        if not (x > 0) then
            1
        else
            0
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.NotConditionToCondition

[<Fact>]
let ``53. discover ConditionToNotCondition in nested if`` () =
    // Arrange
    """
    module TestModule
    let check x y =
        if x > 0 then
            if y > 0 then
                1
            else
                0
        else
            -1
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Count BuiltInMutation.ConditionToNotCondition 2

[<Fact>]
let ``54. ControlFlow candidates retain nested if condition source spans`` () =
    let source =
        "let check outer inner =\n"
        + "    if (if outer then inner else false) then 1 else 0"
    let candidates =
        TestApp.parseSource source
        |> Sabota.Visitor.findMutationCandidates Map.empty [ MutationCategory.ControlFlow ] "test.fs"

    Assert.Equal(2, candidates.Length)
    Assert.All(candidates, fun candidate ->
        Assert.Equal(BuiltIn BuiltInMutation.ConditionToNotCondition, candidate.Kind))

    let outerCandidate = candidates |> List.maxBy (fun candidate -> candidate.Range.EndColumn - candidate.Range.StartColumn)
    let innerCandidate = candidates |> List.minBy (fun candidate -> candidate.Range.EndColumn - candidate.Range.StartColumn)
    let outerCondition = sourceSlice source outerCandidate.Range
    let innerCondition = sourceSlice source innerCandidate.Range

    Assert.Contains("if outer then inner else false", outerCondition)
    Assert.Contains(innerCondition, outerCondition)
    Assert.Equal("outer", innerCondition.Trim())
    Assert.True(outerCandidate.Range.StartColumn <= innerCandidate.Range.StartColumn)
    Assert.True(outerCandidate.Range.EndColumn >= innerCandidate.Range.EndColumn)

[<Fact>]
let ``55. discover both ConditionToNotCondition and NotConditionToCondition`` () =
    // Arrange
    """
    module TestModule
    let check x y =
        if x > 0 then
            if not (y > 0) then
                1
            else
                0
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Visitor.findMutationCandidates Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.ConditionToNotCondition
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.NotConditionToCondition

[<Fact>]
let ``56. only candidates in allowed built-in categories are discovered`` () =
    // Arrange
    let source = """
    module TestModule
    let isEqual x y = x = y
    let flag = true
    """
    let parsedInput = TestApp.parseSource source

    // Act
    let candidates = Sabota.Visitor.findMutationCandidates Map.empty [ MutationCategory.Equality ] "test.fs" parsedInput

    // Assert
    candidates
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.EqualityToInequality

[<Fact>]
let ``57. equality discovery keeps the operator report span and comparison mutation-site span`` () =
    let source = """
    module TestModule
    let isEqual x y = (x = y)
    """

    assertEqualitySpans source BuiltInMutation.EqualityToInequality "=" |> ignore

[<Fact>]
let ``58. inequality discovery keeps the operator report span and multiline comparison span`` () =
    let source = """
    module TestModule
    let isNotEqual x y =
        (x
         <>
         y)
    """

    let comparisonSource = assertEqualitySpans source BuiltInMutation.InequalityToEquality "<>"
    Assert.Contains("\n", comparisonSource)

[<Fact>]
let ``59. RelationalBoundary candidates keep operator report spans and comparison mutation-site spans`` () =
    let source = """
    module TestModule
    let greater left right = (left > right)
    let greaterOrEqual left right =
        (left
         >=
         right)
    let less left right = (left < right)
    let lessOrEqual left right = (left <= right)
    """

    let candidates =
        source
        |> TestApp.parseSource
        |> Sabota.Visitor.findMutationCandidates Map.empty [ MutationCategory.RelationalBoundary ] "test.fs"

    Assert.Equal(4, candidates.Length)

    let expectedOperators =
        [ BuiltInMutation.GreaterToGreaterOrEqual, ">"
          BuiltInMutation.GreaterOrEqualToGreater, ">="
          BuiltInMutation.LessToLessOrEqual, "<"
          BuiltInMutation.LessOrEqualToLess, "<=" ]

    for kind, operatorText in expectedOperators do
        let candidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn kind)
        Assert.Equal(operatorText, sourceSlice source candidate.Range)

        match candidate.MutationSiteRange with
        | Some comparisonRange ->
            let comparisonSource = sourceSlice source comparisonRange
            Assert.True(comparisonSource.Length > operatorText.Length)
            Assert.Contains(operatorText, comparisonSource)
            Assert.Contains("left", comparisonSource)
            Assert.Contains("right", comparisonSource)
        | None -> Assert.Fail($"Expected {kind} to retain its full comparison mutation-site span.")

[<Fact>]
let ``60. RelationalReversal alternatives keep shared operator and comparison spans`` () =
    let source =
        "let greater left right = left > right\n"
        + "let less left right = left < right\n"

    let candidates =
        source
        |> TestApp.parseSource
        |> Sabota.Visitor.findMutationCandidates Map.empty [ MutationCategory.RelationalReversal ] "test.fs"

    Assert.Equal(4, candidates.Length)

    let expectedOperators =
        [ BuiltInMutation.GreaterToLess, ">"
          BuiltInMutation.GreaterToLessOrEqual, ">"
          BuiltInMutation.LessToGreater, "<"
          BuiltInMutation.LessToGreaterOrEqual, "<" ]

    for kind, operatorText in expectedOperators do
        let candidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn kind)
        Assert.Equal(operatorText, sourceSlice source candidate.Range)

        match candidate.MutationSiteRange with
        | Some comparisonRange ->
            let comparisonSource = sourceSlice source comparisonRange
            Assert.True(comparisonSource.Length > operatorText.Length)
            Assert.Contains(operatorText, comparisonSource)
            Assert.Contains("left", comparisonSource)
            Assert.Contains("right", comparisonSource)
        | None -> Assert.Fail($"Expected {kind} to retain its full comparison mutation-site span.")

[<Fact>]
let ``61. Arithmetic candidates keep operator and full expression spans for nested operators`` () =
    let source =
        "let nested left middle right = left + middle * right"

    let candidates =
        source
        |> findArithmeticMutationCandidates

    Assert.Equal(2, candidates.Length)

    let plusCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.PlusToMinus)
    let timesCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.TimesToDivide)

    Assert.Equal("+", sourceSlice source plusCandidate.Range)
    Assert.Equal("*", sourceSlice source timesCandidate.Range)

    let mutationSiteSource candidate =
        match candidate.MutationSiteRange with
        | Some expressionRange -> sourceSlice source expressionRange
        | None ->
            Assert.Fail($"Expected {candidate.Kind} candidate {candidate.Id} at {candidate.Range} to retain a full expression mutation-site span.")
            ""

    Assert.Contains("left + middle * right", mutationSiteSource plusCandidate)
    Assert.Contains("middle * right", mutationSiteSource timesCandidate)

[<Fact>]
let ``62. Conditional candidates retain operator and full expression spans including nested and qualified calls`` () =
    let source =
        "let nested left middle right = left && (middle || right)\n"
        + "let qualified left right = LanguagePrimitives.op_BooleanAnd(left, right)\n"

    let candidates =
        source
        |> TestApp.parseSource
        |> Sabota.Visitor.findMutationCandidates Map.empty [ MutationCategory.Conditional ] "test.fs"

    Assert.Equal(3, candidates.Length)

    let andCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.AndToOr)
    let orCandidate = candidates |> List.find (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.OrToAnd)
    let qualifiedCandidate = candidates |> List.find (fun candidate ->
        candidate.Kind = BuiltIn BuiltInMutation.AndToOr
        && candidate.Range.StartLine = 2)

    Assert.Equal("&&", sourceSlice source andCandidate.Range)
    Assert.Equal("||", sourceSlice source orCandidate.Range)
    Assert.Equal("LanguagePrimitives.op_BooleanAnd", sourceSlice source qualifiedCandidate.Range)

    let mutationSiteSource candidate =
        match candidate.MutationSiteRange with
        | Some expressionRange -> sourceSlice source expressionRange
        | None ->
            Assert.Fail($"Expected {candidate.Kind} candidate {candidate.Id} at {candidate.Range} to retain a full expression mutation-site span.")
            ""

    Assert.Contains("left && (middle || right)", mutationSiteSource andCandidate)
    Assert.Contains("middle || right", mutationSiteSource orCandidate)
    Assert.Contains("LanguagePrimitives.op_BooleanAnd(left, right)", mutationSiteSource qualifiedCandidate)
