// expect: 16200 closed
import Ashes.IO
import Ashes.IO.File
import Ashes.Text
let path = "/dev/null"

let shut file =
    match Ashes.IO.File.close(file) with
        | Ok(_) -> 1
        | Error(_) -> 0

let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

// One branch reads the file, the other never looks at it.
let readOrNot n =
    match Ashes.IO.File.open(path) with
        | Error(m) ->
            given (u: Int) -> Ashes.Text.length(m)
        | Ok(file) ->
            if n % 2 == 0
            then
                given (u: Int) -> state(file)
            else
                given (u: Int) -> 1

// One branch closes the file and answers with what that said.
let closeOrRead n =
    match Ashes.IO.File.open(path) with
        | Error(m) ->
            given (u: Int) -> Ashes.Text.length(m)
        | Ok(file) ->
            if n % 2 == 0
            then
                let closed = shut(file)
                in
                    given (u: Int) -> closed
            else
                given (u: Int) -> state(file)

let readOrClose n =
    match Ashes.IO.File.open(path) with
        | Error(m) ->
            given (u: Int) -> Ashes.Text.length(m)
        | Ok(file) ->
            if n % 2 == 0
            then
                given (u: Int) -> state(file)
            else
                let closed = shut(file)
                in
                    given (u: Int) -> closed

let threeWays n =
    match Ashes.IO.File.open(path) with
        | Error(m) ->
            given (u: Int) -> Ashes.Text.length(m)
        | Ok(file) ->
            if n % 3 == 0
            then
                let closed = shut(file)
                in
                    given (u: Int) -> closed
            else
                if n % 3 == 1
                then
                    given (u: Int) -> state(file)
                else
                    given (u: Int) -> 1

let matched n =
    match Ashes.IO.File.open(path) with
        | Error(m) ->
            given (u: Int) -> Ashes.Text.length(m)
        | Ok(file) ->
            match n % 3 with
                | 0 ->
                    given (u: Int) -> 1
                | 1 ->
                    given (u: Int) -> state(file)
                | _ ->
                    let closed = shut(file)
                    in
                        given (u: Int) -> closed

let besideText n =
    match Ashes.IO.File.open(path) with
        | Error(m) ->
            given (u: Int) -> Ashes.Text.length(m)
        | Ok(file) ->
            if n % 2 == 0
            then
                let text = Ashes.Text.fromInt(n % 10)
                in
                    given (u: Int) -> Ashes.Text.length(text)
            else
                given (u: Int) -> state(file)

let applied make n =
    (let read = make(n)
    in read(1))

let direct n =
    (let first = readOrNot(n)
    in
        let second = threeWays(n)
        in first(1) * second(1) * first(2))

let recursive rounds n count =
    if n == 0
    then count
    else
        let a = readOrNot(n)
        in
            let b = closeOrRead(n)
            in
                let c = readOrClose(n)
                in
                    let d = threeWays(n)
                    in
                        let e = matched(n)
                        in
                            let f = besideText(n)
                            in rounds(n - 1)(count + a(1) + b(1) + c(1) + d(1) + e(1) + f(1) + direct(n) + applied(closeOrRead)(n) + applied(threeWays)(n))

Ashes.IO.print(Ashes.Text.fromInt(rounds(1800)(0)) + " closed")
