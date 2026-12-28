// expect: used! 0 0 0 0 2 0 4 1 5 1 8 4 250000 74999 400000 200000 0 0 0 0 1 3 0 2 4 6 1 5 5 9 2 7 17 27 7 22 200 300 74 250 2893 0 0 0 0 1 3 0 2 4 6 1 5 5 9 2 7 17 27 7 22 200 300 74 250 
// A fresh list written into a cell a loop matches at once, with a part matched out of it put into
// the accumulator, which stays in the arena: on every turn, on some turns beside turns that only
// measure it, or with its tail shared with a list the loop keeps. The list waited in a slot holding
// one turn's value, and the next turn's store lost it.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sizes xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> sizes(rest)(acc + Ashes.Text.byteLength(x))

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> sizes(js)(0)
        | Two(s, js) -> Ashes.Text.byteLength(s) + sizes(js)(0)
        | Fn(f) -> f(0)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let recursive matched i n acc =
    if i == n
    then acc
    else
        match []
        |> churn(1 + i % 2)
        |> Jobs with
            | Jobs(js) ->
                matched(i + 1)(n)(Name(0
                |> sizes(js)
                |> Ashes.Text.fromInt) :: Jobs(js) :: acc)
            | other -> matched(i + 1)(n)(other :: acc)

let recursive sometimes i n acc =
    if i == n
    then acc
    else
        if i % 4 == 3
        then sometimes(i + 1)(n)(acc)
        else
            match []
            |> churn(i % 3)
            |> Two("t") with
                | Two(s, js) ->
                    if i % 4 == 0
                    then sometimes(i + 1)(n)(Jobs(js) :: acc)
                    else
                        sometimes(i + 1)(n)(Name(0
                        |> sizes(js)
                        |> Ashes.Text.fromInt) :: acc)
                | other -> sometimes(i + 1)(n)(acc)

let recursive tails i n base acc =
    if i == n
    then acc
    else
        match Jobs(Ashes.Text.fromInt(i % 7) :: base) with
            | Jobs(h :: t) -> tails(i + 1)(n)(base)(Two(h)(t) :: acc)
            | other -> tails(i + 1)(n)(base)(other :: acc)

let recursive twice i n acc =
    if i == n
    then acc
    else
        match []
        |> churn(i % 2)
        |> Two("a") with
            | Two(s, js) ->
                match js
                |> churn(1)
                |> Jobs with
                    | Jobs(ks) -> twice(i + 1)(n)(Jobs(ks) :: Jobs(js) :: acc)
                    | other -> twice(i + 1)(n)(other :: acc)
            | other -> twice(i + 1)(n)(other :: acc)

let round n =
    [total(matched(0)(n)([]))(0), total(sometimes(0)(n)([]))(0), total(tails(0)(n)(churn(3)([]))([]))(0), total(twice(0)(n)([]))(0)]

let recursive rounds ns acc =
    match ns with
        | [] -> acc
        | n :: rest ->
            rounds(rest)(matched(0)(n)([]) :: sometimes(0)(n)([]) :: tails(0)(n)(churn(2)([]))([]) :: twice(0)(n)([]) :: acc)

let recursive sums xss acc =
    match xss with
        | [] -> acc
        | xs :: rest ->
            sums(rest)(Ashes.Text.fromInt(total(xs)(0)) + " " + acc)

let recursive shown ns =
    match ns with
        | [] -> ""
        | n :: rest -> Ashes.Text.fromInt(n) + " " + shown(rest)

let held = rounds([0, 1, 2, 3, 9, 100])([])

let noise = churn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + shown(round(0)) + shown(round(1)) + shown(round(2)) + shown(round(100000)) + sums(held)("") + Ashes.Text.fromInt(sizes(noise)(0)) + " " + sums(held)(""))
