module Sabota.Types.ArgsTypes

open Sabota.Types.MutationTypes
open Sabota.Types.AliasTypes

type ParsedArgs = {
    TestProject : FileSystemPath option
    SolutionRoot : FileSystemPath option
    Target : FileTarget option
    Categories : string option
    ConfigPath : FileSystemPath option
}

type ParseResult =
    | Ok of ParsedArgs
    | Init of ParsedArgs
    | Help
    | Version
    | Error of string