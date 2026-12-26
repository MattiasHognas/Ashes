// expect: 5 2t:7,6,5,4,3,2,1 20917 1000
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let apply n f = f(n)

let mk =
    given (v) ->
        let names = churn(5 + v % 7)([])
        in
            match v % 4 with
                | 0 -> Name(Ashes.Text.fromInt(v) + "n")
                | 1 ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Jobs
                | 2 ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Two(Ashes.Text.fromInt(v) + "t")
                | _ -> Name("e")

let apply2 n f = apply(n)(f)

let recursive loop n acc =
    match n with
        | 0 -> acc
        | _ ->
            let r =
                apply2(n)(given (v) -> mk(v))
            in
                loop(n - 1)(acc + Ashes.Text.byteLength(show(r)))

let e =
    apply2(2)(given (v) -> mk(v))

let total = loop(0)(0) + loop(1)(0) + loop(2)(0) + loop(2000)(0)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + show(e) + " " + Ashes.Text.fromInt(total) + " " + Ashes.Text.fromInt(burned))
