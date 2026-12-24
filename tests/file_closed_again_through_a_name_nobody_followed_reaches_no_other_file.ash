// expect: 600 open
import Ashes.IO
import Ashes.IO.File
let path = "/dev/null"

let shut file =
    match Ashes.IO.File.close(file) with
        | Ok(_) -> 1
        | Error(_) -> 0

let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

let opened (n: Int) =
    match Ashes.IO.File.open(path) with
        | Ok(file) -> file
        | Error(message) -> Ashes.IO.panic(message)

// The file opened behind each first close gets the number of the closed one.
let shutByALiteral n =
    (let first = opened(n)
    in
        let second = opened(n)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                let closed = shut(first)
                in
                    let third = opened(n)
                    in
                        let again =
                            match [given (u: Int) -> shut(chosen)] with
                                | close :: _ -> close(1)
                                | [] -> 0
                        in
                            if again == n % 2
                            then closed * state(third)
                            else 0)

let shutBehindABranch first second n =
    (let inside =
        if n % 3 > 0
        then
            let chosen =
                if n % 3 == 1
                then first
                else second
            in shut(chosen)
        else 1
    in
        let third = opened(n)
        in
            let again = shut(first)
            in
                if again == 0 == (n % 3 == 1)
                then inside * state(third)
                else 0)

let opensAgain n =
    (let first = Ashes.IO.File.open(path)
    in
        let second = Ashes.IO.File.open(path)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                let one =
                    let pair = (chosen, 1)
                    in 1
                in
                    let third = opened(n)
                    in
                        let two =
                            let pair = (first, 1)
                            in 1
                        in one * two * state(third))

let maybeShut (file: FileHandle) (reads: Bool) =
    if reads
    then state(file)
    else 1 - shut(file)

let storedBehindACall n =
    (let first = opened(n)
    in
        let read = maybeShut(first)(n % 2 == 0)
        in
            let third = opened(n)
            in
                let again =
                    let pair = (first, 1)
                    in
                        match pair with
                            | (file, _) -> state(file)
                in
                    if again == read
                    then state(third)
                    else 0)

// Closed once: the count of closes must not refuse the file opened behind it.
let shutOnce n =
    (let first = opened(n)
    in state(first) * shut(first))

let recursive rounds n count =
    if n == 0
    then count
    else
        rounds(n - 1)(count + shutByALiteral(n) + shutBehindABranch(opened(n))(opened(n))(n) + opensAgain(n) + storedBehindACall(n) + shutOnce(n))

Ashes.IO.print(Ashes.Text.fromInt(rounds(120)(0)) + " open")
