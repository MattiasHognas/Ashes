// expect: 100 100 100 300 100 100 100 100 100 300 300 200 200 closed used!
// file: last_holder_thunk_input.txt = abcd
// A file a function literal captured was left open to the end of the program wherever the function
// was held by something other than a `let` of the call that made it: an option, a list, a record,
// another function, a tuple, a second file beside it, or a later read of the file in the arm that
// opened it. It is closed with the function's last holder. Each form opens 100 files; a form that
// left them open would still hold descriptor 40, which Linux shows under /proc/self/fd. Beside a
// stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let hold v =
    match Ashes.IO.File.open("last_holder_thunk_input.txt") with
        | Error(_e) ->
            given (x) -> -1000000
        | Ok(fh) ->
            given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000

type Box =
    | f: Int -> Int
    | k: Int

let through1 v = hold(v)

let through2 v =
    (let f = through1(v)
    in f)

let readSome p =
    match p with
        | Some(f) -> f(1)
        | None -> 7

let readList fs =
    match fs with
        | f :: _ -> f(1)
        | [] -> 7

let listRound n =
    (let p = [hold(n), hold(n)]
    in readList(p))

let sharedRound n =
    (let f = hold(n)
    in
        let fs = [f, f, f]
        in readList(fs) + f(1) + f(1))

let behind v =
    (let f = hold(v)
    in
        given (y) -> f(y) + 0)

let holdCurried v =
    match Ashes.IO.File.open("last_holder_thunk_input.txt") with
        | Error(_e) ->
            given (x) ->
                given (y) -> -1000000
        | Ok(fh) ->
            given (x) ->
                given (y) ->
                    match Ashes.IO.File.readChunk(fh)(x + y) with
                        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                        | Error(_e) -> -1000000

let readLater v =
    match Ashes.IO.File.open("last_holder_thunk_input.txt") with
        | Error(_e) -> -1000000
        | Ok(fh) ->
            let f =
                given (x) ->
                    match Ashes.IO.File.readChunk(fh)(x) with
                        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                        | Error(_e) -> -1000000
            in
                let a = f(1)
                in
                    match Ashes.IO.File.readChunk(fh)(2) with
                        | Ok(chunk) -> a + Ashes.Text.byteLength(chunk)
                        | Error(_e) -> -2000000

let holdPair v =
    match Ashes.IO.File.open("last_holder_thunk_input.txt") with
        | Error(_e) ->
            (given (x) -> -1000000, 0)
        | Ok(fh) ->
            (given (x) ->
                match Ashes.IO.File.readChunk(fh)(x) with
                    | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                    | Error(_e) -> -1000000, v)

let holdTwo v =
    match Ashes.IO.File.open("last_holder_thunk_input.txt") with
        | Error(_e) ->
            given (x) -> -1000000
        | Ok(first) ->
            match Ashes.IO.File.open("last_holder_thunk_input.txt") with
                | Error(_e) ->
                    given (x) -> -1000000
                | Ok(second) ->
                    given (x) ->
                        (match Ashes.IO.File.readChunk(first)(x) with
                            | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                            | Error(_e) -> -1000000) + (match Ashes.IO.File.readChunk(second)(x) with
                            | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                            | Error(_e) -> -1000000)

let recursive called n acc =
    if n == 0
    then acc
    else
        let f = hold(n)
        in called(n - 1)(acc + f(1))

let recursive neverCalled n acc =
    if n == 0
    then acc
    else
        let f = hold(n)
        in neverCalled(n - 1)(acc + 1)

let recursive handedThrough n acc =
    if n == 0
    then acc
    else
        let f = through2(n)
        in handedThrough(n - 1)(acc + f(1))

let recursive shared n acc =
    if n == 0
    then acc
    else shared(n - 1)(acc + sharedRound(n))

let recursive inOption n acc =
    if n == 0
    then acc
    else
        let p =
            n
            |> hold
            |> Some
        in inOption(n - 1)(acc + readSome(p))

let recursive inList n acc =
    if n == 0
    then acc
    else inList(n - 1)(acc + listRound(n))

let recursive inRecord n acc =
    if n == 0
    then acc
    else
        let b = Box(f = hold(n), k = n)
        in inRecord(n - 1)(acc + b.f(1))

let recursive behindAnother n acc =
    if n == 0
    then acc
    else
        let g = behind(n)
        in behindAnother(n - 1)(acc + g(1))

let recursive inTuple n acc =
    if n == 0
    then acc
    else
        let p = (hold(n), n)
        in
            match p with
                | (f, _k) -> inTuple(n - 1)(acc + f(1))

let recursive curried n acc =
    if n == 0
    then acc
    else
        let f = holdCurried(n)
        in
            let g = f(1)
            in curried(n - 1)(acc + g(1) + f(1)(0))

let recursive laterRead n acc =
    if n == 0
    then acc
    else laterRead(n - 1)(acc + readLater(n))

let recursive pairFromArm n acc =
    if n == 0
    then acc
    else
        match holdPair(n) with
            | (f, k) -> pairFromArm(n - 1)(acc + f(1) + f(1) + k - k)

let recursive twoFiles n acc =
    if n == 0
    then acc
    else
        let f = holdTwo(n)
        in twoFiles(n - 1)(acc + f(1))

let sums = [called(100)(0), neverCalled(100)(0), handedThrough(100)(0), shared(100)(0), inOption(100)(0), inList(100)(0), inRecord(100)(0), behindAnother(100)(0), inTuple(100)(0), curried(100)(0), laterRead(100)(0), pairFromArm(100)(0), twoFiles(100)(0)]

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

Ashes.IO.print(line(sums)("") + leftOpen + " " + usedThunk(0))
