// expect: 300 150450 600 300 600 closed
// file: result_let_input.txt = abcd
// A file bound by `let?` had no owner and stayed open to the end of the program. It is closed as
// the match the `let?` abbreviates closes it: at the end of the body, also when a later `let?` of
// the chain fails, not when the body closed it or returns it, and with the last holder of a
// function that captured it. Each form opens 300 files or more; a form that left them open would
// still hold descriptor 40, which Linux shows under /proc/self/fd.
let read fh =
    match Ashes.IO.File.readChunk(fh)(1) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let plain v =
    (let? fh = Ashes.IO.File.open("result_let_input.txt")
    in
        fh
        |> read
        |> Ok)

let chain name =
    (let? a = Ashes.IO.File.open("result_let_input.txt")
    in
        let? b = Ashes.IO.File.open("result_let_input.txt")
        in
            let? c = Ashes.IO.File.open(name)
            in Ok(read(a) + read(b) + read(c)))

let returned v =
    (let? fh = Ashes.IO.File.open("result_let_input.txt")
    in Ok(fh))

let closedInBody v =
    (let? fh = Ashes.IO.File.open("result_let_input.txt")
    in
        match Ashes.IO.File.readChunk(fh)(1) with
            | Error(e) -> Error(e)
            | Ok(chunk) ->
                match Ashes.IO.File.close(fh) with
                    | Ok(_u) ->
                        chunk
                        |> Ashes.Text.byteLength
                        |> Ok
                    | Error(e) -> Error(e))

let captured v =
    (let? fh = Ashes.IO.File.open("result_let_input.txt")
    in
        Ok(given (x) -> read(fh) + x - x))

let recursive plains n acc =
    if n == 0
    then acc
    else
        match plain(n) with
            | Ok(k) -> plains(n - 1)(acc + k)
            | Error(_e) -> plains(n - 1)(acc - 5000000)

let recursive chains n acc =
    if n == 0
    then acc
    else
        match chain(if n % 2 == 0
        then "result_let_input.txt"
        else "result_let_missing.txt") with
            | Ok(k) -> chains(n - 1)(acc + k)
            | Error(_e) -> chains(n - 1)(acc + 1000)

let recursive returns n acc =
    if n == 0
    then acc
    else
        match returned(n) with
            | Ok(fh) -> returns(n - 1)(acc + read(fh) + read(fh))
            | Error(_e) -> returns(n - 1)(acc - 5000000)

let recursive closes n acc =
    if n == 0
    then acc
    else
        match closedInBody(n) with
            | Ok(k) -> closes(n - 1)(acc + k)
            | Error(_e) -> closes(n - 1)(acc - 5000000)

let recursive captures n acc =
    if n == 0
    then acc
    else
        match captured(n) with
            | Ok(f) -> captures(n - 1)(acc + f(1) + f(1))
            | Error(_e) -> captures(n - 1)(acc - 5000000)

let sums = [plains(300)(0), chains(300)(0), returns(300)(0), closes(300)(0), captures(300)(0)]

let leftOpen =
    match Ashes.IO.File.exists("/proc/self/fd/40") with
        | Ok(found) ->
            if found
            then "open"
            else "closed"
        | Error(_e) -> "closed"

let recursive line xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> line(rest)(acc + Ashes.Text.fromInt(x) + " ")

Ashes.IO.print(line(sums)("") + leftOpen)
