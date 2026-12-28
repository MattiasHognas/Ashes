// expect: used! 9555970 36400 9 105 9 4 | 9555970 36400 9 105 9 4 1000
// A loop whose exit puts its two parameters into a list or a constructor. The return copies that
// value, and the copy takes a reference to each: the ones the exit took itself are not left behind.
// 0, 1, 2 and 5 rounds, one exit and two, the parameters given by the caller used again, 20,000
// results kept in a list and read twice after 1,000 further allocations.
// Beside a declining thunk that data keeps.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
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

type Both =
    | Both(R, R)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let swap r =
    match r with
        | Jobs(js) -> Two("s")(js)
        | Two(s, js) -> Jobs(js)

let mix r n =
    match r with
        | Jobs(js) -> Two(Ashes.Text.fromInt(n) + "m")(js)
        | Two(s, js) ->
            if n % 3 == 0
            then Two(s + "+")(js)
            else
                []
                |> churn(2)
                |> Jobs

let size a =
    match a with
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Text.length(s) * 10 + Ashes.Collection.List.length(js)

let recursive sizes xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> sizes(rest)(acc * 7 + size(x))

let recursive shift i n older last =
    if i == n
    then [older, last]
    else
        i
        |> mix(older)
        |> shift(i + 1)(n)(swap(last))

let recursive turned i n older last =
    if i == n
    then [older, last]
    else
        if i == 3
        then [last, older, last]
        else
            i
            |> mix(older)
            |> turned(i + 1)(n)(swap(last))

let recursive held i n older last =
    if i == n
    then Both(older)(last)
    else
        i
        |> mix(older)
        |> held(i + 1)(n)(swap(last))

let bothSizes b =
    match b with
        | Both(x, y) -> size(x) * 7 + size(y)

let start n =
    []
    |> churn(n)
    |> Jobs

let shared = start(4)

let recursive keep i acc =
    if i == 0
    then acc
    else
        keep(i - 1)(shift(0)(i % 6)(shared)(start(i % 3)) :: turned(0)(i % 6)(start(1))(shared) :: acc)

let recursive total xss acc =
    match xss with
        | [] -> acc
        | xs :: rest -> total(rest)(acc + sizes(xs)(0))

let recursive rounds i acc =
    if i == 0
    then acc
    else
        rounds(i - 1)(acc + bothSizes(2
        |> start
        |> held(0)(i % 6)(shared)))

let kept = keep(20000)([])

let noise =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show u =
    Ashes.Text.fromInt(total(kept)(0)) + " " + Ashes.Text.fromInt(rounds(600)(0)) + " " + Ashes.Text.fromInt(sizes(2
    |> start
    |> shift(0)(0)(start(1)))(0)) + " " + Ashes.Text.fromInt(sizes(2
    |> start
    |> shift(0)(1)(start(1)))(0)) + " " + Ashes.Text.fromInt(sizes(2
    |> start
    |> shift(0)(2)(start(1)))(0)) + " " + Ashes.Text.fromInt(size(shared))

Ashes.IO.print(usedThunk(0) + " " + show(Unit) + " | " + show(Unit) + " " + Ashes.Text.fromInt(noise))
