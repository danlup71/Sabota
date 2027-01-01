module Sabota.Types.MultiError





type MultiError =
    | GenericError of string
    | ProcessCleanupFailed of string
    | ParseError of string
    | MissingTestProject of string
    | MissingSolutionRoot of string
    | ValidationError of string
