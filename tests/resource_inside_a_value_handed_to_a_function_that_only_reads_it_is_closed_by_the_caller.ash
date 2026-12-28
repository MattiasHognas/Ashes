// expect: 300 300 600 300 300 600 300 600 closed
// file: reading_parameter_input.txt = abcd
// A `Result` holding a file, handed to a function whose arm only reads the file. The call moved
// the value, the callee's arm had no owner for what it took out, and the file stayed open to the
// end of the program. A function that only reads the resources inside its last parameter borrows
// the value: the caller's binding closes the file at the end of its scope, and an argument
// written as a call is bound first so that it has an owner. Forms: the unnamed argument, a named
// one, a named one handed over twice, the result of a function that passes the value through, an
// annotated parameter once and twice, a pipeline, and a match in the caller before the call. Each
// opens 300 files; a form that left them open would still hold descriptor 40.
let read fh =
    match Ashes.IO.File.readChunk(fh)(1) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let use r =
    match r with
        | Ok(fh) -> read(fh)
        | Error(_e) -> -5000000

let useAnnotated (r: Result(Str, FileHandle)) =
    match r with
        | Ok(fh) -> read(fh)
        | Error(_e) -> -5000000

let take r =
    match r with
        | Ok(fh) -> Ok(fh)
        | Error(e) -> Error(e)

let unnamed v =
    use(Ashes.IO.File.open("reading_parameter_input.txt")) + v - v

let named v =
    (let r = Ashes.IO.File.open("reading_parameter_input.txt")
    in use(r) + v - v)

let twice v =
    (let r = Ashes.IO.File.open("reading_parameter_input.txt")
    in use(r) + use(r) + v - v)

let passedThrough v =
    use("reading_parameter_input.txt"
    |> Ashes.IO.File.open
    |> take) + v - v

let annotated v =
    useAnnotated(Ashes.IO.File.open("reading_parameter_input.txt")) + v - v

let annotatedTwice v =
    (let r = Ashes.IO.File.open("reading_parameter_input.txt")
    in useAnnotated(r) + useAnnotated(r) + v - v)

let piped v =
    ("reading_parameter_input.txt" |> Ashes.IO.File.open |> use) + v - v

let matchedFirst v =
    (let r = Ashes.IO.File.open("reading_parameter_input.txt")
    in
        let a =
            match r with
                | Ok(fh) -> read(fh)
                | Error(_e) -> -5000000
        in a + use(r) + v - v)

let recursive rounds round n acc =
    if n == 0
    then acc
    else rounds(round)(n - 1)(acc + round(n))

let sums = [rounds(unnamed)(300)(0), rounds(named)(300)(0), rounds(twice)(300)(0), rounds(passedThrough)(300)(0), rounds(annotated)(300)(0), rounds(annotatedTwice)(300)(0), rounds(piped)(300)(0), rounds(matchedFirst)(300)(0)]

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
