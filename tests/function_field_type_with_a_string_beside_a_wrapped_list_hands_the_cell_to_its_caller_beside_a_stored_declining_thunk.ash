// expect: 5 83891 1000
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
    | Name(Str)
    | Count(Int)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Empty
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + sumLen(r)

let app f = f(0)

let app2 f = app(f)

let mk =
    given (v) ->
        let names = churn(5 + v)([])
        in
            match v % 5 with
                | 0 -> Name(Ashes.Text.fromInt(v) + "n")
                | 1 -> Count(v * 3)
                | 2 ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Jobs
                | 3 ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Two(Ashes.Text.fromInt(v) + "t")
                | _ -> Empty

let mkJobs =
    given (v) ->
        let names = churn(5 + v)([])
        in
            names
            |> Ashes.Collection.List.reverse
            |> Jobs

let run a k =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s) + k
        | Count(n) -> n + k
        | Jobs(js) -> sumLen(js) + k
        | Two(s, js) -> Ashes.Text.byteLength(s) + sumLen(js) + k
        | Empty -> k
        | Fn(f) -> f(k)

let recursive loop i acc =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + run(app(mk))(i) + run(mk(i))(1) + run(app2(mkJobs))(i) + run(mkJobs(i))(2))

let c = mk(3)

let e =
    app2(given (v) -> mk(3))

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(Ashes.Text.fromInt(0
|> usedThunk
|> Ashes.Text.length) + " " + Ashes.Text.fromInt(loop(0)(0) + loop(2)(0) + loop(200)(0) + run(c)(12) + run(e)(12)) + " " + Ashes.Text.fromInt(burned))
