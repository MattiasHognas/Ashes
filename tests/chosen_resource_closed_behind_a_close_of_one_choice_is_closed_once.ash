// expect-compile-error: ASH007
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

let both n =
    match (Ashes.IO.File.open(path), Ashes.IO.File.open(path)) with
        | (Ok(first), Ok(second)) ->
            let chosen =
                if n > 3
                then first
                else second
            in
                match Ashes.IO.File.close(first) with
                    | Error(_) -> 0
                    | Ok(_) ->
                        match Ashes.IO.File.close(chosen) with
                            | Ok(_) -> 1
                            | Error(_) -> 0
        | _ -> 0

1
|> both
|> Ashes.IO.print
