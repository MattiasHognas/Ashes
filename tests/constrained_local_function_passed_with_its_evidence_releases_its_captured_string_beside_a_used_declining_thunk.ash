// expect: used! 45893 40ab7! 1000
// A function-local string captured by a local trait-constrained function that is passed on with
// its evidence applied, the applied closure leaving the function: the applied closure holds a
// reference of its own, so the string is released with its let. Made in a loop, and once kept
// and called after further allocations. Beside a used declining thunk.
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
            | (v, t) -> loop(i - 1)(acc + v + Ashes.Text.byteLength(t))

let kept = make(["ab" + Ashes.Text.fromInt(7), "cd"])

let total = loop(1000)(0)

let noise = churn(1000)([])

match ap(kept) with
    | (v, t) ->
        Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(v) + t + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
