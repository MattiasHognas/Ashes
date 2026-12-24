// expect: 5300 600 5600 1800 a1b1a2b2 closed
// file: summed_functions_input.txt = abcd
// A generic function walks a list of functions, and its second stage captures the list, whose
// element type stays open. The functions' type was then refused to counted data in the whole
// program, although every function in it can be copied completely: a function held by another one
// stored twice in a list was left behind on every call, with what it holds. Here over a text and over
// a file, beside a loop that replaces a function by one over it, one that hands the last function on,
// and the same generic function over functions returning text. A form that left its files open would
// still hold descriptor 40, which Linux shows under /proc/self/fd.
let read fh =
    match Ashes.IO.File.readChunk(fh)(1) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let holdText v =
    (let t = Ashes.Text.fromInt(v + 1000) + "abc"
    in
        given (x) -> Ashes.Text.byteLength(t) + x)

let holdFile v =
    match Ashes.IO.File.open("summed_functions_input.txt") with
        | Error(_e) ->
            given (x) -> -1000000
        | Ok(fh) ->
            given (x) -> read(fh) + x - x

let recursive sum fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> sum(rest)(acc + f(1))

let texts v =
    (let g = holdText(v)
    in
        let w x = g(x)
        in sum([w, w])(0))

let files v =
    (let g = holdFile(v)
    in
        let w x = g(x)
        in sum([w, w])(0))

let recursive chain n f =
    if n == 0
    then f(1)
    else
        let g = holdText(n)
        in
            let w x = g(x) + f(x)
            in chain(n - 1)(w)

let recursive replace n f acc =
    if n == 0
    then acc + f(1)
    else
        let g = holdFile(n)
        in
            let w x = g(x)
            in replace(n - 1)(w)(acc + f(1))

let recursive join fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> join(rest)(acc + f(1))

let recursive rounds step n acc =
    if n == 0
    then acc
    else rounds(step)(n - 1)(acc + step(n))

let sums =
    [rounds(texts)(300)(0) + 500, rounds(files)(300)(0), rounds(given (n) ->
        chain(2)(given (x) -> x))(300)(0) + 500, rounds(given (n) ->
        replace(6)(given (x) -> 0)(0))(300)(0)]

let words v =
    (let a = "a" + Ashes.Text.fromInt(v)
    in
        let b = "b" + Ashes.Text.fromInt(v)
        in
            join([given (x) -> a, given (x) -> b])(""))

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

Ashes.IO.print(line(sums)("") + words(1) + words(2) + " " + leftOpen)
