// expect: 180 40 closed
// file: async_holder_input.txt = abcd
// A function holding a file is handed to an async body, which applies it after a suspension; the
// round reads the file once more after the task ran. The file is closed once, when the round's
// option is gone, and 60 rounds leave no descriptor open. A file bound inside an async body is not
// followed: its 20 files stay open and are read correctly.
let hold v =
    match Ashes.IO.File.open("async_holder_input.txt") with
        | Error(_e) ->
            given (x) -> -1000000
        | Ok(fh) ->
            given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000

let later f =
    async(match await Ashes.Task.sleep(1) with
        | Ok(_u) -> f(1) + f(1)
        | Error(_e) -> -1000000)

let round v =
    (let p =
        v
        |> hold
        |> Some
    in
        match p with
            | None -> -1000000
            | Some(f) ->
                match f
                |> later
                |> Ashes.Task.run with
                    | Ok(n) -> n + f(1)
                    | Error(_e) -> -1000000)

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

let inside v =
    async(match Ashes.IO.File.open("async_holder_input.txt") with
        | Error(_e) -> -1000000
        | Ok(fh) ->
            let f =
                given (x) ->
                    match Ashes.IO.File.readChunk(fh)(x) with
                        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                        | Error(_e) -> -1000000
            in
                match await Ashes.Task.sleep(1) with
                    | Ok(_u) -> f(1) + f(1)
                    | Error(_e) -> -1000000)

let recursive insideRounds n acc =
    if n == 0
    then acc
    else
        match n
        |> inside
        |> Ashes.Task.run with
            | Ok(k) -> insideRounds(n - 1)(acc + k)
            | Error(_e) -> insideRounds(n - 1)(acc - 1000000)

Ashes.IO.print(Ashes.Text.fromInt(sum) + " " + Ashes.Text.fromInt(insideRounds(20)(0)) + " " + leftOpen)
