module Tests.E2E._003_IndependentMutation

open System
open System.IO
open Sabota.Types.FilesTypes
open Sabota.Types.MutationTypes
open Sabota.Mutator
open Sabota.Types.MutatorTypes
open Sabota.Model.Performance
open Sabota.Infrastructure.Files
open Sabota.Workspace
open Sabota.Types.WorkspaceTypes
open Sabota.Model.Progress
open Sabota.Infrastructure.Console
open Mock
open TestApp
open Xunit

let private runMutationAnalysisWithProgress workspace =
    let progressRegistry = ProgressRegistry()
    let workspaceId = WorkspaceId(Guid.NewGuid())
    let stopProgressRenderer = startProgressRenderer progressRegistry

    let analysisExecution =
        try
            runMutationAnalysis Sabota.Infrastructure.IO.io progressRegistry workspaceId workspace
        finally
            stopProgressRenderer ()

    let completion = finishMutationAnalysis Sabota.Infrastructure.IO.io workspace analysisExecution.AnalysisRun analysisExecution.MutationResults
    printTimingSummary completion.PerformanceSummary
    completion.MutationResults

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
let ``03. custom batch removes an attributable compiler failure and retries from original sources`` () =
    // Arrange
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
    copyDirectoryRecursive Sabota.Infrastructure.IO.io solutionRoot workSolutionDir

    let candidates =
        [ createCustomCandidate sourceFile source 1 "AlphaToMissing" "Alpha" "Missing"
          createCustomCandidate sourceFile source 2 "BetaToGamma" "Beta" "Gamma" ]
    let batchFiles = assignActivationIds [ { File = sourceFile; Source = source; Candidates = candidates } ]
    let originalOutput = Console.Out
    let capturedOutput = new StringWriter()

    try
        // Act
        let result =
            try
                Console.SetOut(capturedOutput)
                buildCustomMutationBatchUntilCompiles
                    Sabota.Infrastructure.IO.io
                    (buildMutationBatch Sabota.Infrastructure.IO.io)
                    solutionRoot
                    workFolder
                    workSolutionDir
                    workProjectFile
                    60
                    batchFiles
                    (instrumentCreateTimeCollector ())
            finally
                Console.SetOut(originalOutput)

        // Assert
        match result with
        | Result.Error error -> Assert.Fail($"Expected the custom batch to compile after excluding one candidate: {error}")
        | Result.Ok buildState ->
            Assert.Equal<int list>([ 1 ], buildState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 2 ], buildState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.ActivationId)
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

[<Fact>]
let ``04. custom recovery attributes compiler errors on generated match-pattern guards`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let workspace = createCustomRecoveryTestWorkspace Sabota.Infrastructure.IO.io baseDir (Some baseDir)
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

    let invalidReplacements = Map.ofList [ "Alpha", "Missing.MissingAlpha"; "Beta", "Missing.MissingBeta"; "Gamma", "Missing.MissingGamma" ]
    let candidates =
        TestApp.GenerateCustomMutations
            Sabota.Infrastructure.IO.io
            definitions
            [ Path.Combine(Path.GetDirectoryName workspace.SourceFile, "Choice.fs"); workspace.SourceFile ]
            workspace.SourceFile
            categories
        |> List.map (fun candidate -> { candidate with Replacement = invalidReplacements[candidate.Original] })
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]
    let projectFile = Path.Combine(workspace.WorkSolutionDir, "Product.fsproj")

    try
        Assert.Equal(3, candidates.Length)
        Assert.All(candidates, fun candidate -> Assert.Equal(Some "Product.Choice", candidate.CustomUnionTypeName))

        // Act
        let result =
            buildCustomMutationBatchUntilCompiles
                Sabota.Infrastructure.IO.io
                (buildMutationBatch Sabota.Infrastructure.IO.io)
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                projectFile
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        // Assert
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
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``05. custom alternatives sharing a source range compile in one batch`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let workspace = createCustomRecoveryTestWorkspace Sabota.Infrastructure.IO.io baseDir (Some baseDir)
    let source = workspace.BatchFiles.Head.Source
    let candidates =
        [ createCustomCandidate workspace.SourceFile source 1 "AlphaToBeta" "Alpha" "Beta"
          createCustomCandidate workspace.SourceFile source 2 "AlphaToGamma" "Alpha" "Gamma" ]
    let batchFiles =
        assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]

    try
        let projectFile = Path.Combine(workspace.WorkSolutionDir, "Product.fsproj")
        // Act
        let result =
            buildCustomMutationBatchUntilCompiles
                Sabota.Infrastructure.IO.io
                (buildMutationBatch Sabota.Infrastructure.IO.io)
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                projectFile
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        // Assert
        match result with
        | Result.Error error -> Assert.Fail($"Expected same-range custom alternatives to compile: {error}")
        | Result.Ok buildState ->
            Assert.Empty(buildState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 1; 2 ], buildState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.ActivationId)
            let rewrittenSource = File.ReadAllText(Path.Combine(workspace.WorkSolutionDir, "Use.fs"))
            Assert.Contains("GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"1\" then (Beta)", rewrittenSource)
            Assert.Contains("GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"2\" then (Gamma)", rewrittenSource)
    finally
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``06. custom alternatives in a match pattern compile as guarded patterns`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let workspace = createCustomRecoveryTestWorkspace Sabota.Infrastructure.IO.io baseDir (Some baseDir)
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

    let candidates =
        TestApp.GenerateCustomMutations Sabota.Infrastructure.IO.io definitions [ caseFile; workspace.SourceFile ] workspace.SourceFile categories
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]

    try
        Assert.Equal(2, candidates.Length)
        Assert.Equal(candidates.Head.Range, candidates.Tail.Head.Range)

        let projectFile = Path.Combine(workspace.WorkSolutionDir, "Product.fsproj")
        // Act
        let result =
            buildCustomMutationBatchUntilCompiles
                Sabota.Infrastructure.IO.io
                (buildMutationBatch Sabota.Infrastructure.IO.io)
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                projectFile
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        // Assert
        match result with
        | Result.Error error -> Assert.Fail($"Expected valid custom pattern selectors to compile: {error}")
        | Result.Ok buildState ->
            Assert.Empty(buildState.FailedRuntimeIndexes)
            Assert.Equal<int list>([ 1; 2 ], buildState.ActiveBatchFiles |> List.collect _.Candidates |> List.map _.ActivationId)

            let rewrittenSource = File.ReadAllText(Path.Combine(workspace.WorkSolutionDir, "Use.fs"))
            Assert.Contains("when", rewrittenSource)
            Assert.Contains("(true) &&", rewrittenSource)
            Assert.Contains("| ProfilingSessionVerified, ValidateUsernameResponse when (true) && (System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"1\")", rewrittenSource)
            Assert.Contains("| ProfilingSessionVerified, VerifyEmailResponse when (true) && (System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") = \"2\")", rewrittenSource)
            let originalFallback =
                "| ProfilingSessionVerified, ProfileSessionVerifiedResult when (true) && (System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") <> \"1\" && System.Environment.GetEnvironmentVariable(\"SABOTA_CUSTOM\") <> \"2\") -> 1"
            Assert.Contains(originalFallback, rewrittenSource)
    finally
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``07. custom payload patterns preserve bindings in selected match alternatives`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let workspace = createCustomRecoveryTestWorkspace Sabota.Infrastructure.IO.io baseDir (Some baseDir)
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

    let candidates =
        TestApp.GenerateCustomMutations Sabota.Infrastructure.IO.io definitions [ caseFile; workspace.SourceFile ] workspace.SourceFile categories
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]

    try
        Assert.Equal(2, candidates.Length)

        let projectFile = Path.Combine(workspace.WorkSolutionDir, "Product.fsproj")
        // Act
        let result =
            buildCustomMutationBatchUntilCompiles
                Sabota.Infrastructure.IO.io
                (buildMutationBatch Sabota.Infrastructure.IO.io)
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                projectFile
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        // Assert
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
            let unselectedOutput = runFSharpFileWithMutationIndex scriptPath category None
            let validateSelectedOutput =
                runFSharpFileWithMutationIndex scriptPath category (Some(string validateRuntimeIndex))
            let verifySelectedOutput =
                runFSharpFileWithMutationIndex scriptPath category (Some(string verifyRuntimeIndex))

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
        cleanCustomRecoveryTestWorkspace workspace

[<Fact>]
let ``08. custom pattern recovery reports replacement cases shadowed by earlier match clauses`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let workspace = createCustomRecoveryTestWorkspace Sabota.Infrastructure.IO.io baseDir (Some baseDir)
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

    let candidates =
        TestApp.GenerateCustomMutations Sabota.Infrastructure.IO.io definitions [ caseFile; workspace.SourceFile ] workspace.SourceFile [ category ]
    let batchFiles = assignActivationIds [ { File = workspace.SourceFile; Source = source; Candidates = candidates } ]

    try
        Assert.Single(candidates) |> ignore
        Assert.Equal(Some "Product.Event", candidates.Head.CustomUnionTypeName)

        // Act
        let manualMutation = source.Replace("LoginVerificationResult sessionId", "VerifyEmail sessionId")
        File.WriteAllText(workSourceFile, manualMutation)
        let manualBuild = buildMutationBatch Sabota.Infrastructure.IO.io projectFile workspace.WorkSolutionDir 60 (instrumentCreateTimeCollector ())
        // Assert
        Assert.Equal(Some RunnerOutcome.OutcomeBuildFailed, manualBuild.Failure)
        Assert.Contains(manualBuild.Diagnostics, fun diagnostic -> diagnostic.Code = "FS0026")

        File.WriteAllText(workSourceFile, source)
        // Act
        let result =
            buildCustomMutationBatchUntilCompiles
                Sabota.Infrastructure.IO.io
                (buildMutationBatch Sabota.Infrastructure.IO.io)
                workspace.SolutionRoot
                workspace.WorkFolder
                workspace.WorkSolutionDir
                projectFile
                60
                batchFiles
                (instrumentCreateTimeCollector ())

        // Assert
        match result with
        | Result.Error error -> Assert.Fail($"Expected the shadowed replacement to be reported as a candidate build failure: {error}")
        | Result.Ok buildState ->
            Assert.Equal<int list>([ 1 ], buildState.FailedRuntimeIndexes)
            Assert.Empty(buildState.ActiveBatchFiles)
            let failedResult = Assert.Single(buildState.FailedResults)
            Assert.Equal(MutationStatus.BuildFailed, failedResult.Outcome.Status)
            Assert.Contains("FS0026", failedResult.Outcome.Interpretation)
    finally
        cleanCustomRecoveryTestWorkspace workspace


[<Fact(Skip="TODO too slow")>]
let ``09. categories build in isolated batches and select their own runtime indices`` () =
    // Arrange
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
          Parallelization = true
          Cores = 2
          File = Some sourceFile
          Directory = None
          Categories = [ MutationCategory.Boolean; MutationCategory.Equality ]
          CustomMutations = Map.empty }

    try
        // Act
        let workspace =
            match createWorkspace Sabota.Infrastructure.IO.io config with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the test workspace: {error}"

        let originalOutput = Console.Out
        use capturedOutput = new StringWriter()

        let result =
            try
                Console.SetOut(capturedOutput)
                runMutationAnalysisWithProgress workspace
            finally
                Console.SetOut(originalOutput)

        // Assert
        match result with
        | Result.Error error -> Assert.Fail($"Category mutation analysis failed: {error}")
        | Result.Ok runResult ->
            Assert.Equal(3, runResult.runResult.Length)
            Assert.All(runResult.runResult, fun mutation -> Assert.Equal(MutationStatus.Killed, mutation.Outcome.Status))

        let progressOutput = capturedOutput.ToString()
        Assert.DoesNotContain("Building rewritten mutation test project:", progressOutput)
        Assert.Contains("Processing:", progressOutput)
        Assert.Contains("Mutation:", progressOutput)
        Assert.Contains("Progress:", progressOutput)
        Assert.Contains("Outcome:", progressOutput)
        Assert.Contains("Elapsed:", progressOutput)

        let relationalWorkspace =
            match createWorkspace Sabota.Infrastructure.IO.io { config with Categories = [ MutationCategory.RelationalBoundary ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the RelationalBoundary workspace: {error}"

        let relationalOutput = new StringWriter()
        let relationalResult =
            try
                Console.SetOut(relationalOutput)
                runMutationAnalysisWithProgress relationalWorkspace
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
            match createWorkspace Sabota.Infrastructure.IO.io { config with Categories = [ MutationCategory.RelationalReversal ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the RelationalReversal workspace: {error}"

        let relationalReversalOutput = new StringWriter()
        let relationalReversalResult =
            try
                Console.SetOut(relationalReversalOutput)
                runMutationAnalysisWithProgress relationalReversalWorkspace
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
            match createWorkspace Sabota.Infrastructure.IO.io { config with TimeoutSeconds = defaultTestTimeoutSeconds - 1; Categories = [ MutationCategory.Arithmetic ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the Arithmetic workspace: {error}"

        let arithmeticOutput = new StringWriter()
        let arithmeticResult =
            try
                Console.SetOut(arithmeticOutput)
                runMutationAnalysisWithProgress arithmeticWorkspace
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
            match createWorkspace Sabota.Infrastructure.IO.io { config with Categories = [ MutationCategory.Conditional ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the Conditional workspace: {error}"

        let conditionalOutput = new StringWriter()
        let conditionalResult =
            try
                Console.SetOut(conditionalOutput)
                runMutationAnalysisWithProgress conditionalWorkspace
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
            match createWorkspace Sabota.Infrastructure.IO.io { config with Categories = [ MutationCategory.Option ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the Option workspace: {error}"

        let optionOutput = new StringWriter()
        let optionResult =
            try
                Console.SetOut(optionOutput)
                runMutationAnalysisWithProgress optionWorkspace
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
            match createWorkspace Sabota.Infrastructure.IO.io { config with Categories = [ MutationCategory.ReturnListValue ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the ReturnListValue workspace: {error}"

        let returnListOutput = new StringWriter()
        let returnListResult =
            try
                Console.SetOut(returnListOutput)
                runMutationAnalysisWithProgress returnListWorkspace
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
            match createWorkspace Sabota.Infrastructure.IO.io { config with Categories = [ MutationCategory.ControlFlow ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the ControlFlow workspace: {error}"

        let controlFlowOutput = new StringWriter()
        let controlFlowResult =
            try
                Console.SetOut(controlFlowOutput)
                runMutationAnalysisWithProgress controlFlowWorkspace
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
            match createWorkspace Sabota.Infrastructure.IO.io { config with Categories = [ MutationCategory.ReturnListValue ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the failing test workspace: {error}"

        let failureOutput = new StringWriter()
        let failureResult =
            try
                Console.SetOut(failureOutput)
                runMutationAnalysisWithProgress failingWorkspace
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
            match createWorkspace Sabota.Infrastructure.IO.io { config with Categories = [ MutationCategory.ControlFlow ] } with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the failing ControlFlow workspace: {error}"

        let controlFlowFailureOutput = new StringWriter()
        let controlFlowFailureResult =
            try
                Console.SetOut(controlFlowFailureOutput)
                runMutationAnalysisWithProgress failingControlFlowWorkspace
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

[<Fact>]
let ``10. RelationalBoundary selectors change only their comparison and preserve report metadata`` () =
    // Arrange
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

        // Act
        let rewrittenSource = applyBuiltInMutations batchFile
        let script = rewrittenSource + "\nprintfn \"%b,%b,%b,%b\" (greater 1 1) (greaterOrEqual 1 1) (less 1 1) (lessOrEqual 1 1)\n"
        File.WriteAllText(scriptPath, script)

        let runtimeIndex mutationKind =
            batchFile.Candidates
            |> List.find (fun indexed -> indexed.Candidate.Kind = BuiltIn mutationKind)
            |> fun indexed -> string indexed.ActivationId

        // Assert
        Assert.Equal("false,true,false,true", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalBoundary None)
        Assert.Equal("false,true,false,true", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalBoundary (Some "999"))
        Assert.Equal("true,true,false,true", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalBoundary (Some(runtimeIndex BuiltInMutation.GreaterToGreaterOrEqual)))
        Assert.Equal("false,false,false,true", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalBoundary (Some(runtimeIndex BuiltInMutation.GreaterOrEqualToGreater)))
        Assert.Equal("false,true,true,true", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalBoundary (Some(runtimeIndex BuiltInMutation.LessToLessOrEqual)))
        Assert.Equal("false,true,false,false", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalBoundary (Some(runtimeIndex BuiltInMutation.LessOrEqualToLess)))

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

[<Fact>]
let ``11. RelationalReversal selectors choose one same-site alternative and preserve report metadata`` () =
    // Arrange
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

        // Act
        let rewrittenSource = applyBuiltInMutations batchFile
        let script =
            rewrittenSource
            + "\nprintfn \"%b,%b,%b,%b,%b,%b\" (greater 2 1) (greater 1 1) (greater 1 2) (less 1 2) (less 1 1) (less 2 1)\n"
        File.WriteAllText(scriptPath, script)

        let runtimeIndex mutationKind =
            batchFile.Candidates
            |> List.find (fun indexed -> indexed.Candidate.Kind = BuiltIn mutationKind)
            |> fun indexed -> string indexed.ActivationId

        // Assert
        Assert.Equal("true,false,false,true,false,false", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalReversal None)
        Assert.Equal("true,false,false,true,false,false", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalReversal (Some "999"))
        Assert.Equal("false,false,true,true,false,false", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalReversal (Some(runtimeIndex BuiltInMutation.GreaterToLess)))
        Assert.Equal("false,true,true,true,false,false", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalReversal (Some(runtimeIndex BuiltInMutation.GreaterToLessOrEqual)))
        Assert.Equal("true,false,false,false,false,true", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalReversal (Some(runtimeIndex BuiltInMutation.LessToGreater)))
        Assert.Equal("true,false,false,false,true,true", runFSharpFileWithMutationIndex scriptPath MutationCategory.RelationalReversal (Some(runtimeIndex BuiltInMutation.LessToGreaterOrEqual)))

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

[<Fact>]
let ``12. nested Arithmetic selectors change only their selected operator`` () =
    // Arrange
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

        // Act
        let rewrittenSource = applyBuiltInMutations batchFile
        let script = rewrittenSource + "\nprintfn \"%d,%d,%d\" (calculate 2 3 4) (subtract 2 1) (divide 8 2)\n"
        File.WriteAllText(scriptPath, script)

        let runtimeIndex line mutationKind =
            batchFile.Candidates
            |> List.find (fun indexed ->
                indexed.Candidate.Kind = BuiltIn mutationKind
                && indexed.Candidate.Range.StartLine = line)
            |> fun indexed -> string indexed.ActivationId

        // Assert
        Assert.Equal("14,1,4", runFSharpFileWithMutationIndex scriptPath MutationCategory.Arithmetic None)
        Assert.Equal("14,1,4", runFSharpFileWithMutationIndex scriptPath MutationCategory.Arithmetic (Some "999"))
        Assert.Equal("-10,1,4", runFSharpFileWithMutationIndex scriptPath MutationCategory.Arithmetic (Some(runtimeIndex 2 BuiltInMutation.PlusToMinus)))
        Assert.Equal("2,1,4", runFSharpFileWithMutationIndex scriptPath MutationCategory.Arithmetic (Some(runtimeIndex 3 BuiltInMutation.TimesToDivide)))
        Assert.Equal("14,3,4", runFSharpFileWithMutationIndex scriptPath MutationCategory.Arithmetic (Some(runtimeIndex 5 BuiltInMutation.MinusToPlus)))
        Assert.Equal("14,1,16", runFSharpFileWithMutationIndex scriptPath MutationCategory.Arithmetic (Some(runtimeIndex 6 BuiltInMutation.DivideToTimes)))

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

[<Fact>]
let ``13. nested Option selectors change only their selected Some construction`` () =
    // Arrange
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
        // Act
        let rewrittenSource = applyBuiltInMutations batchFile
        File.WriteAllText(scriptPath, rewrittenSource + "\nprintfn \"%A,%d\" (nested 1) evaluations\n")

        // Assert
        Assert.Equal("Some (Some 1),1", runFSharpFileWithMutationIndex scriptPath MutationCategory.Option None)
        Assert.Equal("Some (Some 1),1", runFSharpFileWithMutationIndex scriptPath MutationCategory.Option (Some "999"))
        Assert.Equal("None,0", runFSharpFileWithMutationIndex scriptPath MutationCategory.Option (Some(string outerCandidate.ActivationId)))
        Assert.Equal("Some None,0", runFSharpFileWithMutationIndex scriptPath MutationCategory.Option (Some(string innerCandidate.ActivationId)))
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``14. nested ReturnListValue selectors change only their selected list expression`` () =
    // Arrange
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
        // Act
        let rewrittenSource = applyBuiltInMutations batchFile
        File.WriteAllText(scriptPath, rewrittenSource)

        // Assert
        Assert.Equal("[[1; 2]],1", runFSharpFileWithMutationIndex scriptPath MutationCategory.ReturnListValue None)
        Assert.Equal("[[1; 2]],1", runFSharpFileWithMutationIndex scriptPath MutationCategory.ReturnListValue (Some "999"))
        Assert.Equal("[],0", runFSharpFileWithMutationIndex scriptPath MutationCategory.ReturnListValue (Some(string outerCandidate.ActivationId)))
        Assert.Equal("[[]],0", runFSharpFileWithMutationIndex scriptPath MutationCategory.ReturnListValue (Some(string innerCandidate.ActivationId)))
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``15. nested ControlFlow selectors change only their selected conditions`` () =
    // Arrange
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

        // Act
        let rewrittenSource = applyBuiltInMutations batchFile
        File.WriteAllText(
            scriptPath,
            rewrittenSource
            + "\nprintfn \"%A,%A,%A,%A\" (observeNested false false) (observeNested true true) (observeNegated true) (observeNegated false)\n")

        // Assert
        Assert.Equal("(0, 1),(1, 2),(0, 1),(1, 1)", runFSharpFileWithMutationIndex scriptPath MutationCategory.ControlFlow None)
        Assert.Equal("(0, 1),(1, 2),(0, 1),(1, 1)", runFSharpFileWithMutationIndex scriptPath MutationCategory.ControlFlow (Some "999"))
        Assert.Equal("(1, 1),(0, 2),(0, 1),(1, 1)", runFSharpFileWithMutationIndex scriptPath MutationCategory.ControlFlow (Some(string outerCandidate.ActivationId)))
        Assert.Equal("(0, 2),(0, 1),(0, 1),(1, 1)", runFSharpFileWithMutationIndex scriptPath MutationCategory.ControlFlow (Some(string innerCandidate.ActivationId)))
        Assert.Equal("(0, 1),(1, 2),(1, 1),(0, 1)", runFSharpFileWithMutationIndex scriptPath MutationCategory.ControlFlow (Some(string notCandidate.ActivationId)))
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``16. parallel category execution isolates selectors and returns ordered report inputs`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let solutionRoot = Path.Combine(baseDir, "Product")
    let testProjectDirectory = Path.Combine(baseDir, "ProductTests")
    Directory.CreateDirectory(solutionRoot) |> ignore
    Directory.CreateDirectory(testProjectDirectory) |> ignore

    let sourceFile = Path.Combine(solutionRoot, "Product.fs")
    let projectFile = Path.Combine(solutionRoot, "Product.fsproj")
    let testProject = Path.Combine(testProjectDirectory, "ProductTests.fsproj")

    try
        File.WriteAllText(
            projectFile,
            String.concat Environment.NewLine
                [ "<Project Sdk=\"Microsoft.NET.Sdk\">"
                  "  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>"
                  "  <ItemGroup><Compile Include=\"Product.fs\" /></ItemGroup>"
                  "</Project>"])
        File.WriteAllText(sourceFile, String.concat Environment.NewLine [ "module Product"; "let enabled = true"; "let valuesAreEqual = 42 = 42" ])
        File.WriteAllText(
            testProject,
            String.concat Environment.NewLine
                [ "<Project Sdk=\"Microsoft.NET.Sdk\">"
                  "  <PropertyGroup><TargetFramework>net10.0</TargetFramework><IsPackable>false</IsPackable><IsTestProject>true</IsTestProject></PropertyGroup>"
                  "  <ItemGroup>"
                  "    <PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.11.0\" />"
                  "    <PackageReference Include=\"xunit\" Version=\"2.9.3\" />"
                  "    <PackageReference Include=\"xunit.runner.visualstudio\" Version=\"4.0.0\" />"
                  "  </ItemGroup>"
                  "  <ItemGroup><ProjectReference Include=\"../Product/Product.fsproj\" /><Compile Include=\"Tests.fs\" /></ItemGroup>"
                  "</Project>"])
        File.WriteAllText(
            Path.Combine(testProjectDirectory, "Tests.fs"),
            String.concat Environment.NewLine
                [ "module ProductTests"
                  "open Xunit"
                  "[<Fact>]"
                  "let enabledStartsTrue () = Assert.True(Product.enabled)"
                  "[<Fact>]"
                  "let valuesCompareEqual () = Assert.True(Product.valuesAreEqual)" ])

        let config: ConfigDefaults =
            { TestProject = testProject
              SolutionRoot = solutionRoot
              TimeoutSeconds = 120
              Parallelization = true
              Cores = 2
              File = Some sourceFile
              Directory = None
              Categories = [ MutationCategory.Boolean; MutationCategory.Equality ]
              CustomMutations = Map.empty }

        let workspace =
            match createWorkspace Sabota.Infrastructure.IO.io config with
            | Result.Ok workspace -> workspace
            | Result.Error error -> failwith $"Could not prepare the parallel workspace: {error}"

        let workspaceFolder = workspace.Folder
        let originalOutput = Console.Out
        use capturedOutput = new StringWriter()
        let progressRegistry = Sabota.Model.Progress.ProgressRegistry()
        let stopProgressRenderer = Sabota.Infrastructure.Console.startProgressRenderer progressRegistry

        let result =
            try
                Console.SetOut(capturedOutput)
                let analysisExecution =
                    try
                        Sabota.WorkspaceOrchestrator.run Sabota.Infrastructure.IO.io progressRegistry workspace
                    finally
                        stopProgressRenderer ()

                let completion =
                    finishMutationAnalysis
                        Sabota.Infrastructure.IO.io
                        workspace
                        analysisExecution.AnalysisRun
                        analysisExecution.MutationResults

                printTimingSummary completion.PerformanceSummary
                completion.MutationResults
            finally
                Sabota.Infrastructure.Console.configureOutput false
                Console.SetOut(originalOutput)

        match result with
        | Result.Error error -> Assert.Fail($"Parallel category execution failed: {error}")
        | Result.Ok runResult ->
            Assert.Equal(2, runResult.runResult.Length)
            Assert.All(runResult.runResult, fun mutation -> Assert.Equal(Killed, mutation.Outcome.Status))
            Assert.Equal<Set<MutationKind>>(
                set [ BuiltIn BuiltInMutation.TrueToFalse; BuiltIn BuiltInMutation.EqualityToInequality ],
                runResult.runResult |> List.map (fun mutation -> mutation.MutationType) |> Set.ofList)

        Assert.False(Directory.Exists workspaceFolder, "The parent workspace should be cleaned after all category workers finish.")
    finally
        TestApp.CleanSimulatedEnvironment baseDir

