// expect: open 3000 again
import Ashes.IO
import Ashes.IO.File
let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> "open"
        | Error(_) -> "closed"

let listed path =
    match Ashes.IO.File.open(path) with
        | Error(_) -> []
        | Ok(file) -> [file]

// Closed once a round, or 3,000 rounds would run out of files.
let recursive rounds n count =
    if n == 0
    then count
    else
        match listed("/dev/null") with
            | file :: _ ->
                rounds(n - 1)(if state(file) == "open"
                then count + 1
                else count)
            | [] -> count

let first files =
    match files with
        | file :: _ -> state(file)
        | [] -> "none"

// A literal passed to a function that only reads leaves the file with its binding.
let borrowed path =
    match Ashes.IO.File.open(path) with
        | Error(_) -> "none"
        | Ok(file) ->
            if first([file]) == "open"
            then
                if state(file) == "open"
                then "again"
                else "closed"
            else "closed first"

let opened =
    match listed("/dev/null") with
        | file :: _ -> state(file)
        | [] -> "none"

Ashes.IO.print(opened + " " + Ashes.Text.fromInt(rounds(3000)(0)) + " " + borrowed("/dev/null"))
