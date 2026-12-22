// expect: used! 0 1001000 12 7 1000
// `l` is a dictionary entry: a counted closure its scope owns. A curried function defined after it
// (`loop`, `f`) reads it through its own environment, and the function's later stage is built once
// per call: the stage cannot take `l` over, so `l` stays its scope's to release, after the stages
// were called in a loop, kept in a list, and read after further allocations.
// Beside a used declining thunk.
let thunk g x =
    given (_u) -> g(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (tag: Str) =
    (let pairUp x = (x + x, tag)
    in pairUp)

let l = make("t" + Ashes.Text.fromInt(1))

let recursive loop n acc =
    if n == 0
    then acc
    else
        match l(n) with
            | (v, t) -> loop(n - 1)(acc + v)

let f n =
    given (acc) ->
        match l(n) with
            | (v, t) -> acc + v

let stage = f(3)

let stages = [f(1), f(2), stage]

let recursive sum xs acc =
    match xs with
        | [] -> acc
        | h :: rest ->
            acc
            |> h
            |> sum(rest)

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(loop(0)(0)) + " " + Ashes.Text.fromInt(loop(1000)(0)) + " " + Ashes.Text.fromInt(sum(stages)(0)) + " " + Ashes.Text.fromInt(stage(1)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
