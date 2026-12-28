// expect: used! 1;1,2#1000#1;1,2|s:1,2;0m:1#1000#s:1,2;0m:1|1,2;4m:1#1000#1,2;4m:1|1;19999m:1,2#1000#1;19999m:1,2
// Two counted parameters take turns: each self call replaces one by a call's result over parts of
// the other, and the loop returns both in a list. The parts are kept while a cell holds them. The
// arena list returned holds a reference to each parameter that only its caller could release.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Jobs(List(Str))
    | Two(Str, List(Str))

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

let show a =
    match a with
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)

let showAll xs =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(";")

let recursive loopShift i n older last =
    if i == n
    then [older, last]
    else
        i
        |> mix(older)
        |> loopShift(i + 1)(n)(swap(last))

let afterBurn xs =
    (let noise = churn(1000)([])
    in
        showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(xs))

let start n =
    []
    |> churn(n)
    |> Jobs

Ashes.IO.print(usedThunk(Unit) + " " + afterBurn(2
|> start
|> loopShift(0)(0)(start(1))) + "|" + afterBurn(2
|> start
|> loopShift(0)(1)(start(1))) + "|" + afterBurn(2
|> start
|> loopShift(0)(5)(start(1))) + "|" + afterBurn(2
|> start
|> loopShift(0)(20000)(start(1))))
