// expect: 24000 open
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

let readPair pair =
    match pair with
        | (file, _) -> state(file)

// The file opened behind the close gets the number of the closed one.
let choiceStoredBehindClose n =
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
                        let read =
                            let pair = (chosen, n)
                            in readPair(pair)
                        in
                            if read == n % 2
                            then closed + state(third)
                            else 0)

let choiceShutBehindStore n =
    (let first = opened(n)
    in
        let second = opened(n)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                let pair = (first, n)
                in
                    let closed = shut(chosen)
                    in
                        let third = opened(n)
                        in readPair(pair) + state(third) + closed - closed)

let storedOnOneBranch n =
    (let first = opened(n)
    in
        let kept =
            if n % 2 == 0
            then readPair((first, n))
            else 1
        in
            let third = opened(n)
            in
                let read =
                    let pair = (first, n)
                    in readPair(pair)
                in
                    if read == n % 2
                    then kept + state(third)
                    else 0)

let storedBehindChoice n =
    (let first = opened(n)
    in
        let second = opened(n)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                let one = readPair((chosen, n))
                in
                    let third = opened(n)
                    in
                        let pair = (second, n)
                        in readPair(pair) - readPair(pair) + one * state(third))

// Nothing was given away here: the function closes the very file.
let shutOnce n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            let pick k = first
            in
                let read k = state(first)
                in
                    let file = pick(n)
                    in
                        let closed = shut(file)
                        in closed - read(n)

let recursive rounds n count =
    if n == 0
    then count
    else rounds(n - 1)(count + shutOnce(n) + choiceStoredBehindClose(n) + choiceShutBehindStore(n) + storedOnOneBranch(n) + storedBehindChoice(n))

Ashes.IO.print(Ashes.Text.fromInt(rounds(3000)(0)) + " open")
