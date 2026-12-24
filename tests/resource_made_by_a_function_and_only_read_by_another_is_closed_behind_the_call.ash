// expect: 15000 closed
import Ashes.IO
import Ashes.IO.File
import Ashes.Text
let path = "/dev/null"

let state file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> 1
        | Error(_) -> 0

let stateAnd file (n: Int) =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> n
        | Error(_) -> 0

// The error text is part of the value the function reads, and its type is settled by the arms only.
let textOf value =
    match value with
        | Ok(file) ->
            if state(file) == 1
            then "open"
            else "closed"
        | Error(m) -> m

let label file =
    match Ashes.IO.File.readChunk(file)(4) with
        | Ok(_) -> "open"
        | Error(_) -> "closed"

let labelOf value =
    match value with
        | Ok(file) -> label(file)
        | Error(m) -> m

let stateOfPair pair =
    match pair with
        | (file, one) -> state(file) * one

let made (n: Int) = Ashes.IO.File.open(path)

let madeOrNot (n: Int) =
    if n % 3 == 0
    then Error("text" + Ashes.Text.fromInt(n % 10))
    else Ashes.IO.File.open(path)

let remade (n: Int) =
    match Ashes.IO.File.open(path) with
        | Ok(file) -> Ok(file)
        | Error(m) -> Error(m)

let raw (n: Int) =
    match Ashes.IO.File.open(path) with
        | Ok(file) -> file
        | Error(m) -> Ashes.IO.panic(m)

let isOpen text =
    if text == "open"
    then 1
    else 0

let named n =
    (let value = remade(n)
    in
        isOpen(labelOf(value)) * isOpen(textOf(value)))

let namedOrNot n =
    (let value = madeOrNot(n)
    in textOf(value))

let one n =
    isOpen(n
    |> made
    |> textOf) + isOpen(n
    |> remade
    |> textOf) + named(n) + state(raw(n)) + stateAnd(raw(n))(1) + stateOfPair((raw(n), 1)) + (match Ashes.IO.File.readChunk(raw(n))(4) with
        | Ok(_) -> 1
        | Error(_) -> 0) + (if Ashes.Text.length(n
    |> madeOrNot
    |> textOf) > 3
    then 1
    else 0) + (if Ashes.Text.length(namedOrNot(n)) > 3
    then 1
    else 0) + 1

// A function answering a file its scope opened makes none: the scope closes it.
let answeredFromOutside n =
    match Ashes.IO.File.open(path) with
        | Error(_) -> 0
        | Ok(first) ->
            match Ashes.IO.File.open(path) with
                | Error(_) -> 0
                | Ok(second) ->
                    let pick c =
                        if c
                        then first
                        else second
                    in
                        state(pick(n % 2 == 0)) * state(pick(true))

let recursive rounds n count =
    if n == 0
    then count
    else rounds(n - 1)(count + one(n) - 1 + answeredFromOutside(n))

Ashes.IO.print(Ashes.Text.fromInt(rounds(1500)(0)) + " closed")
