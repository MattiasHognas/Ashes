// expect: 88898 20000used!
// Each step of a loop matches a call returning the caller's 20,000 element list and calls a closure
// over its rest: the closure refers to the rest, so a step costs the same however long the list is.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

let hold (xs: List(Str)) = xs

let first f =
    Unit
    |> f
    |> Ashes.Text.length

// one: the call returns the existing list; the arm returns a closure over its rest.
let one (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            given (u: Unit) ->
                match rest with
                    | [] -> x
                    | y :: _ -> y
        | [] ->
            given (u: Unit) -> "e"

let recursive walk (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | _ :: rest ->
            walk(rest)(acc + first(one(xs)))

let recursive again (i: Int) (xs: List(Str)) (acc: Int) =
    if i <= 0
    then acc
    else
        again(i - 1)(xs)(acc + first(one(xs)))

let big = build(20000)([])

Ashes.Text.fromInt(walk(big)(0)) + " " + Ashes.Text.fromInt(again(20000)(big)(0)) + usedThunk(0) |> Ashes.IO.print
