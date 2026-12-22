// expect: used! 20000014 world 20000014 world
// The declining helper is used: called once, its result printed before the rest.
// A generic function (its error type is a variable) pipes a large appended buffer into a lambda
// returning `Ok(...)`, and its caller knows the concrete result type, so the call asks the lambda
// to hand its result cell over. The mask word that request passes is allocated after the large
// append, inside the arena window of the piped application, and read once the window is restored
// and its chunks reclaimed: the word must survive that restore, or the read faults or finds a
// stale hand-over bit.
import Ashes.Byte
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let appendTail (image: Bytes) (n: Int) =
    n
    |> Ashes.Byte.allocate
    |> Ashes.Byte.append(image)

let link (input: Maybe(Bytes)) (head: Bytes) (n: Int) =
    match input with
        | None ->
            n
            |> appendTail(head)
            |> Ok
        | Some(raw) ->
            raw
            |> Ashes.Byte.append(head)
            |> (given (image) ->
                n
                |> appendTail(image)
                |> Ok)

let recursive churn (k: Int) (acc: List(Str)) =
    if k == 0
    then acc
    else churn(k - 1)("filler text " + Ashes.Text.fromInt(k) :: acc)

let report (result: Result(Str, Bytes)) =
    match result with
        | Error(message) -> message
        | Ok(bytes) ->
            let _ = churn(1000)([])
            in
                Ashes.Text.fromInt(Ashes.Byte.length(bytes)) + " " + Ashes.Byte.subText(bytes)(0)(5)

let raw =
    20000000
    |> Ashes.Byte.allocate
    |> Ashes.Byte.append(Ashes.Byte.fromText("hello"))

let first =
    4
    |> link(Some(raw))(Ashes.Byte.fromText("world"))
    |> report

let second =
    4
    |> link(Some(raw))(Ashes.Byte.fromText("world"))
    |> report

Ashes.IO.print(first + " " + second)
