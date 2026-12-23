// expect: used! 2749 8538 2000 32464
// The declining helper is used: called once, its result printed before the rest.
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

let wrap n =
    (let r = viaCapture(n)
    in
        Fn(given (x) -> x + weight(r)))

let wrapF n =
    (let r = captureInResult(n)
    in
        Fn(given (x) -> x + weight(r)))

let tag s x = Ashes.Text.byteLength(s) + weight(x)

let labelled n =
    (let r = viaCapture(n)
    in
        Fn(given (x) -> x + tag("ab" + Ashes.Text.fromInt(n))(r) + weight(r)))

let pickOne f n = f(n)

let recursive go i n acc =
    if i == n
    then acc
    else
        go(i + 1)(n)(acc + weight(wrap(i % 7)) + weight(labelled(i % 5)) + weight(pickOne(wrapF)(i % 6)))

let recursive keep i acc =
    if i == 0
    then acc
    else keep(i - 1)(wrap(i % 7) :: labelled(i % 5) :: pickOne(wrap)(i) :: acc)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc * 3 % 100003 + weight(x))

let held = keep(9)([])

let noise = burn(2000)([])

let text n = Ashes.Text.fromInt(n)

Ashes.IO.print(usedThunk(Unit) + " " + text(go(0)(100)(0)) + " " + text(total(held)(1)) + " " + text(Ashes.Collection.List.length(noise)) + " " + text(total(held)(2)))
