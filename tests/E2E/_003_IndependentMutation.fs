module Tests.E2E._003_IndependentMutation

open Sabota.MutationTypes
open Sabota.Mutator
open Sabota.WorkspaceTypes
open Mock
open Xunit

[<Fact>]
let ``01. equality candidates guard whole comparisons and preserve original behavior for other selectors`` () =
    // Arrange
    let batchFile = createMutationBatchFile Stub.TestFsName Stub.EqualitySelectorsSource [ MutationCategory.Equality ]
    Assert.Equal(2, batchFile.Candidates.Length)

    // Act
    let rewrittenSource = applyBuiltInMutations batchFile
    let script = rewrittenSource + "\nprintfn \"%b,%b\" (areEqual 1 1) (areNotEqual 1 1)\n"

    // Assert - both mutation directions use complete call comparisons.
    Assert.Contains("GetEnvironmentVariable(\"SABOTA_EQUALITY\")", rewrittenSource)
    Assert.Contains("then (left x <> right y) else (left x = right y)", rewrittenSource)
    let normalizedSource = System.Text.RegularExpressions.Regex.Replace(rewrittenSource, @"\s+", " ")
    Assert.Contains("then (left x = right y) else (left x <> right y)", normalizedSource)
    Assert.Contains("left x\n", rewrittenSource)
    Assert.Equal("false,false", runFSharpScriptWithMutationIndex script MutationCategory.Equality (Some "1"))
    Assert.Equal("true,true", runFSharpScriptWithMutationIndex script MutationCategory.Equality (Some "2"))
    Assert.Equal("true,false", runFSharpScriptWithMutationIndex script MutationCategory.Equality None)
    Assert.Equal("true,false", runFSharpScriptWithMutationIndex script MutationCategory.Equality (Some "999"))
    Assert.Equal("true,false", runFSharpScriptWithMutationIndex script MutationCategory.Boolean (Some "1"))

[<Fact>]
let ``02. nested Conditional selectors change only their selected operator and preserve short-circuiting`` () =
    // Arrange
    let batchFile = createMutationBatchFile Stub.TestFsName Stub.NestedConditionalSelectorsSource [ MutationCategory.Conditional ]
    Assert.Equal(4, batchFile.Candidates.Length)

    // Act
    let rewrittenSource = applyBuiltInMutations batchFile
    let script =
        rewrittenSource
        + "\nprintfn \"%b,%b,%b,%b,%d\" (nested true true false) (nested false false true) (nested true false true) (shortCircuit false) (evaluationCount ())\n"

    let runtimeIndex line mutationKind =
        batchFile.Candidates
        |> List.find (fun indexed ->
            indexed.Candidate.Kind = BuiltIn mutationKind
            && indexed.Candidate.Range.StartLine = line)
        |> fun indexed -> string indexed.ActivationId

    // Assert
    Assert.Equal("true,false,true,false,0", runFSharpScriptWithMutationIndex script MutationCategory.Conditional None)
    Assert.Equal("true,false,true,false,0", runFSharpScriptWithMutationIndex script MutationCategory.Conditional (Some "999"))
    Assert.Equal("true,true,true,false,0", runFSharpScriptWithMutationIndex script MutationCategory.Conditional (Some(runtimeIndex 1 BuiltInMutation.AndToOr)))
    Assert.Equal("false,false,false,false,0", runFSharpScriptWithMutationIndex script MutationCategory.Conditional (Some(runtimeIndex 1 BuiltInMutation.OrToAnd)))
    Assert.Equal("true,false,true,true,1", runFSharpScriptWithMutationIndex script MutationCategory.Conditional (Some(runtimeIndex 4 BuiltInMutation.AndToOr)))
    Assert.Equal("true,false,true,false,0", runFSharpScriptWithMutationIndex script MutationCategory.Conditional (Some(runtimeIndex 4 BuiltInMutation.OrToAnd)))

    let candidate =
        batchFile.Candidates
        |> List.find (fun indexed -> indexed.Candidate.Kind = BuiltIn BuiltInMutation.AndToOr)
        |> _.Candidate
    let result =
        Sabota.Report.createMutationResult candidate Stub.NestedConditionalSelectorsSource
            { Status = Killed
              Interpretation = candidate.SurvivorInterpretation }

    Assert.Equal("&&", result.Original)
    Assert.Equal("||", result.Mutated)
    Assert.DoesNotContain("SABOTA_", result.PreviewOriginal)
    Assert.DoesNotContain("SABOTA_", result.PreviewMutated)


[<Fact>]
let ``50. categories build in isolated batches and select their own runtime indices`` () =
    global.Tests._003_IndependentMutation.``50. categories build in isolated batches and select their own runtime indices`` ()

[<Fact>]
let ``51. RelationalBoundary selectors change only their comparison and preserve report metadata`` () =
    global.Tests._003_IndependentMutation.``51. RelationalBoundary selectors change only their comparison and preserve report metadata`` ()

[<Fact>]
let ``52. RelationalReversal selectors choose one same-site alternative and preserve report metadata`` () =
    global.Tests._003_IndependentMutation.``52. RelationalReversal selectors choose one same-site alternative and preserve report metadata`` ()

[<Fact>]
let ``53. nested Arithmetic selectors change only their selected operator`` () =
    global.Tests._003_IndependentMutation.``53. nested Arithmetic selectors change only their selected operator`` ()

[<Fact>]
let ``56. nested Option selectors change only their selected Some construction`` () =
    global.Tests._003_IndependentMutation.``56. nested Option selectors change only their selected Some construction`` ()

[<Fact>]
let ``57. nested ReturnListValue selectors change only their selected list expression`` () =
    global.Tests._003_IndependentMutation.``57. nested ReturnListValue selectors change only their selected list expression`` ()

[<Fact>]
let ``58. nested ControlFlow selectors change only their selected conditions`` () =
    global.Tests._003_IndependentMutation.``58. nested ControlFlow selectors change only their selected conditions`` ()

[<Fact>]
let ``34. custom batch removes an attributable compiler failure and retries from original sources`` () =
    global.Tests._003_IndependentMutation.``34. custom batch removes an attributable compiler failure and retries from original sources`` ()

[<Fact>]
let ``35. custom recovery attributes compiler errors on generated match-pattern guards`` () =
    global.Tests._003_IndependentMutation.``35. custom recovery attributes compiler errors on generated match-pattern guards`` ()

[<Fact>]
let ``36. custom alternatives sharing a source range compile in one batch`` () =
    global.Tests._003_IndependentMutation.``36. custom alternatives sharing a source range compile in one batch`` ()

[<Fact>]
let ``37. custom alternatives in a match pattern compile as guarded patterns`` () =
    global.Tests._003_IndependentMutation.``37. custom alternatives in a match pattern compile as guarded patterns`` ()

[<Fact>]
let ``38. custom payload patterns preserve bindings in selected match alternatives`` () =
    global.Tests._003_IndependentMutation.``38. custom payload patterns preserve bindings in selected match alternatives`` ()

[<Fact>]
let ``39. custom pattern recovery reports replacement cases shadowed by earlier match clauses`` () =
    global.Tests._003_IndependentMutation.``39. custom pattern recovery reports replacement cases shadowed by earlier match clauses`` ()