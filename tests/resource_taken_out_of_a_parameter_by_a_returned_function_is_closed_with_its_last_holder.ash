// expect: 600 600 600 600 600 300 closed 2 2
// file: handed_over_holder_input.txt = abcd
// A function takes a file out of its parameter and returns a function over it. Where each call hands
// a file just opened over, the returned function is its holder: the file is closed with the
// function's last holder, whether the parameter is annotated or not. Before, the file stayed open
// without the annotation. A value handed over twice has no one last holder: with the annotation the
// first function closed the file under the second one, which read a closed file and closed it again;
// the file stays open to the end instead, and every read succeeds. A form that left its files open
// would still hold descriptor 40, which Linux shows under /proc/self/fd.
let name = "handed_over_holder_input.txt"

let read fh n =
    match Ashes.IO.File.readChunk(fh)(n) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let hold r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x)
        | Error(_e) ->
            given (x) -> -5000000

let holdAnnotated (r: Result(Str, FileHandle)) =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x)
        | Error(_e) ->
            given (x) -> -5000000

let holdBeside (k: Int) r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x) + k
        | Error(_e) ->
            given (x) -> -5000000

let holdPiped r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x)
        | Error(_e) ->
            given (x) -> -5000000

let holdUnused r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x)
        | Error(_e) ->
            given (x) -> -5000000

let holdTwice r =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x)
        | Error(_e) ->
            given (x) -> -5000000

let holdTwiceAnnotated (r: Result(Str, FileHandle)) =
    match r with
        | Ok(fh) ->
            given (x) -> read(fh)(x)
        | Error(_e) ->
            given (x) -> -5000000

let direct v =
    (let f =
        name
        |> Ashes.IO.File.open
        |> hold
    in f(1) + f(1))

let annotated v =
    (let f =
        name
        |> Ashes.IO.File.open
        |> holdAnnotated
    in f(1) + f(1))

let named v =
    (let r = Ashes.IO.File.open(name)
    in
        let f = hold(r)
        in f(1) + f(1))

let beside v =
    (let f =
        name
        |> Ashes.IO.File.open
        |> holdBeside(v - v)
    in f(1) + f(1))

let piped v =
    (let f =
        name
        |> Ashes.IO.File.open
        |> holdPiped
    in f(1) + f(1))

let unused v =
    (let f =
        name
        |> Ashes.IO.File.open
        |> holdUnused
    in 1)

let twice v =
    (let r = Ashes.IO.File.open(name)
    in
        let a =
            let f = holdTwice(r)
            in f(1)
        in
            let g = holdTwice(r)
            in a + g(1))

let twiceAnnotated v =
    (let r = Ashes.IO.File.open(name)
    in
        let a =
            let f = holdTwiceAnnotated(r)
            in f(1)
        in
            let g = holdTwiceAnnotated(r)
            in a + g(1))

let recursive rounds step n acc =
    if n == 0
    then acc
    else rounds(step)(n - 1)(acc + step(n))

let sums = [rounds(direct)(300)(0), rounds(annotated)(300)(0), rounds(named)(300)(0), rounds(beside)(300)(0), rounds(piped)(300)(0), rounds(unused)(300)(0)]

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

Ashes.IO.print(line(sums)("") + leftOpen + " " + Ashes.Text.fromInt(twice(1)) + " " + Ashes.Text.fromInt(twiceAnnotated(1)))
