// expect: 1200 1200 1200 1200 1200 closed
// file: later_member_holder_input.txt = abcd
// A member of a recursive group calls one written after it, which takes a file out of a value and
// returns a function over it. The caller is lowered first and did not know that the call returns a
// function it could own, so the function, the cell that closes the file and the open file were left
// behind on every call. It asks for the function now: bound and called, two of them at a time, handed
// on to another function, over a second parameter, and from a member that opens the file itself. A
// form that left its files open would still hold descriptor 40, which Linux shows under
// /proc/self/fd.
let name = "later_member_holder_input.txt"

let read fh n =
    match Ashes.IO.File.readChunk(fh)(n) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let recursive bound n =
    if n == 0
    then 0
    else
        let f =
            name
            |> Ashes.IO.File.open
            |> holdBound
        in f(1) + f(1) + bound(n - 1)
and holdBound r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x)
        | Error(_e) ->
            given (x) -> -5000000

let recursive twice n =
    if n == 0
    then 0
    else
        let f =
            name
            |> Ashes.IO.File.open
            |> holdTwice
        in
            let g =
                name
                |> Ashes.IO.File.open
                |> holdTwice
            in f(1) + g(1) + twice(n - 1)
and holdTwice r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x)
        | Error(_e) ->
            given (x) -> -5000000

let apply f = f(1) + f(1)

let recursive handed n =
    if n == 0
    then 0
    else
        apply(name
        |> Ashes.IO.File.open
        |> holdHanded) + handed(n - 1)
and holdHanded r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x)
        | Error(_e) ->
            given (x) -> -5000000

let recursive beside n =
    if n == 0
    then 0
    else
        let f =
            name
            |> Ashes.IO.File.open
            |> holdBeside(n - n)
        in f(1) + f(1) + beside(n - 1)
and holdBeside k r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x) + k
        | Error(_e) ->
            given (x) -> -5000000

let recursive opened n =
    if n == 0
    then 0
    else
        let f = openHere(n)
        in f(1) + f(1) + opened(n - 1)
and openHere k =
    match Ashes.IO.File.open(name) with
        | Ok(fh) ->
            given (x) -> read(fh)(x) + k - k
        | Error(_e) ->
            given (x) -> -5000000

let recursive rounds step n acc =
    if n == 0
    then acc
    else rounds(step)(n - 1)(acc + step(2))

let sums = [rounds(bound)(300)(0), rounds(twice)(300)(0), rounds(handed)(300)(0), rounds(beside)(300)(0), rounds(opened)(300)(0)]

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
