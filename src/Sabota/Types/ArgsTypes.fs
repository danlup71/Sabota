module Sabota.ArgsTypes

open Sabota.MutationTypes

type ParsedArgs = {
    TestProject : string option
    SolutionRoot : string option
    Target : FileTarget option
    Categories : string option
    ConfigPath : string option
}

type ParseResult =
    | Ok of ParsedArgs
    | Init of ParsedArgs
    | Help
    | Version
    | Error of string