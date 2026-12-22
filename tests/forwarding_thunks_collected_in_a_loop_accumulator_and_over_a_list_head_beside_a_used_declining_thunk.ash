// expect: 1?h122893 5
// A loop builds a thunk over a curried stage on every iteration and keeps the last in its accumulator;
// another thunk forwards to the head of a list of stages.
// The declining helper is used: its result is printed after the rest.
let suffix (s: Str) =
    given (t: Str) -> t + s

let keepS (s: Str) =
    given (_t: Str) -> s

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let fresh (n: Int) =
    []
    |> build(n)
    |> joinAll("")

let thunk f x =
    given (_u) -> f(x)

let fwd f =
    given (x) -> f(x)

let recursive runUnits fs =
    match fs with
        | [] -> ""
        | f :: rest -> f(Unit) + runUnits(rest)

let recursive collect (i: Int) (acc: List(Unit -> Str)) =
    if i == 0
    then acc
    else
        match acc with
            | [] ->
                collect(i - 1)([i
                |> Ashes.Text.fromInt
                |> thunk(suffix("!"))])
            | _ :: rest ->
                collect(i - 1)(thunk(suffix("?"))(Ashes.Text.fromInt(i)) :: rest)

let heads =
    [2
    |> fresh
    |> suffix, suffix("#")]

let viaHead =
    match heads with
        | [] ->
            thunk(suffix("none"))("")
        | h :: _ -> thunk(h)("h")

let fs = collect(100000)([])

let count = noise(1000)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let usedLength =
    Unit
    |> usedThunk
    |> Ashes.Text.byteLength

Ashes.IO.print(runUnits(fs) + viaHead(Unit) + Ashes.Text.fromInt(count) + " " + Ashes.Text.fromInt(usedLength))
