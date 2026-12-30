module Sabota.Types.ConfigDtoTypes

open System
open System.Collections.Generic
open Sabota.Types.AliasTypes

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
    TestProject : FileSystemPath
    SolutionRoot : FileSystemPath
    Timeout : int
    Parallelization : Nullable<bool>
    Cores : Nullable<int>
    File : string
    Directory : string
    Categories : Dictionary<string, bool>
    CustomMutations : CustomMutationDto array
}