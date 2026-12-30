module Sabota.Model.Conversions

open Sabota.Types.FilesTypes
open Sabota.Types.WorkspaceTypes

let mutationOutcomeFromRunnerOutcome (survivorInterpretation: string) (testOutcome: RunnerOutcome) : MutationOutcome =
    match testOutcome with
    | OutcomeBuildFailed ->
        {
            Status = MutationStatus.BuildFailed
            Interpretation = "Build failed."
        }
    | OutcomeTestsFailed ->
        {
            Status = MutationStatus.Killed
            Interpretation = "Tests detected the behavioural change."
        }
    | OutcomeTestsPassed ->
        {
            Status = MutationStatus.Survived
            Interpretation = survivorInterpretation
        }
    | OutcomeTestsTimedOut ->
        {
            Status = MutationStatus.TimedOut
            Interpretation = "Test execution timed out."
        }
    | OutcomeBuildTimedOut ->
        {
            Status = MutationStatus.TimedOut
            Interpretation = "Build execution timed out."
        }
