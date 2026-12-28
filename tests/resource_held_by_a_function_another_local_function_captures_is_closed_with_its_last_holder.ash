// expect: 200 200 200 200 200 200 200 200 200 closed
// file: local_holder_input.txt = abcd
// A function holding a file, bound in a function and captured by another local function: the region
// closure's reference to it had no owner, so the file stayed open and three cells stayed live in
// every round, and with a local recursive function between two loops the reference was released out
// of the wrong frame and the program did not compile. The file is closed with the last holder,
// whether the capturing function is called where it is, handed on, stored, returned, or returns the
// captured function itself. A form that left its files open would still hold descriptor 40, which
// Linux shows under /proc/self/fd.
let hold v =
    match Ashes.IO.File.open("local_holder_input.txt") with
        | Error(_e) ->
            given (x) -> -1000000
        | Ok(fh) ->
            given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000

let wrapped v =
    (let g = hold(v)
    in
        let w x = g(x) + g(x)
        in w(1))

let picked v =
    (let g = hold(v)
    in
        let pick u = g
        in pick(1)(1) + pick(2)(1))

let apply f = f(1)(1) + f(2)(1)

let handedOn v =
    (let g = hold(v)
    in
        let pick u = g
        in apply(pick))

let inRecursion v =
    (let g = hold(v)
    in
        let recursive go n acc =
            if n == 0
            then acc
            else go(n - 1)(acc + g(1))
        in go(2)(0))

let returnedByIt v =
    (let g = hold(v)
    in
        let pick u = g
        in pick(1))

let returned v =
    (let q = returnedByIt(v)
    in q(1) + q(1))

let wrapperOf v =
    (let g = hold(v)
    in
        let w x = g(x)
        in
            given (y) -> w(y) + 0)

let wrapperReturned v =
    (let q = wrapperOf(v)
    in q(1) + q(1))

let optionOf v =
    (let g = hold(v)
    in
        let w x = g(x)
        in Some(w))

let inOption v =
    match optionOf(v) with
        | Some(f) -> f(1) + f(1)
        | None -> 0

let recursive chain n f =
    if n == 0
    then f(1)
    else
        let g = hold(n)
        in
            let w x = g(x) + f(x)
            in chain(n - 1)(w)

let chained v =
    chain(2)(given (x) -> 0)

let recursive replace n f acc =
    if n == 0
    then acc + f(1)
    else
        let g = hold(n)
        in
            let w x = g(x)
            in replace(n - 1)(w)(acc + f(1))

let replaced v =
    replace(2)(given (x) -> 0)(0)

let recursive rounds step n acc =
    if n == 0
    then acc
    else rounds(step)(n - 1)(acc + step(n))

let recursive spliced n acc =
    if n == 0
    then acc
    else spliced(n - 1)(acc + inRecursion(n))

let sums = [rounds(wrapped)(100)(0), rounds(picked)(100)(0), rounds(handedOn)(100)(0), rounds(inRecursion)(100)(0), spliced(100)(0), rounds(returned)(100)(0), rounds(wrapperReturned)(100)(0), rounds(inOption)(100)(0), rounds(chained)(50)(0) + rounds(replaced)(50)(0)]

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
