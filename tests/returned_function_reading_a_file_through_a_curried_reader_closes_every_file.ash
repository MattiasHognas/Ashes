// file: curried_reader_held_input.txt = 0123456789
// expect: 600 1200 closed
// A returned function that reads the file it holds through a reader of two arguments, and hands what
// it read to a function it was given. The reader is only ever called there, one argument at a time,
// so the function the first argument makes is never a value of its own. Each file is closed when the
// function holding it is gone. A form that left its files open would still hold descriptor 40, which
// Linux shows under /proc/self/fd.
let name = "curried_reader_held_input.txt"

let read fh n =
    match Ashes.IO.File.readChunk(fh)(n) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let holdFun k r =
    match r with
        | Ok(fh) ->
            given (x) ->
                x
                |> read(fh)
                |> k
        | Error(_e) ->
            given (x) -> -5000000

let beside v =
    (let f =
        name
        |> Ashes.IO.File.open
        |> holdFun(given (z) -> z + v - v)
    in f(1) + f(1))

let labelled v =
    (let label = "v" + Ashes.Text.fromInt(v)
    in
        let f =
            name
            |> Ashes.IO.File.open
            |> holdFun(given (z) -> z + Ashes.Text.byteLength(label) - Ashes.Text.byteLength(label))
        in f(1) + f(3))

let recursive rounds step n acc =
    if n == 0
    then acc
    else rounds(step)(n - 1)(acc + step(n))

let sums = [rounds(beside)(300)(0), rounds(labelled)(300)(0)]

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
