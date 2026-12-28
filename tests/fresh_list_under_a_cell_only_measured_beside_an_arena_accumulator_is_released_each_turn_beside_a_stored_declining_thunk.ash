// expect: used! 0 0 0 0 0 1 1 0 1 5 2 2 1 2 11 100000 100000 66666 100000 599999 0 0 0 0 5 1 0 1 11 2 1 2 18 3 2 3 54 9 6 9 599 100 66 100 2893 0 0 0 0 5 1 0 1 11 2 1 2 18 3 2 3 54 9 6 9 599 100 66 100 
// A fresh list under a cell that is only measured, in a loop whose accumulator stays in the arena:
// the number holds nothing of the list, and the list was stored again unreleased, one a turn. Beside
// it the loops whose successor does hold the list, under the cell's name or in a
// text a call made from it, which keep theirs.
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

let firstOf r =
    match r with
        | Jobs(h :: _) -> h
        | Two(s, _) -> s
        | _ -> "-"

let keep r =
    match r with
        | Jobs(js) -> Two("kept")(js)
        | other -> other

let recursive weighed i n acc =
    if i == n
    then acc
    else
        let size =
            []
            |> churn(1 + i % 3)
            |> Jobs
            |> weight
        in
            weighed(i + 1)(n)(Name(Ashes.Text.fromInt(size)) :: acc)

let recursive inline i n acc =
    if i == n
    then acc
    else
        inline(i + 1)(n)(Name(Ashes.Text.fromInt(weight([]
        |> churn(i % 4)
        |> Two("t")) + i % 2)) :: acc)

let recursive sometimes i n acc =
    if i == n
    then acc
    else
        if i % 3 == 0
        then sometimes(i + 1)(n)(acc)
        else
            let size =
                []
                |> churn(i % 3)
                |> Jobs
                |> weight
            in
                if i % 3 == 1
                then
                    sometimes(i + 1)(n)(Name(Ashes.Text.fromInt(size)) :: acc)
                else
                    sometimes(i + 1)(n)(Jobs(churn(1)([])) :: acc)

let recursive first i n acc =
    if i == n
    then acc
    else
        let h =
            []
            |> churn(1 + i % 3)
            |> Jobs
            |> firstOf
        in first(i + 1)(n)(Name(h) :: acc)

let recursive kept i n acc =
    if i == n
    then acc
    else
        let w =
            []
            |> churn(i % 3)
            |> Jobs
            |> keep
        in
            kept(i + 1)(n)(Name(w
            |> weight
            |> Ashes.Text.fromInt) :: w :: acc)

let round n =
    [total(weighed(0)(n)([]))(0), total(inline(0)(n)([]))(0), total(sometimes(0)(n)([]))(0), total(first(0)(n)([]))(0), total(kept(0)(n)([]))(0)]

let recursive rounds ns acc =
    match ns with
        | [] -> acc
        | n :: rest -> rounds(rest)(weighed(0)(n)([]) :: sometimes(0)(n)([]) :: first(0)(n)([]) :: kept(0)(n)([]) :: acc)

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
