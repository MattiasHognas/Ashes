// expect: e|ab!|zz-e|x-e|4.5|2
// A `Result(Str, Int)` a program builds by matching an owned result and rebuilding `Error(e)`
// owns the matched text, so dropping the cell with its error unread releases that text. A text
// read out of such a cell, or out of a parse result, stays alive after the cell is dropped and
// other strings are built, and parse results with static error text drop as before.
import Ashes.Text
let recursive find n dir =
    if n == 0
    then
        if dir == "ab"
        then Error(dir + "!")
        else Ok(dir)
    else find(n - 1)(dir + "x")

let measured (start: Str) =
    match find(0)(start) with
        | Ok(root) ->
            root
            |> Ashes.Text.byteLength
            |> Ok
        | Error(e) -> Error(e)

let kept (start: Str) =
    (let result = measured(start)
    in
        match result with
            | Ok(_) -> "ok"
            | Error(text) -> text)

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive count xs =
    match xs with
        | [] -> 0
        | _ :: rest -> 1 + count(rest)

let unread =
    match measured("ab") with
        | Ok(_) -> "o"
        | Error(_) -> "e"

let text = kept("ab")

let filler =
    []
    |> noise(1000)
    |> count

let parsedText =
    match Ashes.Text.parseInt("zz") with
        | Ok(_) -> "ok"
        | Error(_) -> "zz-e"

let parsedFloat =
    match Ashes.Text.parseFloat("x") with
        | Ok(_) -> "ok"
        | Error(_) -> "x-e"

let good =
    match Ashes.Text.parseFloat("4.5") with
        | Ok(value) -> Ashes.Text.fromFloat(value)
        | Error(message) -> message

let short =
    match measured("cd") with
        | Ok(n) -> Ashes.Text.fromInt(n + filler - filler)
        | Error(message) -> message

Ashes.IO.print(unread + "|" + text + "|" + parsedText + "|" + parsedFloat + "|" + good + "|" + short)
