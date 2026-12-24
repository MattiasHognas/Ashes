// expect: 600 1200 1500 600 1200 900 closed
// file: settled_behind_holder_input.txt = abcd
// A function takes a file out of a value and returns a function over the file and another parameter,
// whose type follows only from what the returned function does with it. The types a function captures
// decide where it is placed, so it was left in the region: the file stayed open, and the cell that
// closes it stayed live in every round. The capture has its type before the function is placed: a
// number, a text, a list, a value read by a function inside the function, a file opened where it is
// matched, and a parameter used at two types. A form that left its files open would still hold
// descriptor 40, which Linux shows under /proc/self/fd.
let name = "settled_behind_holder_input.txt"

let read fh n =
    match Ashes.IO.File.readChunk(fh)(n) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let recursive sumOf xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> sumOf(rest)(acc + x)

let holdNumber k r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x) + k
        | Error(_e) ->
            given (x) -> -5000000

let holdText t r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x) + Ashes.Text.byteLength(t)
        | Error(_e) ->
            given (x) -> -5000000

let holdList xs r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x) + sumOf(xs)(0)
        | Error(_e) ->
            given (x) -> -5000000

let holdInner k r =
    match r with
        | Ok(fh) ->
            given (x) ->
                given (y) -> read(fh)(x) + y + k
        | Error(_e) ->
            given (x) ->
                given (y) -> -5000000

let openBeside k =
    match Ashes.IO.File.open(name) with
        | Ok(fh) ->
            given (x) -> read(fh)(x) + k
        | Error(_e) ->
            given (x) -> -5000000

let holdAny a r =
    match r with
        | Ok(fh) ->
            given (x) ->
                let kept = [a]
                in
                    match kept with
                        | _one :: _none -> read(fh)(x)
                        | [] -> -5000000
        | Error(_e) ->
            given (x) -> -5000000

let number v =
    (let f =
        name
        |> Ashes.IO.File.open
        |> holdNumber(v - v)
    in f(1) + f(1))

let text v =
    (let f =
        name
        |> Ashes.IO.File.open
        |> holdText(Ashes.Text.fromInt(v - v + 7))
    in f(1) + f(1))

let list v =
    (let f =
        name
        |> Ashes.IO.File.open
        |> holdList([v - v, 1])
    in f(1) + f(2))

let inner v =
    (let f =
        name
        |> Ashes.IO.File.open
        |> holdInner(v - v)
    in f(1)(0) + f(1)(0))

let opened v =
    (let f = openBeside(v - v + 1)
    in f(1) + f(1))

let any v =
    (let f =
        name
        |> Ashes.IO.File.open
        |> holdAny(v)
    in
        let g =
            name
            |> Ashes.IO.File.open
            |> holdAny(Ashes.Text.fromInt(v))
        in f(1) + g(2))

let recursive rounds step n acc =
    if n == 0
    then acc
    else rounds(step)(n - 1)(acc + step(n))

let sums = [rounds(number)(300)(0), rounds(text)(300)(0), rounds(list)(300)(0), rounds(inner)(300)(0), rounds(opened)(300)(0), rounds(any)(300)(0)]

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
