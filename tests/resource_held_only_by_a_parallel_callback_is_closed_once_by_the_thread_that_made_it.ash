// expect: 480 closed
// file: callback_holder_input.txt = abcd
// The callback handed to parallel workers is the only holder of a function over a file: the workers
// borrow the callback, and the thread that made it releases it after them, which closes the file
// once. No worker closes it, and 60 rounds leave no descriptor open.
let hold v =
    match Ashes.IO.File.open("callback_holder_input.txt") with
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

let callback f =
    given (n) -> count([f, f]) + n - n

let round v =
    total(Ashes.Task.Parallel.map(v
    |> hold
    |> callback)([1, 2, 3, 4, 5, 6, 7, 8]))(0)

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
