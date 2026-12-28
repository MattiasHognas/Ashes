// expect: used! ct0|c c1,2|ct0 mle.1|cl c|ct0 ct0|c ct1|c c1,2|ct1 mlxe.1,2|clx c1|ct1 ct1|c ct7|c c1,2|ct7 mlxxxxxxxe.1,2|clxxxxxxx c1|ct7 c|c1,2,3 955535
// A loop whose exit builds a constructor over cells of fresh lists and texts, of a type that stays in
// the arena: the constructor is what the loop returns, so each value a slot alone owns is copied
// into it and released there, as in a function that is no loop. Beside it an exit that takes a cell
// a successor built, and a loop with two exits.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type H =
    | Cell(List(Str))
    | Mix(Str, List(Str))
    | Fn(Int -> Int)

type Pr =
    | Pr(H, H)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let text n = "t" + Ashes.Text.fromInt(n)

let join = Ashes.Text.join(",")

let showH h =
    match h with
        | Cell(js) -> "c" + join(js)
        | Mix(s, js) -> "m" + s + "." + join(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let showPr p =
    match p with
        | Pr(a, b) -> showH(a) + "|" + showH(b)

let recursive literal i n =
    if i == n
    then Pr(Cell([text(i)]))(Cell([]))
    else literal(i + 1)(n)

let recursive built i n =
    if i == n
    then
        Pr([]
        |> churn(2)
        |> Cell)(Cell([text(i)]))
    else built(i + 1)(n)

let recursive mixed i n label =
    if i == n
    then
        Pr([]
        |> churn(1 + n % 3)
        |> Mix(label + "e"))(Cell([label]))
    else mixed(i + 1)(n)(label + "x")

let recursive carried i n last =
    if i == n
    then Pr(last)(Cell([text(i)]))
    else
        []
        |> churn(1 + i % 2)
        |> Cell
        |> carried(i + 1)(n)

let recursive eitherExit i n =
    if i == n
    then Pr(Cell([text(i)]))(Cell([]))
    else
        if i > 4
        then
            []
            |> churn(3)
            |> Cell
            |> Pr(Cell([]))
        else eitherExit(i + 1)(n)

let round n =
    showPr(literal(0)(n)) + " " + showPr(built(0)(n)) + " " + showPr(mixed(0)(n)("l")) + " " + showPr(carried(0)(n)(Cell([]))) + " " + showPr(eitherExit(0)(n))

let recursive rounds i n acc =
    if i == n
    then acc
    else
        rounds(i + 1)(n)(acc + Ashes.Text.byteLength(round(i % 9)))

Ashes.IO.print(usedThunk(Unit) + " " + round(0) + " " + round(1) + " " + round(7) + " " + Ashes.Text.fromInt(rounds(0)(20000)(0)))
