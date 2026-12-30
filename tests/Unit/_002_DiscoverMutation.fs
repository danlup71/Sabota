module Tests._002_DiscoverMutation

open Sabota.Types.MutationTypes
open Xunit
open Sabota.Types.MutationCandidates
open TestApp

let private io = IoMock.Create().InMemoryFileSystem.IO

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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Mock.findArithmeticMutationCandidates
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
    |> Mock.findArithmeticMutationCandidates
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.MinusToPlus

[<Fact>]
let ``25. discover DivideToTimes mutation for / operator`` () =
    // Arrange
    """
    module TestModule
    let divide x y = x / y
    """
    // Act
    |> Mock.findArithmeticMutationCandidates
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.DivideToTimes

[<Fact>]
let ``26. discover all 4 arithmetic mutation candidates and retain nested expression spans`` () =
    // Arrange
    let source = """
    module TestModule
    let calc a b c d e = a + b * c - d / e
    """
    // Act
    source
    |> Mock.findArithmeticMutationCandidates
    // Assert
    |> TestApp.Assert_Candidates_Count 4
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.PlusToMinus
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.MinusToPlus
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.TimesToDivide
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.DivideToTimes
    |> TestApp.Assert_ArithmeticCandidateSpans Mock.SourceSlice source
        [ BuiltInMutation.PlusToMinus, "+", "a + b * c"
          BuiltInMutation.TimesToDivide, "*", "b * c" ]

// --- Conditional mutation tests ---

[<Fact>]
let ``27. discover AndToOr mutation for && operator`` () =
    // Arrange
    """
    module TestModule
    let check x y = x && y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.AndToOr

[<Fact>]
let ``28. discover OrToAnd mutation for || operator`` () =
    // Arrange
    """
    module TestModule
    let check x y = x || y
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.OrToAnd

[<Fact>]
let ``29. discover both AndToOr and OrToAnd in one function`` () =
    // Arrange
    """
    module TestModule
    let check x y z = (x && y) || z
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.AndToOr
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.OrToAnd

// --- Option mutation tests ---

[<Fact>]
let ``30. discover SomeToNone mutation for Some constructor`` () =
    // Arrange
    """
    module TestModule
    let getValue x = Some x
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.SomeToNone

[<Fact>]
let ``31. discover SomeToNone mutation in Option return`` () =
    // Arrange
    """
    module TestModule
    let tryParse x =
        if x > 0 then Some x else None
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.SomeToNone

[<Fact>]
let ``32. discover SomeToNone in nested Option expression`` () =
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Contains BuiltInMutation.SomeToNone

[<Fact>]
let ``33. discover all Option mutation candidates in simple qualified and nested Some applications`` () =
    // Arrange
    """
    let simple value = Some value
    let nested value = Some (Some value)
    let qualified value = Option.Some value
    """
    |> TestApp.parseSource
    // Act
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty [ MutationCategory.Option ] "test.fs"
    // Assert
    |> TestApp.Assert_Candidates_Count 4

[<Fact>]
let ``34. SomeToNone candidates retain complete simple qualified and nested Some applications`` () =
    // Arrange
    let source =
        "let simple value = Some value\n"
        + "let nested value = Some (Some value)\n"
        + "let qualified value = Option.Some value"
    // Act
    let someExpressions =
        source
        |> TestApp.parseSource
        |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty [ MutationCategory.Option ] "test.fs"
        |> List.filter (fun candidate -> candidate.Kind = BuiltIn BuiltInMutation.SomeToNone)
        |> List.map (fun candidate -> Mock.SourceSlice source candidate.Range)

    // Assert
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.SomeToNone

// --- Qualified operator tests ---

[<Fact>]
let ``38. exclude qualified LanguagePrimitives.op_Addition when its arithmetic symbol is unresolved`` () =
     // Arrange Act
    let candidates = Mock.findArithmeticMutationCandidates "let add x y = LanguagePrimitives.op_Addition(x, y)"

    // Assert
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Contains BuiltInMutation.ReturnListValueToEmpty

[<Fact>]
let ``45. ReturnListValue candidates retain complete list expressions including nested comprehensions`` () =
    // Arrange
    let source =
        "let items = [1; 2; 3]\n"
        + "let nested items = [ for item in [ for nestedItem in items do yield nestedItem ] do yield item ]"

    // Act
    source
    |> TestApp.parseSource
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty [ MutationCategory.ReturnListValue ] "test.fs"
    // Assert
    |> TestApp.Assert_Candidates_Count 3
    |> TestApp.Assert_MutationKind_Count BuiltInMutation.ReturnListValueToEmpty 3
    |> TestApp.Assert_CandidateExpressions Mock.SourceSlice source
        [ "[1; 2; 3]"
          "[ for item in [ for nestedItem in items do yield nestedItem ] do yield item ]"
          "[ for nestedItem in items do yield nestedItem ]" ]

[<Fact>]
let ``46. ReturnListValue discovery does not treat an indexed access as a list value`` () =
    // Arrange
    let source =
        "let returnCollection = [\"first\"; \"second\"]\n"
        + "let part = returnCollection[0]\n"
        + "let passed = id [\"argument\"]"

    // Act
    source
    |> TestApp.parseSource
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty [ MutationCategory.ReturnListValue ] "test.fs"
    // Assert
    |> TestApp.Assert_Candidates_Count 2
    |> TestApp.Assert_MutationKind_Count BuiltInMutation.ReturnListValueToEmpty 2
    |> TestApp.Assert_CandidateExpressions Mock.SourceSlice source
        [ "[\"first\"; \"second\"]"; "[\"argument\"]" ]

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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories customFile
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_CandidateIds_AreUniqueAndSequential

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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Count BuiltInMutation.ConditionToNotCondition 2

[<Fact>]
let ``54. ControlFlow candidates retain nested if condition source spans`` () =
    // Arrange
    let source =
        "let check outer inner =\n"
        + "    if (if outer then inner else false) then 1 else 0"

    // Act
    source
    |> TestApp.parseSource
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty [ MutationCategory.ControlFlow ] "test.fs"
    // Assert
    |> TestApp.Assert_Candidates_Count 2
    |> TestApp.Assert_MutationKind_Count BuiltInMutation.ConditionToNotCondition 2
    |> TestApp.Assert_NestedCandidateExpressions Mock.SourceSlice source "if outer then inner else false" "outer"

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
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty Stub.AllMutationCategories "test.fs"
    // Assert
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.ConditionToNotCondition
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.NotConditionToCondition

[<Fact>]
let ``56. only candidates in allowed built-in categories are discovered`` () =
    // Arrange
    """
    module TestModule
    let isEqual x y = x = y
    let flag = true
    """
    |> TestApp.parseSource

    // Act
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty [ MutationCategory.Equality ] "test.fs"

    // Assert
    |> TestApp.Assert_Candidates_Count 1
    |> TestApp.Assert_MutationKind_Has BuiltInMutation.EqualityToInequality

[<Fact>]
let ``57. equality discovery keeps the operator report span and comparison mutation-site span`` () =
    // Arrange
    let source = """
    module TestModule
    let isEqual x y = (x = y)
    """

    // Act
    // Assert: the helper discovers the candidate and validates its spans.
    TestApp.Assert_EqualitySpans Mock.SourceSlice source BuiltInMutation.EqualityToInequality "=" |> ignore

[<Fact>]
let ``58. inequality discovery keeps the operator report span and multiline comparison span`` () =
    // Arrange
    let source = """
    module TestModule
    let isNotEqual x y =
        (x
         <>
         y)
    """

    // Act
    TestApp.Assert_EqualitySpans Mock.SourceSlice source BuiltInMutation.InequalityToEquality "<>"
    // Assert
    |> TestApp.Assert_String_Contains "\n"

[<Fact>]
let ``59. RelationalBoundary candidates keep operator report spans and comparison mutation-site spans`` () =
    // Arrange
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

    // Act
    source
    |> TestApp.parseSource
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty [ MutationCategory.RelationalBoundary ] "test.fs"
    // Assert
    |> TestApp.Assert_Candidates_Count 4
    |> TestApp.Assert_RelationalCandidateSpans Mock.SourceSlice source
        [ BuiltInMutation.GreaterToGreaterOrEqual, ">"
          BuiltInMutation.GreaterOrEqualToGreater, ">="
          BuiltInMutation.LessToLessOrEqual, "<"
          BuiltInMutation.LessOrEqualToLess, "<=" ]

[<Fact>]
let ``60. RelationalReversal alternatives keep shared operator and comparison spans`` () =
    // Arrange
    let source =
        "let greater left right = left > right\n"
        + "let less left right = left < right\n"

    // Act
    source
    |> TestApp.parseSource
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty [ MutationCategory.RelationalReversal ] "test.fs"
    // Assert
    |> TestApp.Assert_Candidates_Count 4
    |> TestApp.Assert_RelationalCandidateSpans Mock.SourceSlice source
        [ BuiltInMutation.GreaterToLess, ">"
          BuiltInMutation.GreaterToLessOrEqual, ">"
          BuiltInMutation.LessToGreater, "<"
          BuiltInMutation.LessToGreaterOrEqual, "<" ]

[<Fact>]
let ``61. Conditional candidates retain operator and full expression spans including nested and qualified calls`` () =
    // Arrange
    let source =
        "let nested left middle right = left && (middle || right)\n"
        + "let qualified left right = LanguagePrimitives.op_BooleanAnd(left, right)\n"

    // Act
    source
    |> TestApp.parseSource
    |> Sabota.Discovery.Visitor.findMutationCandidates io Map.empty [ MutationCategory.Conditional ] "test.fs"
    // Assert
    |> TestApp.Assert_Candidates_Count 3
    |> TestApp.Assert_ConditionalCandidateSpans Mock.SourceSlice source
        [ BuiltInMutation.AndToOr, "&&", "left && (middle || right)"
          BuiltInMutation.OrToAnd, "||", "middle || right"
          BuiltInMutation.AndToOr, "LanguagePrimitives.op_BooleanAnd", "LanguagePrimitives.op_BooleanAnd(left, right)" ]
