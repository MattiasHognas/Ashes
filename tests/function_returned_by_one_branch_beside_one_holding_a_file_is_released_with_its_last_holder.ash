// expect: file 2000, name 4000
import Ashes.IO
import Ashes.IO.File
let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> "file"
        | Error(_) -> "none"

let name (n: Int) = "name"

let pick n =
    match Ashes.IO.File.open("/dev/null") with
        | Error(message) ->
            given (u: Int) -> message
        | Ok(file) ->
            if n % 3 == 0
            then
                given (u: Int) -> state(file)
            else
                given (u: Int) -> name(u)

let one n =
    (let reader = pick(n)
    in reader(1))

let recursive rounds n files names =
    if n == 0
    then "file " + Ashes.Text.fromInt(files) + ", name " + Ashes.Text.fromInt(names)
    else
        if one(n) == "file"
        then rounds(n - 1)(files + 1)(names)
        else rounds(n - 1)(files)(names + 1)

0
|> rounds(6000)(0)
|> Ashes.IO.print
