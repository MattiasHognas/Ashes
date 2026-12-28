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

let twice n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(file) ->
            let first = (file, n)
            in
                let second = (file, n + 1)
                in
                    match second with
                        | (again, _) -> state(again)

1
|> twice
|> Ashes.IO.print
