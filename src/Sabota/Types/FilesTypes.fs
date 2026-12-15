module Sabota.FilesTypes

open Sabota.CompilerDiagnosticsTypes

type TestRunnerOutcome =
    | TestsPassed
    | TestsFailed
    | BuildFailed
    | TestsTimedOut
    | BuildTimedOut

type ProcessExecutionOutcome =
    | ProcessExited of int * string * string
    | ProcessTimedOut of string * string

type MutationBatchBuildResult =
    { Failure: TestRunnerOutcome option
      StandardOutput: string
      StandardError: string
      Diagnostics: CompilerDiagnostic list }