// expect: 600 600 2400 600 600 600 closed
// file: value_matched_twice_input.txt = abcd
// A `Result` holding a file, bound by a `let` and matched twice. The first arm took the file over
// and closed it at its end; the second arm bound the closed file again, read from it and closed
// it a second time, so each round gave -999999 instead of 2. Arms that only read what they take
// out borrow it, and the value closes the file once at the end of its scope: through a helper,
// through the reading built-in, inside a tuple, when the second match closes it explicitly, when
// the second use is a `let?`, and when the second arm lets a function capture it. Each form opens
// 300 files; a form that left them open would still hold descriptor 40.
let read fh =
    match Ashes.IO.File.readChunk(fh)(1) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let twice v =
    (let r = Ashes.IO.File.open("value_matched_twice_input.txt")
    in
        let a =
            match r with
                | Ok(fh) -> read(fh)
                | Error(_e) -> -5000000
        in
            let b =
                match r with
                    | Ok(fh) -> read(fh)
                    | Error(_e) -> -5000000
            in a + b + v - v)

let direct v =
    (let r = Ashes.IO.File.open("value_matched_twice_input.txt")
    in
        let a =
            match r with
                | Ok(fh) ->
                    match Ashes.IO.File.readChunk(fh)(1) with
                        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
                        | Error(_e) -> -1000000
                | Error(_e) -> -5000000
        in
            let b =
                match r with
                    | Ok(fh) -> read(fh)
                    | Error(_e) -> -5000000
            in a + b + v - v)

let inTuple v =
    (let r = (Ashes.IO.File.open("value_matched_twice_input.txt"), 3)
    in
        let a =
            match r with
                | (Ok(fh), n) -> read(fh) + n
                | (Error(_e), _n) -> -5000000
        in
            let b =
                match r with
                    | (Ok(fh), n) -> read(fh) + n
                    | (Error(_e), _n) -> -5000000
            in a + b + v - v)

let thenClosed v =
    (let r = Ashes.IO.File.open("value_matched_twice_input.txt")
    in
        let a =
            match r with
                | Ok(fh) -> read(fh)
                | Error(_e) -> -5000000
        in
            let b =
                match r with
                    | Ok(fh) ->
                        match Ashes.IO.File.close(fh) with
                            | Ok(_u) -> 1
                            | Error(_e) -> -7000000
                    | Error(_e) -> -5000000
            in a + b + v - v)

let thenResultLet v =
    (let r = Ashes.IO.File.open("value_matched_twice_input.txt")
    in
        let a =
            match r with
                | Ok(fh) -> read(fh)
                | Error(_e) -> -5000000
        in
            let b =
                let? fh = r
                in
                    fh
                    |> read
                    |> Ok
            in
                match b with
                    | Ok(n) -> a + n + v - v
                    | Error(_e) -> -9000000)

let thenCaptured v =
    (let r = Ashes.IO.File.open("value_matched_twice_input.txt")
    in
        let a =
            match r with
                | Ok(fh) -> read(fh)
                | Error(_e) -> -5000000
        in
            let f =
                match r with
                    | Ok(fh) ->
                        given (u) -> read(fh) + u
                    | Error(_e) ->
                        given (u) -> u - 5000000
            in a + f(0) + v - v)

let recursive rounds round n acc =
    if n == 0
    then acc
    else rounds(round)(n - 1)(acc + round(n))

let sums = [rounds(twice)(300)(0), rounds(direct)(300)(0), rounds(inTuple)(300)(0), rounds(thenClosed)(300)(0), rounds(thenResultLet)(300)(0), rounds(thenCaptured)(300)(0)]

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
