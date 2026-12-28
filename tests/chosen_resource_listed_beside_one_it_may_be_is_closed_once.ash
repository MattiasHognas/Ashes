// expect: 6000 6000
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

// The list closes what it holds, once.
let listed n =
    (let first = opened(n)
    in
        let second = opened(n)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                let files = [first, chosen]
                in
                    match files with
                        | a :: b :: _ -> state(a) + state(b)
                        | _ -> 0)

let consed n =
    (let first = opened(n)
    in
        let second = opened(n)
        in
            let chosen =
                if n % 2 == 0
                then first
                else second
            in
                let files = chosen :: first :: []
                in
                    match files with
                        | a :: b :: _ -> state(a) + state(b)
                        | _ -> 0)

let recursive rounds n (a: Int) (b: Int) =
    if n == 0
    then Ashes.Text.fromInt(a) + " " + Ashes.Text.fromInt(b)
    else rounds(n - 1)(a + listed(n))(b + consed(n))

0
|> rounds(4000)(0)
|> Ashes.IO.print
