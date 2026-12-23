// expect: used! 1p1w/1/;1w/1p/1;5p5w/1/2,3,4,5;5w/5p/1,2,3,4,5;4p4w/1/2,3,4;4w/4p/1,2,3,4;2p2w/1/2;2w/2p/1,2;1p1w/1/;1w/1p/1|114286|q/4k/1,2,3,44k1,2,3,41000|65k1,2,3,4,51000|2v1,22v1,22z|5|0|53|1615090
// `Wrap` holds two heap values besides strings, in a type that also has a function constructor. The
// function building it keeps the fields in owned slots; asked by its caller, it hands over a
// counted cell with references of its own to every field and releases the slots. The same tuple in
// both fields of `Pair`, a value read again after the call that wrapped it, and a loop that conses
// the parts matched out of the cell onto its accumulator.
// Beside a stored declining thunk.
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

let showAll xs =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(";")

type W =
    | Wrap(Maybe(Str), (Str, List(Str)))
    | Act(Int -> Int)

let mkW n =
    if n % 3 == 0
    then
        Act(given (x) -> x + n)
    else Wrap(Some(Ashes.Text.fromInt(n) + "w"))((Ashes.Text.fromInt(n) + "p", churn(n)([])))

let viaW n =
    (let r = mkW(n)
    in
        let f =
            given (v) -> r
        in app(f))

let showW w =
    match w with
        | Wrap(Some(s), (p, js)) -> s + "/" + p + "/" + Ashes.Text.join(",")(js)
        | Wrap(None, (p, js)) -> "-/" + p
        | Act(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let around m t k =
    if k % 2 == 0
    then Wrap(m)(t)
    else
        Act(given (x) -> x + k)

type V =
    | Pair((Str, List(Str)), (Str, List(Str)), Str)
    | Run(Int -> Int)

let twice n =
    if n % 4 == 3
    then
        Run(given (x) -> x + n)
    else
        let t = (Ashes.Text.fromInt(n) + "v", churn(n)([]))
        in Pair(t)(t)(Ashes.Text.fromInt(n) + "z")

let showV v =
    match v with
        | Pair((a, b), (c, d), e) -> a + Ashes.Text.join(",")(b) + c + Ashes.Text.join(",")(d) + e
        | Run(f) ->
            2
            |> f
            |> Ashes.Text.fromInt

let recursive go i n total =
    if i == n
    then total
    else
        let v = twice(i % 9)
        in
            let t = (Ashes.Text.fromInt(i) + "k", churn(i % 5)([]))
            in
                let w =
                    around(i
                    |> Ashes.Text.fromInt
                    |> Some)(t)(i)
                in
                    let noise = burn(20)([])
                    in go(i + 1)(n)(total + Ashes.Text.byteLength(showV(v) + showW(w) + showW(w) + showV(v) + Ashes.Text.join("")(noise)))

let keep n =
    (let t = (Ashes.Text.fromInt(n) + "k", churn(n)([]))
    in
        let w = around(Some("q"))(t)(n)
        in
            let noise = burn(1000)([])
            in
                match t with
                    | (s, js) ->
                        showW(w) + s + Ashes.Text.join(",")(js) + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))

let recursive loopW i n acc =
    if i == n
    then acc
    else
        let x = viaW(i % 7)
        in
            match x with
                | Wrap(Some(s), (p, h :: t)) -> loopW(i + 1)(n)(Wrap(Some(p + s))((h, t)) :: x :: acc)
                | Wrap(m, (p, js)) -> loopW(i + 1)(n)(Wrap(m)((p, p :: js)) :: acc)
                | _ -> loopW(i + 1)(n)(acc)

let recursive count xs acc =
    match xs with
        | [] -> acc
        | _ :: rest -> count(rest)(acc + 1)

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.join(";")([]
|> loopW(0)(9)
|> Ashes.Collection.List.map(showW)) + "|" + Ashes.Text.fromInt(count(loopW(0)(100000)([]))(0)) + "|" + keep(4) + "|" + keep(5) + "|" + showV(twice(2)) + "|" + showV(twice(3)) + "|" + Ashes.Text.fromInt(go(0)(0)(0)) + "|" + Ashes.Text.fromInt(go(0)(1)(0)) + "|" + Ashes.Text.fromInt(go(0)(20000)(0)))
