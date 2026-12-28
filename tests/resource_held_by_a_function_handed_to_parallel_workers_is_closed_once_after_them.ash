// expect: 600 closed
// file: worker_holder_input.txt = abcd
// A function holding a file is handed to parallel workers, which keep it in a list each and cannot
// apply it. The round that made it reads the file after the workers are done, so no worker may
// close it; it is closed once, when the round's option is gone, and 60 rounds leave no descriptor
// open.
let hold v =
    match Ashes.IO.File.open("worker_holder_input.txt") with
        | Error(_e) ->
            given (x) -> -1000000
        | Ok(fh) ->
            given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let count fs =
    match fs with
        | _f :: _ -> 1
        | [] -> 0

let round v =
    (let p =
        v
        |> hold
        |> Some
    in
        match p with
            | None -> -1000000
            | Some(shared) ->
                let held =
                    total(Ashes.Task.Parallel.map(given (n) -> count([shared, shared]) + n - n)([1, 2, 3, 4, 5, 6, 7, 8]))(0)
                in held + shared(1) + shared(1))

let recursive rounds n acc =
    if n == 0
    then acc
    else rounds(n - 1)(acc + round(n))

let sum = rounds(60)(0)

let leftOpen =
    match Ashes.IO.File.exists("/proc/self/fd/40") with
        | Ok(found) ->
            if found
            then "open"
            else "closed"
        | Error(_e) -> "closed"

Ashes.IO.print(Ashes.Text.fromInt(sum) + " " + leftOpen)
