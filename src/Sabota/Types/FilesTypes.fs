module Sabota.Types.FilesTypes

open Sabota.Types.CompilerDiagnosticsTypes
open Sabota.Types.AliasTypes

type RunnerOutcome =
    | OutcomeTestsPassed
    | OutcomeTestsFailed
    | OutcomeBuildFailed
    | OutcomeTestsTimedOut
    | OutcomeBuildTimedOut

type TestExecutionConfiguration =
    { DotnetTestArguments: string list
      TestRunnerArguments: string list }

type ProcessExecutionOutcome =
    | ProcessExited of int * string * string
    | ProcessTimedOut of string * string

type ProcessCleanupContext =
    { MutationId: MutationId
      Category: CategoryName }

type RunnerBatchResult =
    { Failure: RunnerOutcome option
      StandardOutput: string
      StandardError: string
      Diagnostics: CompilerDiagnostic list }
    
type TestRunner =
    | VSTest
    | MicrosoftTestingPlatform    