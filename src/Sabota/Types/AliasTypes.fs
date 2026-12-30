module Sabota.Types.AliasTypes

type Count = int

module Count =
    let create (value: int) : Count =
        if value < 0 then
            invalidArg (nameof value) "Count cannot be negative."

        value

type FileSystemPath = string
type SourceCode = string
type CodeFragment = string
/// Can be both SourceCode or CodeFragment
type SourceText = string 
type CategoryName = string 
type Operator = string
type MutationId = int
type ActivationId = int
type ActivationVariable = string
