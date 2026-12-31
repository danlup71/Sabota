module Tests.E2E._010_TestTimeout

open System
open System.Diagnostics
open System.IO
open Sabota.Infrastructure.Files
open Sabota.Types.FilesTypes
open Sabota.Model.Performance
open Sabota.Types.WorkspaceTypes
open TestApp
open Xunit

[<Fact>]
let ``01. when a test process exceeds its timeout, execution is stopped`` () =
    // Arrange
    let startInfo = ProcessStartInfo()
    startInfo.WorkingDirectory <- Path.GetTempPath()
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

[<Fact>]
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
    let outcome = runProcessWithMutationIndex 10 "SABOTA_BOOLEAN" 7 12 "Boolean" startInfo

    // Assert
    match outcome with
    | ProcessExited(0, output, _) -> Assert.Contains("7", output)
    | other -> Assert.Fail($"Expected a successful process with the selected index, got {other}.")

[<Fact>]
let ``04. when a build process exceeds its timeout, the mutation reports a build timeout`` () =
    // Arrange
    let startInfo = ProcessStartInfo()
    startInfo.WorkingDirectory <- Path.GetTempPath()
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
    |> Sabota.Model.Conversions.mutationOutcomeFromRunnerOutcome ""
    |> TestApp.Assert_MutationOutcome_Status_Equal TimedOut
    |> TestApp.Assert_MutationOutcome_Interpretation_Equal "Build execution timed out."
    |> ignore

[<Fact>]
let ``05. when a rewritten mutation project fails to build, the batch build returns a failure`` () =
    // Arrange
    let baseDir = TestApp.CreateSimulatedBaseDir()
    let projectPath = Path.Combine(baseDir, Stub.InvalidTestProjectName)
    File.WriteAllText(projectPath, "<Project>")

    try
        // Act
        let result = buildMutationBatch Sabota.Infrastructure.IO.io projectPath baseDir 30 (instrumentCreateTimeCollector ())

        // Assert
        match result with
        | { Failure = Some RunnerOutcome.OutcomeBuildFailed; StandardOutput = output; StandardError = error } ->
            Assert.False(String.IsNullOrWhiteSpace(output + error))
        | other -> Assert.Fail($"Expected a failed batch build, got {other}.")
    finally
        TestApp.CleanSimulatedEnvironment baseDir