// expect: 27000 open
import Ashes.IO
import Ashes.IO.File
type Held =
    | name: Str
    | file: FileHandle

type Opened =
    | path: Str
    | result: Result(Str, FileHandle)

let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

let shut file =
    match Ashes.IO.File.close(file) with
        | Ok(_) -> 1
        | Error(_) -> 0

let opened (n: Int) =
    match Ashes.IO.File.open("/dev/null") with
        | Ok(file) -> file
        | Error(m) -> Ashes.IO.panic(m)

let held n = Held(name = "n" + Ashes.Text.fromInt(n), file = opened(n))

let closed n =
    (let record = held(n)
    in state(record.file) * shut(record.file))

let direct n =
    (let record = Held(name = "d", file = opened(n))
    in
        match Ashes.IO.File.close(record.file) with
            | Ok(_) -> 1
            | Error(_) -> 0)

let onOneBranch n =
    (let record = Held(name = "b", file = opened(n))
    in
        if n % 2 == 0
        then shut(record.file)
        else state(record.file))

let stored n =
    (let record = Held(name = "s", file = opened(n))
    in
        let pair = (record.file, 1)
        in
            match pair with
                | (file, one) -> state(file) * one)

let bound n =
    (let record = Held(name = "l", file = opened(n))
    in
        let file = record.file
        in state(file))

let taken n =
    (let record = Held(name = "r", file = opened(n))
    in record.file)

let returned n =
    (let file = taken(n)
    in state(file))

let matched n =
    (let record = Opened(path = "/dev/null", result = Ashes.IO.File.open("/dev/null"))
    in
        match record.result with
            | Ok(file) -> state(file)
            | Error(_) -> 0)

let unread n =
    (let record = Held(name = "u", file = opened(n))
    in 1)

let nameOnly n =
    (let record = Held(name = "x", file = opened(n))
    in
        let pair = (record.name, 1)
        in
            match pair with
                | (_, one) -> one)

let recursive rounds n count =
    if n == 0
    then count
    else rounds(n - 1)(count + closed(n) + direct(n) + onOneBranch(n) + stored(n) + bound(n) + returned(n) + matched(n) + unread(n) + nameOnly(n))

// The record is read again behind a binding of its field.
let again =
    (let record = Held(name = "a", file = opened(1))
    in
        let first =
            let file = record.file
            in state(file)
        in
            if first + state(record.file) == 2
            then "open"
            else "closed")

Ashes.IO.print(Ashes.Text.fromInt(rounds(3000)(0)) + " " + again)
