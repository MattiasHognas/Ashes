// expect: shut left open
import Ashes.IO
import Ashes.IO.File
let shut file =
    match Ashes.IO.File.close(file) with
        | Ok(_) -> "shut"
        | Error(m) -> m

let pick n =
    match Ashes.IO.File.open("/dev/null") with
        | Error(m) -> Error(m)
        | Ok(file) ->
            if n < 1
            then
                let text = shut(file)
                in Error(text)
            else
                if n < 2
                then Error("left")
                else Ok(file)

let state n =
    match pick(n) with
        | Error(m) -> m
        | Ok(file) ->
            match Ashes.IO.File.readChunk(file)(1) with
                | Ok(_) -> "open"
                | Error(_) -> "closed"

Ashes.IO.print(state(0) + " " + state(1) + " " + state(2))
