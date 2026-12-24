// expect: 300 closes 300 open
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

let recursive total numbers sum =
    match numbers with
        | [] -> sum
        | number :: rest -> total(rest)(sum + number)

// Every worker is handed the same file; one of them closes it.
let closes (n: Int) =
    match Ashes.IO.File.open(path) with
        | Error(message) -> Ashes.IO.panic(message)
        | Ok(file) ->
            total(Ashes.Task.Parallel.map(given (k: Int) -> shut(file) + k - k)([1, 2, 3, 4, 5, 6, 7, 8]))(0)

let opensBehind (n: Int) =
    match Ashes.IO.File.open(path) with
        | Error(message) -> Ashes.IO.panic(message)
        | Ok(file) -> state(file) * shut(file)

let recursive rounds n closed open =
    if n == 0
    then Ashes.Text.fromInt(closed) + " closes " + Ashes.Text.fromInt(open) + " open"
    else rounds(n - 1)(closed + closes(n))(open + opensBehind(n))

0
|> rounds(300)(0)
|> Ashes.IO.print
