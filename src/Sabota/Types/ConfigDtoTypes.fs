module Sabota.ConfigDtoTypes

open System.Collections.Generic
open Sabota.MutationTypes

[<CLIMutable>]
type CustomMutationDto = {
    Enabled : bool
    Original : string
    Replacement : string
    Description : string
    SurvivorInterpretation : string
}

[<CLIMutable>]
type SabotaConfig = {
    TestProject : string
    SolutionRoot : string
    Timeout : int
    File : string
    Directory : string
    Categories : Dictionary<string, bool>
    CustomMutations : CustomMutationDto array
}