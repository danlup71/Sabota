module Sabota.Console

open System

let printColor (color: ConsoleColor) text =
    Console.ForegroundColor <- color
    let result = printfn text
    Console.ResetColor()
    result
    
let write (color: ConsoleColor) (text: string) =
    Console.ForegroundColor <- color
    Console.Write text
    Console.ResetColor()
    
let stdWrite (text: string) =
    Console.Write text
 
let stdPrint text =
    printfn text

let mutable private previousProgressLineLength = 0

let printProgressLine (overwrite: bool) (prefix: string) (color: ConsoleColor) (label: string) (suffix: string) =
    if overwrite then
        Console.Write "\r"
        stdWrite prefix
        write color label
        stdWrite suffix

        let lineLength = prefix.Length + label.Length + suffix.Length
        if previousProgressLineLength > lineLength then
            Console.Write(String(' ', previousProgressLineLength - lineLength))
        previousProgressLineLength <- lineLength
    else
        previousProgressLineLength <- 0
        stdWrite prefix
        write color label
        stdWrite suffix
        Console.WriteLine()

let finishProgressLine (overwrite: bool) =
    if overwrite && previousProgressLineLength > 0 then
        Console.WriteLine()
        previousProgressLineLength <- 0

let estdPrint text =
    eprintfn text
    
(*    
My suggestion

1. Overall progress

Completed mutations / total
KILLED, SURVIVED, BUILD FAILED, TIMED OUT
Overall elapsed time and ETA

2. Category progress

One line per active category, showing:

Building: current category if bulding
File currently being processed: category / mutation
Progress bar percentage filled ( [#index / total] number in the middle )
Total [ x: build failed  y:killed j:survivor z:timeOut] 
Overall elapsed time and ETA


One important architectural decision
Workers should never write directly to the console.

Instead:

Workers update their progress state.
One console renderer reads that state.
Only the renderer writes to the terminal.

That avoids interleaved output and keeps reporting independent of execution.

I'd also support two modes:

Interactive terminal: fixed lines, refreshed in place.
Redirected output / CI: ordinary log lines without cursor manipulation.

.NET provides Console.IsOutputRedirected to distinguish redirected output.

About the refresh

I'd suggest:

Refresh around 4 times per second.
Update the current file or mutation description only when it changes.
Keep the final summary permanently visible when execution finishes.    *)