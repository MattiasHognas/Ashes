// file: stage_held_name_input.txt = four
// expect: 2700 49050 5976 2700 closed
// A curried recursive function returns a function that holds a file and calls the curried one again.
// The returned function reads that name out of the environment of the stage it is made in, and
// outlives the stage: it keeps a copy of its own. A form that left its files open would still hold
// descriptor 40, which Linux shows under /proc/self/fd.
let name = "stage_held_name_input.txt"

let read fh n =
    match Ashes.IO.File.readChunk(fh)(n) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let recursive two (a: Int) (b: Int) =
    match Ashes.IO.File.open(name) with
        | Ok(fh) ->
            given (x) ->
                if x > 0
                then read(fh)(3) + two(a)(b)(x - 1)
                else read(fh)(3)
        | Error(_e) ->
            given (x) -> -5000000

let recursive three (a: Int) (b: Str) (c: Int) =
    match Ashes.IO.File.open(name) with
        | Ok(fh) ->
            given (x) ->
                if x > 0
                then read(fh)(3) + three(a)(b)(c)(x - 1)
                else read(fh)(3) + Ashes.Text.byteLength(b) + a + c
        | Error(_e) ->
            given (x) -> -5000000

let recursive text (a: Str) (b: List(Str)) =
    match Ashes.IO.File.open(name) with
        | Ok(fh) ->
            given (x) ->
                if x > 0
                then read(fh)(3) + text(a + "z")(a :: b)(x - 1)
                else
                    read(fh)(3) + Ashes.Text.byteLength(Ashes.Text.join("")(a :: b))
        | Error(_e) ->
            given (x) -> -5000000

let recursive left (a: Int) (b: Int) =
    match Ashes.IO.File.open(name) with
        | Ok(fh) ->
            given (x) ->
                if x > 0
                then read(fh)(3) + right(a)(b)(x - 1)
                else read(fh)(3)
        | Error(_e) ->
            given (x) -> -5000000
and right (a: Int) (b: Int) =
    match Ashes.IO.File.open(name) with
        | Ok(fh) ->
            given (x) ->
                if x > 0
                then read(fh)(3) + left(b)(a)(x - 1)
                else read(fh)(3)
        | Error(_e) ->
            given (x) -> -5000000

let recursive rounds step n acc =
    if n == 0
    then acc
    else rounds(step)(n - 1)(acc + step(n))

let sums =
    [rounds(given (n) -> two(n)(1)(2))(300)(0), rounds(given (n) -> three(n)("ab")(2)(2))(300)(0), rounds(given (n) ->
        text(Ashes.Text.fromInt(n))([])(2))(300)(0), rounds(given (n) -> left(n)(1)(2))(300)(0)]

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
