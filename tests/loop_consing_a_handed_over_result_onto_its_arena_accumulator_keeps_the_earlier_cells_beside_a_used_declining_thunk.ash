// expect: used! 0n|3t:8,7,6,5,4,3,2,1;5n;0n#1000
// A loop asks viaCapture for its result whole (a type with a function field and a list field) and
// keeps the handed-over cell in an owned slot, released as the predecessor one iteration later. The
// cell is consed onto the loop's arena accumulator without a reference of its own, so the
// predecessor release has to see that the name bound to the result reaches the accumulator. Beside a
// used declining thunk.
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

let mk =
    given (v) ->
        let names = churn(5 + v)([])
        in
            match v % 5 with
                | 0 -> Name(Ashes.Text.fromInt(v) + "n")
                | 2 ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Jobs
                | 4 ->
                    Fn(given (x) -> x + v)
                | _ ->
                    names
                    |> Ashes.Collection.List.reverse
                    |> Two(Ashes.Text.fromInt(v) + "t")

let show a =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Text.byteLength(s) + Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let app f = f(0)

let captureInResult n =
    Fn(given (x) ->
        x + weight(mk(n)))

let viaCapture n =
    (let r = mk(n)
    in
        let f =
            given (v) -> r
        in app(f))

let recursive loop i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            if i % 5 == 0
            then loop(i + 1)(n)(x :: acc)
            else loop(i + 1)(n)(acc)

let l2 = loop(0)(2)([])

let lb = loop(0)(12)([])

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.join(";")(Ashes.Collection.List.map(show)(l2)) + "|" + Ashes.Text.join(";")(Ashes.Collection.List.map(show)(lb)) + "#" + Ashes.Text.fromInt(burned))
