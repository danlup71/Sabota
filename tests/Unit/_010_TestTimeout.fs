[<Xunit.Collection("Console output")>]
module Tests._010_TestTimeout

open System
open System.Diagnostics
open System.IO
open Sabota.Infrastructure.Files
open Sabota.Types.FilesTypes
open Sabota.Types.MutationTypes
open Sabota.Model.CompilerDiagnostics
open Sabota.Execution.Workspace
open Sabota.Types.WorkspaceTypes
open TestApp
open Xunit

[<Fact>]
let ``03. when a test process times out, the mutation is classified as timed out`` () =
    // Arrange
    RunnerOutcome.OutcomeTestsTimedOut
    // Act
    |> Sabota.Model.Conversions.mutationOutcomeFromRunnerOutcome ""
    // Assert
    |> TestApp.Assert_MutationOutcome_Status_Equal MutationStatus.TimedOut
    |> ignore

[<Fact>]
let ``06. compiler diagnostics retain generated source coordinates and message`` () =
    // Arrange
    let output =
        "C:\\work space\\src\\Case.fs(12,7)-(12,14): error FS0001: This expression was expected to have type 'A' but here has type 'B'."
        + Environment.NewLine
        + "C:\\work space\\src\\Case.fs(15,3): warning FS0020: This expression should have type 'unit'."
        + Environment.NewLine
        + "Case.fs(1,1): error FS1A: Invalid diagnostic code."
        + Environment.NewLine
        + "Case.fs(1,1)-(2,): error FS0001: Invalid source range."

    // Act
    let diagnostics = parseCompilerDiagnostics output

    // Assert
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
    // Arrange
    let ioMock = IoMock.Create() |> IoMock.InitializeProject Stub.TestProjectName Stub.TestProjectContent
    let io = ioMock.InMemoryFileSystem.IO
    let workingDirectory = io.Directory.GetCurrentDirectory()
    let projectPath = ioMock.Project
    let classifyOutput output =
        let runProcess _ _ _ _ _ _ = ProcessExited(1, output, "")
        testMutationWithoutBuild io None runProcess projectPath workingDirectory 30 "SABOTA_CUSTOM" 43 43 "Custom" (
            instrumentCreateTimeCollector ())

    // Act
    let assertionFailure = classifyOutput "Failed: 1 test; error in assertion output"
    let buildTextInTestOutput = classifyOutput ("Build FAILED" + Environment.NewLine + "error FS0001: incompatible replacement")

    // Assert
    Assert.Equal(RunnerOutcome.OutcomeTestsFailed, assertionFailure)
    Assert.Equal(RunnerOutcome.OutcomeTestsFailed, buildTextInTestOutput)

[<Fact>]
let ``08. VSTest xUnit projects receive the supported RunSettings option`` () =
    // Arrange
    let ioMock = IoMock.Create() |> IoMock.InitializeProject Stub.TestProjectName Stub.TestProjectContent
    let io = ioMock.InMemoryFileSystem.IO
    let workingDirectory = io.Directory.GetCurrentDirectory()
    let projectPath = ioMock.Project
    let assetsDirectory = io.Path.Combine workingDirectory Stub.TestBuildOutputDirectoryName
    io.Directory.Create assetsDirectory
    io.File.WriteAllText
        (io.Path.Combine assetsDirectory Stub.TestProjectAssetsFileName)
        """{"libraries":{"xunit.runner.visualstudio/4.0.0":{"type":"package"}}}"""
    io.File.WriteAllText (io.Path.Combine workingDirectory Stub.GlobalJsonFileName) """{"test":{"runner":"VSTest"}}"""

    // Act
    let runUnexpectedProcess _ _ = failwith "VSTest configuration should not require a process probe."
    let configuration =
        resolveTestExecutionConfiguration io runUnexpectedProcess (fun _ -> None) projectPath workingDirectory 30

    // Assert
    configuration
    |> TestApp.Assert_Option_Equal
        (Some
            { DotnetTestArguments = []
              TestRunnerArguments = [ "xUnit.StopOnFail=true" ] })
    |> ignore

[<Fact>]
let ``09. MTP on .NET 11 receives the run-level failed-test limit`` () =
    // Arrange
    let ioMock = IoMock.Create() |> IoMock.InitializeProject Stub.TestProjectName Stub.TestProjectContent
    let io = ioMock.InMemoryFileSystem.IO
    let workingDirectory = io.Directory.GetCurrentDirectory()
    let projectPath = ioMock.Project
    let assetsDirectory = io.Path.Combine workingDirectory Stub.TestBuildOutputDirectoryName
    io.Directory.Create assetsDirectory
    io.File.WriteAllText
        (io.Path.Combine assetsDirectory Stub.TestProjectAssetsFileName)
        """{"libraries":{"Microsoft.Testing.Platform/2.4.0":{"type":"package"}}}"""
    io.File.WriteAllText
        (io.Path.Combine workingDirectory Stub.GlobalJsonFileName)
        """{"test":{"runner":"Microsoft.Testing.Platform"}}"""

    // Act
    let mutable sdkArguments = ""
    let getSdkVersion _ (startInfo: ProcessStartInfo) =
        sdkArguments <- startInfo.Arguments
        ProcessExited(0, "11.0.100", "")
    let configuration =
        resolveTestExecutionConfiguration io getSdkVersion (fun _ -> None) projectPath workingDirectory 30

    // Assert
    Assert.Equal("--version", sdkArguments)
    configuration
    |> TestApp.Assert_Option_Equal
        (Some
            { DotnetTestArguments = [ "--maximum-failed-tests"; "1" ]
              TestRunnerArguments = [] })
    |> ignore

[<Fact>]
let ``10. unknown or failed test-runner detection disables fail-fast`` () =
    // Arrange
    let ioMock = IoMock.Create() |> IoMock.InitializeProject Stub.TestProjectName Stub.TestProjectContent
    let io = ioMock.InMemoryFileSystem.IO
    let workingDirectory = io.Directory.GetCurrentDirectory()
    let projectPath = ioMock.Project
    let assetsDirectory = io.Path.Combine workingDirectory Stub.TestBuildOutputDirectoryName
    let globalJsonPath = io.Path.Combine workingDirectory Stub.GlobalJsonFileName
    io.Directory.Create assetsDirectory

    // Act
    io.File.WriteAllText globalJsonPath """{"test":{"runner":"Microsoft.Testing.Platform"}}"""
    let runTimedOutSdkProbe _ _ = ProcessTimedOut("", "")
    let failedSdkConfiguration =
        resolveTestExecutionConfiguration io runTimedOutSdkProbe (fun _ -> None) projectPath workingDirectory 30

    io.File.WriteAllText globalJsonPath """{"test":{"runner":"UnknownRunner"}}"""
    let runUnexpectedProcess _ _ = failwith "Unknown runner configuration should not require a process probe."
    let unknownRunnerConfiguration =
        resolveTestExecutionConfiguration io runUnexpectedProcess (fun _ -> None) projectPath workingDirectory 30

    io.File.WriteAllText globalJsonPath """{"test":{"runner":"VSTest"}}"""
    let vSTestWithoutXunitAdapter =
        resolveTestExecutionConfiguration io runUnexpectedProcess (fun _ -> None) projectPath workingDirectory 30

    io.File.WriteAllText globalJsonPath """{"test":{"runner":"Microsoft.Testing.Platform"}}"""
    io.File.WriteAllText
        (io.Path.Combine assetsDirectory Stub.TestProjectAssetsFileName)
        """{"libraries":{"Microsoft.Testing.Platform/2.3.0":{"type":"package"}}}"""
    let runSupportedSdkProbe _ _ = ProcessExited(0, "11.0.100", "")
    let unsupportedMtpVersion =
        resolveTestExecutionConfiguration io runSupportedSdkProbe (fun _ -> None) projectPath workingDirectory 30

    // Assert
    failedSdkConfiguration |> TestApp.Assert_Option_Equal None |> ignore
    unknownRunnerConfiguration |> TestApp.Assert_Option_Equal None |> ignore
    vSTestWithoutXunitAdapter |> TestApp.Assert_Option_Equal None |> ignore
    unsupportedMtpVersion |> TestApp.Assert_Option_Equal None |> ignore

[<Fact>]
let ``11. .NET 11 runner override selects MTP and unknown overrides use global json`` () =
    // Arrange
    let ioMock = IoMock.Create() |> IoMock.InitializeProject Stub.TestProjectName Stub.TestProjectContent
    let io = ioMock.InMemoryFileSystem.IO
    let workingDirectory = io.Directory.GetCurrentDirectory()
    let projectPath = ioMock.Project
    let assetsDirectory = io.Path.Combine workingDirectory Stub.TestBuildOutputDirectoryName
    io.Directory.Create assetsDirectory
    io.File.WriteAllText
        (io.Path.Combine assetsDirectory Stub.TestProjectAssetsFileName)
        """{"libraries":{"Microsoft.Testing.Platform/2.4.0":{"type":"package"},"xunit.runner.visualstudio/4.0.0":{"type":"package"}}}"""
    io.File.WriteAllText
        (io.Path.Combine workingDirectory Stub.GlobalJsonFileName)
        """{"test":{"runner":"VSTest"}}"""

    // Act
    let runSdkProbe _ _ = ProcessExited(0, "11.0.100", "")
    let getEnvironmentVariable name =
        if name = "DOTNET_TEST_RUNNER" then Some "Microsoft.Testing.Platform" else None
    let mtpOverride =
        resolveTestExecutionConfiguration io runSdkProbe getEnvironmentVariable projectPath workingDirectory 30
    let getUnknownOverride name =
        if name = "DOTNET_TEST_RUNNER" then Some "unknown" else None
    let unknownOverride =
        resolveTestExecutionConfiguration io runSdkProbe getUnknownOverride projectPath workingDirectory 30

    // Assert
    mtpOverride
    |> TestApp.Assert_Option_Equal
        (Some
            { DotnetTestArguments = [ "--maximum-failed-tests"; "1" ]
              TestRunnerArguments = [] })
    |> ignore
    unknownOverride
    |> TestApp.Assert_Option_Equal
        (Some
            { DotnetTestArguments = []
              TestRunnerArguments = [ "xUnit.StopOnFail=true" ] })
    |> ignore

[<Fact>]
let ``12. mutation test command places configured arguments on the correct side of the separator`` () =
    // Arrange
    let ioMock = IoMock.Create() |> IoMock.InitializeProject Stub.TestProjectName Stub.TestProjectContent
    let io = ioMock.InMemoryFileSystem.IO
    let workingDirectory = io.Directory.GetCurrentDirectory()
    let projectPath = ioMock.Project
    let captureArguments configuration =
        let mutable arguments = ""
        let runProcess _ _ _ _ _ (startInfo: ProcessStartInfo) =
            arguments <- startInfo.Arguments
            ProcessExited(0, "", "")

        testMutationWithoutBuild io configuration runProcess projectPath workingDirectory 30 "SABOTA_CUSTOM" 43 43 "Custom" (
            instrumentCreateTimeCollector ())
        |> ignore
        arguments

    let commonArguments = $"test \"{projectPath}\" --no-build --no-restore"
    let vstestConfiguration =
        Some
            { DotnetTestArguments = []
              TestRunnerArguments = [ "xUnit.StopOnFail=true" ] }
    let mtpConfiguration =
        Some
            { DotnetTestArguments = [ "--maximum-failed-tests"; "1" ]
              TestRunnerArguments = [] }

    // Act
    let defaultArguments = captureArguments None
    let vstestArguments = captureArguments vstestConfiguration
    let mtpArguments = captureArguments mtpConfiguration

    // Assert
    Assert.Equal(commonArguments, defaultArguments)
    Assert.Equal($"{commonArguments} -- xUnit.StopOnFail=true", vstestArguments)
    Assert.Equal($"{commonArguments} --maximum-failed-tests 1", mtpArguments)

[<Fact>]
let ``13. worktree global json preserves the configured test runner`` () =
    // Arrange
    let ioMock = IoMock.Create()
    let io = ioMock.InMemoryFileSystem.IO
    let currentDirectory = io.Directory.GetCurrentDirectory()
    let sourceRoot = io.Path.Combine currentDirectory Stub.CopyTestSourceDirectoryName
    let workFolder = io.Path.Combine currentDirectory Stub.CopyTestTargetDirectoryName
    io.Directory.Create sourceRoot
    io.Directory.Create workFolder
    let globalJson = """{"sdk":{"version":"10.0.204"},"test":{"runner":"VSTest"}}"""
    let sourceGlobalJson = io.Path.Combine sourceRoot Stub.GlobalJsonFileName
    io.File.WriteAllText sourceGlobalJson globalJson

    // Act
    copyGlobalJson io sourceRoot workFolder

    // Assert
    let copiedGlobalJson = io.Path.Combine workFolder Stub.GlobalJsonFileName
    Assert.Equal(globalJson, io.File.ReadAllText copiedGlobalJson)

[<Fact>]
let ``14. configured parallelization selects the matching console mode independently of timeout`` () =
    // Arrange
    let originalOutput = Console.Out
    use capturedOutput = new StringWriter()

    let createWorkspaceAndPrintMode parallelization timeoutSeconds message =
        let ioMock = IoMock.Create() |> IoMock.InitializeProject Stub.TestProjectName Stub.TestProjectContent
        let io = ioMock.InMemoryFileSystem.IO
        let solutionRoot = io.Path.Combine (io.Directory.GetCurrentDirectory()) "Solution"
        io.Directory.Create solutionRoot

        let config =
            { ConfigDefaults.Default with
                TestProject = ioMock.Project
                SolutionRoot = solutionRoot
                TimeoutSeconds = timeoutSeconds
                Parallelization = parallelization }

        let target = deriveFileTarget config
        createWorkspace io config target |> ignore
        Sabota.Infrastructure.Console.printMessage ConsoleColor.Cyan message

    // Act
    try
        Console.SetOut capturedOutput
        createWorkspaceAndPrintMode false 120 "Serial console output"
        createWorkspaceAndPrintMode true 1 "Parallel dashboard output"
    finally
        Sabota.Infrastructure.Console.configureOutput false
        Console.SetOut originalOutput

    // Assert
    let output = capturedOutput.ToString()
    Assert.Contains("Serial console output", output)
    Assert.DoesNotContain("Parallel dashboard output", output)

[<Fact>]
let ``15. a timeout cleanup failure is reported only when root process exit cannot be confirmed`` () =
    // Arrange
    let accessDenied = System.ComponentModel.Win32Exception(5, "Access is denied.")
    let mutable rootExitWasChecked = false
    let mutable waitWasCalled = false

    // Act
    let cleanupFailure =
        confirmProcessTermination
            (fun () -> raise accessDenied)
            (fun _ -> waitWasCalled <- true)
            (fun () -> rootExitWasChecked <- true; false)

    let exitedAfterTerminationException =
        confirmProcessTermination
            (fun () -> raise accessDenied)
            (fun _ -> Assert.Fail("A failed termination attempt must not wait on a process that may still be alive."))
            (fun () -> true)

    let diagnostic =
        ProcessCleanupException(
            Some
                { MutationId = 431
                  Category = "Custom" },
            9876,
            30,
            accessDenied)
        |> fun error -> error.Message

    // Assert
    Assert.True(rootExitWasChecked)
    Assert.False(waitWasCalled)
    Assert.Same(accessDenied, cleanupFailure |> Option.get)
    Assert.Null(exitedAfterTerminationException)
    Assert.Contains("Mutation ID: 431", diagnostic)
    Assert.Contains("Category: Custom", diagnostic)
    Assert.Contains("Process ID: 9876", diagnostic)
    Assert.Contains("Timeout: 30 seconds", diagnostic)
    Assert.Contains("Access is denied.", diagnostic)

[<Fact>]
let ``16. process cleanup waits for a bounded period before reporting an unconfirmed exit`` () =
    // Arrange
    let mutable cleanupWaitMilliseconds = 0

    // Act
    let cleanupFailure =
        confirmProcessTermination
            ignore
            (fun waitMilliseconds -> cleanupWaitMilliseconds <- waitMilliseconds)
            (fun () -> false)

    // Assert
    Assert.Equal(5_000, cleanupWaitMilliseconds)
    Assert.Contains("5000 ms cleanup wait", cleanupFailure |> Option.get |> fun error -> error.Message)