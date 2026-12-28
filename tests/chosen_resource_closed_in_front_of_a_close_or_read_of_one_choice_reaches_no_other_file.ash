// expect: 36500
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

// The third file gets the number of the closed one.
let closeBehind n =
    (let first = opened(n)
    in
        let second = opened(n)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                let one = shut(chosen)
                in
                    let third = opened(n)
                    in
                        let two = shut(first)
                        in one + two + 10 * state(third) + state(second))

let readBehind n =
    (let first = opened(n)
    in
        let second = opened(n)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                let one = shut(chosen)
                in
                    let third = opened(n)
                    in state(first) + state(second) + state(third))

let readChoiceBehind n =
    (let first = opened(n)
    in
        let second = opened(n)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                let one = shut(first)
                in
                    let third = opened(n)
                    in state(chosen) + state(third))

let closeOnOneBranchBehind n =
    (let first = opened(n)
    in
        let second = opened(n)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                let one = shut(chosen)
                in
                    let third = opened(n)
                    in
                        let two =
                            if n % 4 < 2
                            then shut(first)
                            else state(first)
                        in two + state(third))

let chooseAgain n =
    (let first = opened(n)
    in
        let second = opened(n)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                let one = shut(chosen)
                in
                    let third = opened(n)
                    in
                        let again =
                            if n % 4 < 2
                            then first
                            else third
                        in
                            let two = shut(again)
                            in two + state(third))

let recursive rounds n total =
    if n == 0
    then total
    else rounds(n - 1)(total + closeBehind(n) + readBehind(n) + readChoiceBehind(n) + closeOnOneBranchBehind(n) + chooseAgain(n))

0
|> rounds(2000)
|> Ashes.Text.fromInt
|> Ashes.IO.print
