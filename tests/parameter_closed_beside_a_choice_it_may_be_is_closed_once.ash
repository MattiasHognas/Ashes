// expect: 9000 open, 18000 closed
import Ashes.IO
import Ashes.IO.File
let shut file =
    match Ashes.IO.File.close(file) with
        | Ok(_) -> 1
        | Error(_) -> 0

let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

let opened (n: Int) =
    match Ashes.IO.File.open("/dev/null") with
        | Ok(file) -> file
        | Error(message) -> Ashes.IO.panic(message)

// The third file gets the number of the first one closed.
let closeBehindChoice first second n =
    (let chosen =
        if n % 2 == 0
        then first
        else second
    in
        let one = shut(chosen)
        in
            let third = opened(n)
            in
                let two = shut(first)
                in
                    let three = shut(second)
                    in (state(third), one + two + three))

let closeInFrontOfChoice first second n =
    (let chosen =
        if n % 2 == 0
        then first
        else second
    in
        let one = shut(first)
        in
            let third = opened(n)
            in
                let two = shut(chosen)
                in
                    let three = shut(second)
                    in (state(third), one + two + three))

let closeBehindScope first second n =
    (let read =
        let chosen =
            if n % 2 == 0
            then first
            else second
        in state(chosen)
    in
        let third = opened(n)
        in
            let two = shut(first) + shut(second)
            in (state(third), read + two))

let recursive rounds n (open_: Int) (closed: Int) =
    if n == 0
    then Ashes.Text.fromInt(open_) + " open, " + Ashes.Text.fromInt(closed) + " closed"
    else
        match (closeBehindChoice(opened(n))(opened(n))(n), closeInFrontOfChoice(opened(n))(opened(n))(n), closeBehindScope(opened(n))(opened(n))(n)) with
            | ((a, b), (c, d), (e, f)) -> rounds(n - 1)(open_ + a + c + e)(closed + b + d + f)

0
|> rounds(3000)(0)
|> Ashes.IO.print
