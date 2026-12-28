// A loop hands a freshly opened file to the closure it returns each round: on even rounds the
// closure keeps the handle alive and reads through it, on odd rounds the file is closed first
// and the closure carries only the result. Every round's file is closed by the time the round
// ends, and the counted copy of the returned closure shares the handle word — a scalar that is
// never a counted cell — instead of taking a reference on it.
// expect: 6000
import Ashes.IO
import Ashes.IO.File
let path = "/dev/null"

let shut file =
    match Ashes.IO.File.close(file) with
        | Ok(_) -> 1
        | Error(_) -> 0

let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

let held n =
    match Ashes.IO.File.open(path) with
        | Error(_) ->
            given (u: Int) -> 0
        | Ok(file) ->
            if n % 2 == 0
            then
                given (u: Int) -> state(file)
            else
                let closed = shut(file)
                in
                    given (u: Int) -> closed

let ifBranch n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(file) ->
            if n == 1
            then shut(file)
            else state(file)

let recursive rounds n count =
    if n == 0
    then count
    else
        let hold = held(n)
        in rounds(n - 1)(count + ifBranch(n) + hold(1))

0
|> rounds(3000)
|> Ashes.Text.fromInt
|> Ashes.IO.print
