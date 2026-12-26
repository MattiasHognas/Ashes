// file: unread_parameter_input.txt = four
// expect: 2700 2700 2700 1800 closed
// A function that opens a file gives a parameter to nothing but its own next call, so the parameter
// may be of any type and no one ever reads it. The function it returns, which holds the file, does
// not hold the value: the file is closed and nothing stays, whether a number, a text or a list is
// passed. A form that left its files open would still hold descriptor 40, which Linux shows under
// /proc/self/fd.
let name = "unread_parameter_input.txt"

let read fh n =
    match Ashes.IO.File.readChunk(fh)(n) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let recursive opened n =
    match Ashes.IO.File.open(name) with
        | Ok(fh) ->
            given (x) ->
                if x > 0
                then read(fh)(3) + opened(n)(x - 1)
                else read(fh)(3)
        | Error(_e) ->
            given (x) -> -5000000

let recursive rounds step n acc =
    if n == 0
    then acc
    else rounds(step)(n - 1)(acc + step(n))

let sums =
    [rounds(given (n) -> opened(n)(2))(300)(0), rounds(given (n) -> opened("t" + Ashes.Text.fromInt(n))(2))(300)(0), rounds(given (n) -> opened([Ashes.Text.fromInt(n)])(2))(300)(0), rounds(given (n) ->
        opened(given (k) -> k + n)(1))(300)(0)]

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
