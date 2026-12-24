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

let ifBranch n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(file) ->
            if n == 1
            then shut(file)
            else state(file)

let threeArms n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(file) ->
            match n % 3 with
                | 0 -> 1
                | 1 when n == 1 -> shut(file)
                | _ -> state(file)

let nested n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(file) ->
            if n % 2 == 0
            then
                if n % 4 == 0
                then shut(file)
                else 1
            else
                match n % 3 with
                    | 0 -> shut(file)
                    | _ -> 1

// Work behind the join, and a second file whose branch is another one.
let behind n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    let a =
                        if n < 2
                        then shut(first)
                        else state(second)
                    in
                        let b =
                            if n > 2990
                            then shut(second)
                            else 1
                        in a * b

// The branch that keeps the file goes round again.
let recursive again n k =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(file) ->
            if k > 0
            then again(n)(k - 1)
            else
                if n == 1
                then shut(file)
                else 1

// A value holding the file, consumed by one branch.
let value n =
    (let opened = Ashes.IO.File.open(path)
    in
        if n == 1
        then
            match opened with
                | Ok(file) -> shut(file)
                | Error(_) -> 0
        else 1)

// One branch stores the file, one returns it, one keeps it.
let handOn n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> None
        | Ok(file) ->
            if n % 3 == 0
            then Some((file, 1))
            else None

let returned n =
    match handOn(n) with
        | None -> 1
        | Some((file, one)) -> state(file) * one

let held n =
    match Ashes.IO.File.open(path) with
        | Error(_) ->
            given (u: Int) -> 0
        | Ok(file) ->
            if n % 2 == 0
            then
                given (u: Int) -> state(file)
            else
                let closed = shut(file)
                in
                    given (u: Int) -> closed

let recursive rounds n count =
    if n == 0
    then count
    else
        let hold = held(n)
        in rounds(n - 1)(count + ifBranch(n) + threeArms(n) + nested(n) + behind(n) + again(n)(2) + value(n) + returned(n) + hold(1))

let left n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> "none"
        | Ok(file) ->
            let first =
                if n == 1
                then state(file)
                else shut(file)
            in
                if first == 1
                then "open"
                else "closed"

Ashes.IO.print(Ashes.Text.fromInt(rounds(3000)(0)) + " " + left(1))
