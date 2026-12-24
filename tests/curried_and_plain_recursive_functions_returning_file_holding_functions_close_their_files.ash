// file: two_forms_input.txt = four
// expect: 2700 2700 1800 closed
// A curried function returns a function that holds a file and names the curried one, beside a function
// of one argument that does the same. The stage between the arguments of the curried one is only ever
// called, so it does not keep the other form from closing its files. A form that left its files open
// would still hold descriptor 40, which Linux shows under /proc/self/fd.
let name = "two_forms_input.txt"

let read fh n =
    match Ashes.IO.File.readChunk(fh)(n) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let recursive opened (n: Int) =
    match Ashes.IO.File.open(name) with
        | Ok(fh) ->
            given (x) ->
                if x > 0
                then read(fh)(3) + opened(n)(x - 1)
                else read(fh)(3)
        | Error(_e) ->
            given (x) -> -5000000

let recursive crossed (a: Int) (b: Int) =
    match Ashes.IO.File.open(name) with
        | Ok(fh) ->
            given (x) ->
                if x > 0
                then read(fh)(3) + crossed(a)(b)(x - 1)
                else read(fh)(3)
        | Error(_e) ->
            given (x) -> -5000000

let recursive named (a: Str) (b: Int) =
    match Ashes.IO.File.open(name) with
        | Ok(fh) ->
            given (x) ->
                if x > 0
                then read(fh)(3) + named(a)(b)(x - 1)
                else read(fh)(3) + Ashes.Text.byteLength(a) - Ashes.Text.byteLength(a)
        | Error(_e) ->
            given (x) -> -5000000

let recursive rounds step n acc =
    if n == 0
    then acc
    else rounds(step)(n - 1)(acc + step(n))

let sums =
    [rounds(given (n) -> opened(n)(2))(300)(0), rounds(given (n) -> crossed(n)(1)(2))(300)(0), rounds(given (n) -> named("a" + Ashes.Text.fromInt(n))(n)(1))(300)(0)]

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
