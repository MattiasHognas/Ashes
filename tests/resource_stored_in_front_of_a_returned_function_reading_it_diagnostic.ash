// expect-compile-error: ASH008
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

let reader start =
    match Ashes.IO.File.open(path) with
        | Error(_) ->
            given (n) -> start
        | Ok(file) ->
            let kept = (file, start)
            in
                given (n) -> state(file) + n

let read = reader(1)

2
|> read
|> Ashes.IO.print
