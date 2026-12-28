// expect: used! a a a a 0 a a 1,2 1 1 1: 1,2 8 1 1:2,3 1,2 22870
// A loop matches a list or a pair it bound to a name and hands the next turn a cell over the head
// or an element. Beside a stored declining thunk the cell stays in the arena and the reference taken
// for it has an owned slot; the back edge released that reference behind an arena copy as well, so
// the slot released a freed text one turn later. The slot alone releases it now.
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

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let recursive paired i n last =
    if i == n
    then show(last)
    else
        let w = (Ashes.Text.fromInt(i), churn(2)([]))
        in
            match w with
                | (s, js) -> paired(i + 1)(n)(Name(s))

let recursive headed i n last =
    if i == n
    then show(last)
    else
        let w = churn(i % 4)([])
        in
            match w with
                | s :: js -> headed(i + 1)(n)(Name(s))
                | [] -> headed(i + 1)(n)(last)

let recursive tailed i n last =
    if i == n
    then show(last)
    else
        let w = churn(i % 4)([])
        in
            match w with
                | s :: js ->
                    if i % 2 == 0
                    then tailed(i + 1)(n)(Jobs(js))
                    else
                        js
                        |> Two(s)
                        |> tailed(i + 1)(n)
                | [] -> tailed(i + 1)(n)(last)

let recursive second i n last =
    if i == n
    then show(last)
    else
        let w = (Ashes.Text.fromInt(i), churn(2)([]))
        in
            match w with
                | (s, js) ->
                    if i % 3 == 0
                    then second(i + 1)(n)(Jobs(js))
                    else second(i + 1)(n)(last)

let round n = paired(0)(n)(Name("a")) + " " + headed(0)(n)(Name("a")) + " " + tailed(0)(n)(Name("a")) + " " + second(0)(n)(Name("a"))

let recursive rounds i n acc =
    if i == n
    then acc
    else
        rounds(i + 1)(n)(acc + Ashes.Text.byteLength(round(i % 23)))

Ashes.IO.print(usedThunk(Unit) + " " + round(0) + " " + round(1) + " " + round(2) + " " + round(9) + " " + Ashes.Text.fromInt(rounds(0)(2000)(0)))
