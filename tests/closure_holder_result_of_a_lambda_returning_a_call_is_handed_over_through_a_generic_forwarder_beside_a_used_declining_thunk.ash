// expect: 5 8,7,6,5,4,3,2,1 30891 1000
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Jobs(List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let mk =
    given (v) ->
        []
        |> churn(5 + v % 7)
        |> Ashes.Collection.List.reverse
        |> Jobs

let show a =
    match a with
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let app f = f(0)

let recursive loop n acc =
    match n with
        | 0 -> acc
        | _ ->
            let r =
                app(given (v) -> mk(v + n))
            in
                loop(n - 1)(acc + Ashes.Text.byteLength(show(r)))

let e =
    app(given (v) -> mk(v + 3))

let total = loop(0)(0) + loop(1)(0) + loop(2)(0) + loop(2000)(0)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + show(e) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(burned))
