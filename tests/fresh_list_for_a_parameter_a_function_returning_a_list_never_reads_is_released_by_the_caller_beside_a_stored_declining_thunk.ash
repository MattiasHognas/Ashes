// expect: used! ca; c1;c1; c0; 1,2/ cb;c1,2; ca; c1;c1; c3; 1,2/ cb;c1,2,3; 560000
// A fresh list passed for a parameter the function never reads, where the function returns a list
// and so is called through the copy compiled for its element type: nothing holds the argument, not
// even a stage's environment, so the caller releases it. Beside it a loop that does read the
// parameter at its exit, whose result keeps the list.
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
    | Jobs(List(Str))
    | Two(Str, List(Str))

type H =
    | Cell(List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let join = Ashes.Text.join(",")

let showR r =
    match r with
        | Jobs(js) -> join(js)
        | Two(s, js) -> s + ":" + join(js)

let recursive showRs rs s =
    match rs with
        | [] -> s
        | r :: rest -> showRs(rest)(s + showR(r) + "/")

let showH h =
    match h with
        | Cell(js) -> "c" + join(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let recursive showHs hs s =
    match hs with
        | [] -> s
        | h :: rest -> showHs(rest)(s + showH(h) + ";")

let recursive replaced i n prev held =
    if i == n
    then [held]
    else
        replaced(i + 1)(n)(churn(1 + i % 3)([]))(held)

let recursive replacedLast i n held prev =
    if i == n
    then [held, held]
    else
        []
        |> churn(1 + i % 3)
        |> replacedLast(i + 1)(n)(held)

let ignored prev held = [held]

let recursive counted i n prev held =
    if i == n
    then [held]
    else
        counted(i + 1)(n)(churn(1 + i % 3)([]))(held)

let recursive read i n prev held =
    if i == n
    then [held, Cell(prev)]
    else
        read(i + 1)(n)(churn(1 + i % 3)([]))(held)

let round n =
    showHs(replaced(0)(n)(churn(2)([]))(Cell(["a"])))("") + " " + showHs([]
    |> churn(3)
    |> replacedLast(0)(n)([]
    |> churn(1)
    |> Cell))("") + " " + showHs(ignored(churn(2)([]))(Cell([Ashes.Text.fromInt(n)])))("") + " " + showRs([]
    |> churn(2)
    |> Jobs
    |> counted(0)(n)(churn(2)([])))("") + " " + showHs(read(0)(n)(churn(2)([]))(Cell(["b"])))("")

let recursive rounds i n acc =
    if i == n
    then acc
    else
        rounds(i + 1)(n)(acc + Ashes.Text.byteLength(round(i % 4)))

Ashes.IO.print(usedThunk(Unit) + " " + round(0) + " " + round(3) + " " + Ashes.Text.fromInt(rounds(0)(20000)(0)))
