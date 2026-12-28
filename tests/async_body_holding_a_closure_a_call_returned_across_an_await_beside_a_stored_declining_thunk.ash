// expect: 2,5,ok,ok|122,145,ok,ok|1002002,1004005,ok,okused!
import Ashes.IO
import Ashes.Task
import Ashes.Text
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (n: Int) acc =
    if n == 0
    then acc
    else build(n - 1)(n :: acc)

let recursive total xs (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let adder (n: Int) =
    (let xs = build(n)([])
    in
        given (k) -> k + total(xs)(0))

let holder (n: Int) delayMs =
    async(
        let f = adder(n)
        in
            match await Ashes.Task.sleep(delayMs) with
                | Error(_e) -> 0
                | Ok(_u) -> f(1) + f(1 + n)
    )

let orZero result =
    match result with
        | Ok(v) -> v
        | Error(_e) -> 0

let ended n =
    0
    |> holder(n)
    |> Ashes.Task.run
    |> orZero

let raced n =
    [holder(n + 1)(0), holder(n)(60)]
    |> Ashes.Task.race
    |> Ashes.Task.run
    |> orZero

let reaped n =
    match (let _handle =
        0
        |> holder(n)
        |> Ashes.Task.spawn
    in
        match await Ashes.Task.sleep(5) with
            | Ok(_u) -> "ok"
            | Error(_e) -> "err")
    |> async
    |> Ashes.Task.run with
        | Ok(v) -> v
        | Error(_e) -> "err"

let abandoned n =
    (let _never = holder(n)(0)
    in "ok")

let round n =
    Ashes.Text.fromInt(ended(n)) + "," + Ashes.Text.fromInt(raced(n)) + "," + reaped(n) + "," + abandoned(n)

Ashes.IO.print(round(0) + "|" + round(10) + "|" + round(1000) + usedThunk(0))
