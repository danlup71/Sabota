module Sabota.SyntaxOperator

open FSharp.Compiler.Symbols
open FSharp.Compiler.Text

let private numericTypeNames =
    set [
        "byte"; "sbyte"; "int16"; "uint16"; "int"; "int32"; "uint32"; "int64"; "uint64"
        "float32"; "float"; "decimal"; "nativeint"; "unativeint"; "bigint"
        "System.Byte"; "System.SByte"; "System.Int16"; "System.UInt16"; "System.Int32"
        "System.UInt32"; "System.Int64"; "System.UInt64"; "System.Single"; "System.Double"
        "System.Decimal"; "System.IntPtr"; "System.UIntPtr"; "System.Numerics.BigInteger"
    ]

let private isNumericType (fsharpType: FSharpType) =
    let hasNumericDefinition (candidateType: FSharpType) =
        candidateType.HasTypeDefinition
        && (numericTypeNames.Contains(candidateType.TypeDefinition.DisplayName)
            || (try numericTypeNames.Contains(candidateType.TypeDefinition.FullName) with :? System.InvalidOperationException -> false))

    hasNumericDefinition fsharpType
    || (fsharpType.IsAbbreviation && hasNumericDefinition fsharpType.AbbreviatedType)

let internal isArithmeticType (fsharpType: FSharpType) =
    fsharpType.IsGenericParameter || isNumericType fsharpType

let internal arithmeticOperatorNames =
    set [
        "op_Addition"; "op_Subtraction"; "op_Multiply"; "op_Division"; "op_Divide"
        "(+)"; "(-)"; "(*)"; "(/)"; "+"; "-"; "*"; "/"
    ]

let internal operatorNameAlternatives names =
    let name = List.last names
    let alternative =
        match name with
        | "op_Addition" -> "+"
        | "op_Subtraction" -> "-"
        | "op_Multiply" -> "*"
        | "op_Division" | "op_Divide" -> "/"
        | "+" -> "op_Addition"
        | "-" -> "op_Subtraction"
        | "*" -> "op_Multiply"
        | "/" -> "op_Division"
        | _ -> name

    [ names; [ alternative ] ] |> List.distinct

let internal isComparisonOperator (names: string list) =
    match names with
    | [ "op_Equality" ] | _ :: [ "op_Equality" ] | [ "=" ]
    | [ "op_Inequality" ] | _ :: [ "op_Inequality" ] | [ "<>" ]
    | [ "op_GreaterThan" ] | _ :: [ "op_GreaterThan" ] | [ ">" ]
    | [ "op_GreaterThanOrEqual" ] | _ :: [ "op_GreaterThanOrEqual" ] | [ ">=" ]
    | [ "op_LessThan" ] | _ :: [ "op_LessThan" ] | [ "<" ]
    | [ "op_LessThanOrEqual" ] | _ :: [ "op_LessThanOrEqual" ] | [ "<=" ] -> true
    | _ -> false

let internal isArithmeticOperator names =
    match names with
    | [ "op_Addition" ] | _ :: [ "op_Addition" ] | [ "+" ]
    | [ "op_Subtraction" ] | _ :: [ "op_Subtraction" ] | [ "-" ]
    | [ "op_Multiply" ] | _ :: [ "op_Multiply" ] | [ "*" ]
    | [ "op_Divide" ] | _ :: [ "op_Divide" ]
    | [ "op_Division" ] | _ :: [ "op_Division" ] | [ "/" ] -> true
    | _ -> false

let internal isConditionalOperator names =
    match names with
    | [ "op_BooleanAnd" ] | _ :: [ "op_BooleanAnd" ] | [ "&&" ]
    | [ "op_BooleanOr" ] | _ :: [ "op_BooleanOr" ] | [ "||" ] -> true
    | _ -> false

let internal positionIsBefore (line, column) (otherLine, otherColumn) =
    line < otherLine || (line = otherLine && column < otherColumn)

let internal rangesOverlap (first: range) (second: range) =
    positionIsBefore (first.StartLine, first.StartColumn) (second.EndLine, second.EndColumn)
    && positionIsBefore (second.StartLine, second.StartColumn) (first.EndLine, first.EndColumn)