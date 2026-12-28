// expect: 2400 600 600 600 closed 40
// file: pattern_matched_twice_input.txt = abcd
// A value holding a file, matched twice through a record pattern, alternatives, or a list cell.
// Each arm took the file over and closed it at its end, so the second match read a closed file
// and closed it again. Arms that only read borrow, also through these patterns, and the value
// closes the file once (the first four forms, 300 rounds each, the fourth closing explicitly in
// its second match). The last form hands the list's tail to a function in both arms, which the
// compiler cannot read as a borrow: no arm closes, the file stays open, and both reads see an
// open file (20 rounds).
type Holder =
    | file: Result(Str, FileHandle)
    | count: Int

type Pick =
    | Left(FileHandle)
    | Right(FileHandle)
    | Neither

let read fh =
    match Ashes.IO.File.readChunk(fh)(1) with
        | Ok(chunk) -> Ashes.Text.byteLength(chunk)
        | Error(_e) -> -1000000

let inRecord v =
    (let h = Holder(file = Ashes.IO.File.open("pattern_matched_twice_input.txt"), count = 3)
    in
        let a =
            match h with
                | Holder { file = Ok(fh), count = n } -> read(fh) + n
                | Holder { file = Error(_e), count = _n } -> -5000000
        in
            let b =
                match h with
                    | Holder { file = Ok(fh), count = n } -> read(fh) + n
                    | Holder { file = Error(_e), count = _n } -> -5000000
            in a + b + v - v)

let wrap v =
    match Ashes.IO.File.open("pattern_matched_twice_input.txt") with
        | Ok(fh) ->
            if v % 2 == 0
            then Left(fh)
            else Right(fh)
        | Error(_e) -> Neither

let inAlternatives v =
    (let p = wrap(v)
    in
        let a =
            match p with
                | Left(fh) | Right(fh) -> read(fh)
                | Neither -> -5000000
        in
            let b =
                match p with
                    | Left(fh) | Right(fh) -> read(fh)
                    | Neither -> -5000000
            in a + b + v - v)

let inList v =
    (let xs = [Ashes.IO.File.open("pattern_matched_twice_input.txt")]
    in
        let a =
            match xs with
                | Ok(fh) :: _rest -> read(fh)
                | _ -> -5000000
        in
            let b =
                match xs with
                    | Ok(fh) :: _rest -> read(fh)
                    | _ -> -5000000
            in a + b + v - v)

let inListThenClosed v =
    (let xs = [Ashes.IO.File.open("pattern_matched_twice_input.txt")]
    in
        let a =
            match xs with
                | Ok(fh) :: _rest -> read(fh)
                | _ -> -5000000
        in
            let b =
                match xs with
                    | Ok(fh) :: rest ->
                        match Ashes.IO.File.close(fh) with
                            | Ok(_u) -> 1 + Ashes.Collection.List.length(rest)
                            | Error(_e) -> -7000000
                    | _ -> -5000000
            in a + b + v - v)

let tailHandedOn v =
    (let xs = [Ashes.IO.File.open("pattern_matched_twice_input.txt")]
    in
        let a =
            match xs with
                | Ok(fh) :: rest -> read(fh) + Ashes.Collection.List.length(rest)
                | _ -> -5000000
        in
            let b =
                match xs with
                    | Ok(fh) :: rest -> read(fh) + Ashes.Collection.List.length(rest)
                    | _ -> -5000000
            in a + b + v - v)

let recursive rounds round n acc =
    if n == 0
    then acc
    else rounds(round)(n - 1)(acc + round(n))

let sums = [rounds(inRecord)(300)(0), rounds(inAlternatives)(300)(0), rounds(inList)(300)(0), rounds(inListThenClosed)(300)(0)]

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

Ashes.IO.print(line(sums)("") + leftOpen + " " + Ashes.Text.fromInt(rounds(tailHandedOn)(20)(0)))
