// expect: 27000 closed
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

let shared = opened(0)

let sharedOne (n: Int) = shared

let sharedAgain (n: Int) = sharedOne(n)

let topLevel n =
    (let read =
        let file = sharedAgain(n)
        in state(file)
    in read * state(shared))

let captured n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            let pick k = first
            in
                let read =
                    let file = pick(n)
                    in state(file) * state(file)
                in read * state(first)

let throughSecond n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            let pick k = first
            in
                let again k = pick(k)
                in
                    let read =
                        let file = again(n)
                        in state(file)
                    in read * state(first)

let ownOrCaptured n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            let pick k =
                if k % 2 == 0
                then first
                else opened(k)
            in
                let read =
                    let file = pick(n)
                    in state(file)
                in read * state(first)

let besideBranch n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            let pick k = first
            in
                let read =
                    let file =
                        if n % 2 == 0
                        then pick(n)
                        else opened(n)
                    in state(file)
                in read * state(first)

let closedByBinding n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            let pick k = first
            in
                let file = pick(n)
                in shut(file)

let closedAsArgument n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            let pick k = first
            in
                n
                |> pick
                |> shut

let stored n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            let pick k = first
            in
                let pair = (pick(n), 1)
                in
                    match pair with
                        | (file, one) -> state(file) * one

let onlyRead n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            let pick k =
                if state(first) == 1
                then opened(k)
                else opened(k + 1)
            in
                let file = pick(n)
                in state(file) * state(first)

let recursive rounds n count =
    if n == 0
    then count
    else rounds(n - 1)(count + topLevel(n) + captured(n) + throughSecond(n) + ownOrCaptured(n) + besideBranch(n) + closedByBinding(n) + closedAsArgument(n) + stored(n) + onlyRead(n))

Ashes.IO.print(Ashes.Text.fromInt(rounds(3000)(0)) + " closed")
