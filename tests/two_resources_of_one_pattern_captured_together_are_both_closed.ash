// expect: 12000 closed
import Ashes.IO
import Ashes.IO.File
let path = "/dev/null"

let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

let applied n =
    match (Ashes.IO.File.open(path), Ashes.IO.File.open(path)) with
        | (Ok(first), Ok(second)) ->
            let read k = state(first) * state(second)
            in read(n)
        | _ -> 0

let reader (n: Int) =
    match (Ashes.IO.File.open(path), Ashes.IO.File.open(path)) with
        | (Ok(first), Ok(second)) ->
            given (k: Int) -> state(first) * state(second)
        | _ ->
            given (k: Int) -> 0

let readers (n: Int) =
    match (Ashes.IO.File.open(path), Ashes.IO.File.open(path)) with
        | (Ok(first), Ok(second)) ->
            (given (k: Int) -> state(first), given (k: Int) -> state(second))
        | _ ->
            (given (k: Int) -> 0, given (k: Int) -> 0)

let chosenReader (n: Int) =
    match (Ashes.IO.File.open(path), Ashes.IO.File.open(path)) with
        | (Ok(first), Ok(second)) ->
            if n % 2 == 0
            then
                given (k: Int) -> state(first)
            else
                given (k: Int) -> state(second)
        | _ ->
            given (k: Int) -> 0

let returned n =
    (let read = reader(n)
    in read(1) * read(2))

let pair n =
    match readers(n) with
        | (first, second) -> first(n) * second(n)

let chosen n =
    (let read = chosenReader(n)
    in read(n))

let recursive rounds n count =
    if n == 0
    then count
    else rounds(n - 1)(count + applied(n) + returned(n) + pair(n) + chosen(n))

Ashes.IO.print(Ashes.Text.fromInt(rounds(3000)(0)) + " closed")
