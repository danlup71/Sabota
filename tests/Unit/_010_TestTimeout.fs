module Tests._010_TestTimeout

open System
open System.Diagnostics
open System.IO
open Sabota.Files
open Sabota.FilesTypes
open Sabota.MutationTypes
open Sabota.Performance
open Sabota.WorkspaceTypes
open TestApp
open Xunit

let ``01. when a test process exceeds its timeout, execution is stopped`` () =
    // Arrange
    let startInfo = ProcessStartInfo()
    startInfo.WorkingDirectory <- System.IO.Path.GetTempPath()
    if OperatingSystem.IsWindows() then
        startInfo.FileName <- "cmd.exe"
        startInfo.Arguments <- "/c ping -n 10 127.0.0.1"
    else
        startInfo.FileName <- "sh"
        startInfo.ArgumentList.Add("-c")
        startInfo.ArgumentList.Add("sleep 10")

    // Act
    runProcessWithTimeout Stub.ShortTestTimeoutSeconds startInfo
    // Assert
    |> TestApp.Assert_ProcessOutcome_TimedOut
    |> classifyTestProcessOutcome
    |> TestApp.Assert_TestRunnerOutcome_TimedOut
    |> ignore

let ``02. when a mutation test process starts, its runtime index is passed in the environment`` () =
    // Arrange
    let startInfo = ProcessStartInfo()
    if OperatingSystem.IsWindows() then
        startInfo.FileName <- "cmd.exe"
        startInfo.Arguments <- "/c echo %SABOTA_BOOLEAN%"
    else
        startInfo.FileName <- "sh"
        startInfo.ArgumentList.Add("-c")
        startInfo.ArgumentList.Add("printf '%s' \"$SABOTA_BOOLEAN\"")

    // Act
    let outcome = runProcessWithMutationIndex 10 "SABOTA_BOOLEAN" 7 startInfo

    // Assert
    match outcome with
    | ProcessExited(0, output, _) -> Assert.Contains("7", output)
    | other -> Assert.Fail($"Expected a successful process with the selected index, got {other}.")

[<Fact>]
let ``03. when a test process times out, the mutation is classified as timed out`` () =
    // Arrange
    RunnerOutcome.OutcomeTestsTimedOut
    // Act
    |> Sabota.Report.mutationOutcomeFromRunnerOutcome ""
    // Assert
    |> TestApp.Assert_MutationOutcome_Status_Equal MutationStatus.TimedOut
    |> ignore

let ``04. when a build process exceeds its timeout, the mutation reports a build timeout`` () =
    // Arrange
    let startInfo = ProcessStartInfo()
    startInfo.WorkingDirectory <- System.IO.Path.GetTempPath()
    if OperatingSystem.IsWindows() then
        startInfo.FileName <- "cmd.exe"
        startInfo.Arguments <- "/c ping -n 10 127.0.0.1"
    else
        startInfo.FileName <- "sh"
        startInfo.ArgumentList.Add("-c")
        startInfo.ArgumentList.Add("sleep 10")

    // Act
    runBuildWithTimeout Stub.ShortTestTimeoutSeconds startInfo
    // Assert
    |> TestApp.Assert_BuildProcessOutcome_TimedOut
    |> Sabota.Report.mutationOutcomeFromRunnerOutcome ""
    |> TestApp.Assert_MutationOutcome_Status_Equal TimedOut
    |> TestApp.Assert_MutationOutcome_Interpretation_Equal "Build execution timed out."
    |> ignore

let ``05. when a rewritten mutation project fails to build, the batch build returns a failure`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let projectPath = Path.Combine(baseDir, "Invalid.fsproj")
    File.WriteAllText(projectPath, "<Project>")

    try
        // Act
        let result = buildMutationBatch projectPath baseDir 30 (instrumentCreateTimeCollector ())

        // Assert
        match result with
        | { Failure = Some RunnerOutcome.OutcomeBuildFailed; StandardOutput = output; StandardError = error } ->
            Assert.False(String.IsNullOrWhiteSpace(output + error))
        | other -> Assert.Fail($"Expected a failed batch build, got {other}.")
    finally
        TestApp.CleanSimulatedEnvironment baseDir

[<Fact>]
let ``06. compiler diagnostics retain generated source coordinates and message`` () =
    let output =
        "C:\\work space\\src\\Case.fs(12,7)-(12,14): error FS0001: This expression was expected to have type 'A' but here has type 'B'."
        + Environment.NewLine
        + "C:\\work space\\src\\Case.fs(15,3): warning FS0020: This expression should have type 'unit'."
        + Environment.NewLine
        + "Case.fs(1,1): error FS1A: Invalid diagnostic code."
        + Environment.NewLine
        + "Case.fs(1,1)-(2,): error FS0001: Invalid source range."

    let diagnostics = parseCompilerDiagnostics output

    Assert.Equal(2, diagnostics.Length)
    Assert.Equal("C:\\work space\\src\\Case.fs", diagnostics[0].FilePath)
    Assert.Equal(12, diagnostics[0].StartLine)
    Assert.Equal(7, diagnostics[0].StartColumn)
    Assert.Equal(Some 12, diagnostics[0].EndLine)
    Assert.Equal(Some 14, diagnostics[0].EndColumn)
    Assert.Equal("FS0001", diagnostics[0].Code)
    Assert.Contains("expected to have type", diagnostics[0].Message)
    Assert.Equal("warning", diagnostics[1].Severity)

[<Fact>]
let ``07. no-build mutation test failures are never classified as build failures`` () =
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let projectPath = Path.Combine(baseDir, "Unit.fsproj")
    File.WriteAllText(projectPath, "<Project />")

    try
        let classifyOutput output =
            let runProcess _ _ _ _ = ProcessExited(1, output, "")
            testMutationWithoutBuildWith runProcess projectPath baseDir 30 "SABOTA_CUSTOM" 43 (
                instrumentCreateTimeCollector ())

        Assert.Equal(RunnerOutcome.OutcomeTestsFailed, classifyOutput "Failed: 1 test; error in assertion output")
        Assert.Equal(RunnerOutcome.OutcomeTestsFailed, classifyOutput ("Build FAILED" + Environment.NewLine + "error FS0001: incompatible replacement"))
    finally
        TestApp.CleanSimulatedEnvironment baseDir