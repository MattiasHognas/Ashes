// expect: 600 closed
// file: annotated_parameter_input.txt = abcd
// A function whose parameter is annotated as a `Result` holding a file knows the type where its
// arm is lowered, so the arm's binder became an owner and closed the caller's file at the arm's
// end: the caller's own match then read a closed file and closed it again (-999999 a round
// instead of 2). An arm over a value its function does not own closes nothing; the caller's arm
// closes the file once. 300 rounds; a file left open would still hold descriptor 40.
let read fh =
    match Ashes.IO.File.readChunk(fh)(1) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let use (r: Result(Str, FileHandle)) =
    match r with
        | Ok(fh) -> read(fh)
        | Error(_e) -> -5000000

let round v =
    (let r = Ashes.IO.File.open("annotated_parameter_input.txt")
    in
        let a = use(r)
        in
            match r with
                | Ok(fh) -> a + read(fh) + v - v
                | Error(_e) -> -9000000)

let recursive loop n acc =
    if n == 0
    then acc
    else loop(n - 1)(acc + round(n))

let total = loop(300)(0)

let leftOpen =
    match Ashes.IO.File.exists("/proc/self/fd/40") with
        | Ok(found) ->
            if found
            then "open"
            else "closed"
        | Error(_e) -> "closed"

Ashes.IO.print(Ashes.Text.fromInt(total) + " " + leftOpen)
