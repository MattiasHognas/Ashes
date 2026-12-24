// expect: 1200 1200 600 5 closed
// file: call_argument_holder_input.txt = abcd
// A function holding a file, handed to a loop as the call that makes it: the function type was
// refused to counted data because the file captured beside its keeper was taken for a capture no copy
// can own, so nothing owned the argument. The function, its environment and the keeper stayed live
// and the file open, one per round. It is released behind the loop's call. A form that left its
// files open would still hold descriptor 40, which Linux shows under /proc/self/fd.
let recursive mk n acc =
    if n <= 0
    then acc
    else mk(n - 100000)(acc + "c")

let hold v =
    match Ashes.IO.File.open("call_argument_holder_input.txt") with
        | Error(_e) ->
            given (x) -> -1000000
        | Ok(fh) ->
            given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000

let holdText v =
    match Ashes.IO.File.open("call_argument_holder_input.txt") with
        | Error(_e) ->
            given (x) -> -1000000
        | Ok(fh) ->
            let text = mk(v)("ab")
            in
                given (x) ->
                    match Ashes.IO.File.readChunk(fh)(x) with
                        | Ok(chunk) -> Ashes.Text.byteLength(chunk) + Ashes.Text.byteLength(text) - 3
                        | Error(_e) -> -1000000

let recursive loop n f acc =
    if n == 0
    then acc + f(1)
    else loop(n - 1)(f)(acc + f(1))

let recursive renamed n f acc =
    if n == 0
    then acc + f(1)
    else
        let g = f
        in renamed(n - 1)(g)(acc + g(1))

let recursive rounds step n acc =
    if n == 0
    then acc
    else rounds(step)(n - 1)(acc + step(n))

let part =
    2
    |> hold
    |> loop(2)

let sums =
    [rounds(given (n) ->
        loop(3)(hold(n))(0))(300)(0), rounds(given (n) ->
        renamed(3)(hold(n))(0))(300)(0), rounds(given (n) ->
        loop(1)(holdText(n))(0))(300)(0), part(0) + part(1)]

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
