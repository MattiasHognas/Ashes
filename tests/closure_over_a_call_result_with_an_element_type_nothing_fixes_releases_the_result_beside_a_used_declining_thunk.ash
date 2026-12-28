// expect: used! 518 640000 0 6 14 | 518 640000 0 6 14 | text 5 3 0 1000
// A call's result holds a list of empty lists whose element type nothing in the program fixes, beside
// a map. A closure returned over its parts owns them, so the result is released. Functions the
// program uses at two types, and an error type nothing fixes, stay as they are. Loops of 0, 1, 2
// and 100,000 iterations keep every closure in a list, called twice after 1,000 further allocations.
// Beside a used declining thunk: the thunk is only called, never stored.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive drive i m acc =
    if i == 0
    then (m, acc)
    else
        drive(i - 1)(Ashes.Collection.Map.setInt(i)(i * 3)(m))([] :: acc)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let look k m =
    match Ashes.Collection.Map.getInt(k)(m) with
        | Some(v) -> v
        | None -> 0

let overBoth (n: Int) =
    match drive(n)(Ashes.Collection.Map.empty)([]) with
        | (m, acc) ->
            given (k: Int) -> look(k)(m) + Ashes.Collection.List.length(acc)

let overList (n: Int) =
    match drive(n)(Ashes.Collection.Map.empty)([]) with
        | (_, acc) ->
            given (k: Int) -> k + Ashes.Collection.List.length(acc)

let pairUp x n = (x :: [], n)

let first p =
    match p with
        | (x :: _, _) -> x
        | ([], _) -> "none"

let firstNumber p =
    match p with
        | (x :: _, n) -> x + n
        | ([], n) -> n

let attempt n =
    if n > 0
    then Ok(n)
    else Error([])

let settle n =
    match attempt(n) with
        | Ok(v) -> v
        | Error(e) -> -Ashes.Collection.List.length(e)

let recursive keep (i: Int) acc =
    if i <= 0
    then acc
    else keep(i - 1)(overBoth(i % 5) :: overList(i % 3) :: acc)

let recursive total fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> total(rest)(acc + f(1))

let kept = keep(100000)([])

let one = overBoth(100)

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(one(7) + one(99)) + " " + Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(total(keep(0)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(1)([]))(0)) + " " + Ashes.Text.fromInt(total(keep(2)([]))(0))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " | " + first(pairUp("text")(1)) + " " + Ashes.Text.fromInt(1
|> pairUp(4)
|> firstNumber) + " " + Ashes.Text.fromInt(settle(3)) + " " + Ashes.Text.fromInt(settle(0)) + " " + Ashes.Text.fromInt(noise))
