module Tests._010_TestTimeout

open System
open System.Diagnostics
open Sabota.Mutator
open Sabota.Files
open Sabota.MutationTypes
open TestApp
open Xunit

[<Fact>]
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

[<Fact>]
let ``02. when a test process times out, the mutation is classified as timed out`` () =
    // Arrange
    TestRunnerOutcome.TestsTimedOut
    // Act
    |> mutationOutcomeFromTestRunnerOutcome ""
    // Assert
    |> TestApp.Assert_MutationOutcome_Status_Equal TimedOut
    |> ignore

[<Fact>]
let ``03. when a build process exceeds its timeout, the mutation reports a build timeout`` () =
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
    |> mutationOutcomeFromTestRunnerOutcome ""
    |> TestApp.Assert_MutationOutcome_Status_Equal TimedOut
    |> TestApp.Assert_MutationOutcome_Interpretation_Equal "Build execution timed out."
    |> ignore