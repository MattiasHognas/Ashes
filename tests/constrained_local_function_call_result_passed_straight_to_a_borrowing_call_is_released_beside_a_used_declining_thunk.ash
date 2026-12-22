// expect: used! 1000 1000 ab1!40 ab7!40
// A function returning the applied closure of a local trait-constrained function, a counted
// closure its caller owns, called as the argument of a call that only applies it: the closure is
// released once the call's result is settled. The strings the results carry are kept across the
// iterations and read after further allocations. Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let make (xs: List(Str)) =
    (let tag =
        match xs with
            | h :: _ -> h + "!"
            | [] -> "none"
    in
        let pairUp x = (x + x, tag)
        in
            let keep (h: Int -> (Int, Str)) = h
            in keep(pairUp))

let ap (h: Int -> (Int, Str)) = h(20)

let recursive loop i acc =
    if i == 0
    then acc
    else
        match ["ab" + Ashes.Text.fromInt(i), "cd"]
        |> make
        |> ap with
            | (v, t) -> loop(i - 1)(t + Ashes.Text.fromInt(v) :: acc)

let kept = loop(1000)([])

let single =
    match ["ab" + Ashes.Text.fromInt(7), "cd"]
    |> make
    |> ap with
        | (v, t) -> t + Ashes.Text.fromInt(v)

let noise = churn(1000)([])

let first =
    match kept with
        | t :: _ -> t
        | [] -> "empty"

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(kept)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + first + " " + single)
