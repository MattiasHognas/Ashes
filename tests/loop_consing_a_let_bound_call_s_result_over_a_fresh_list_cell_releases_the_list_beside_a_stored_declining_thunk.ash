// expect: used! |kept:1,2|kept:1,2;kept:1,2#1000#kept:1,2;kept:1,2|t:1,2,3;t:1,2,3;t:1,2,3;1,2;1,2;1,2;t:1,2,3;t:1,2,3;t:1,2,3;1,2;1,2;1,2#1000#t:1,2,3;t:1,2,3;t:1,2,3;1,2;1,2;1,2;t:1,2,3;t:1,2,3;t:1,2,3;1,2;1,2;1,2|kept:1;1;x;1;kept:1;1#1000#kept:1;1;x;1;kept:1;1|400000|300000|90000
// A let binds a call's result over a cell of a type with a function constructor that holds a fresh
// list, and the self calls after it put the let's value onto the arena accumulator. The call may
// keep the list, so the cell takes an arena copy and the counted list is released at once: a call
// that keeps it, one that chooses between two, and cells in a list literal.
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

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(show(x)))

let keep r =
    match r with
        | Jobs(js) -> Two("kept")(js)
        | other -> other

let pick k a b =
    if k % 2 == 0
    then a
    else b

let firstOf r =
    match r with
        | Jobs(h :: _) -> h
        | _ -> "-"

let recursive loopKept i n acc =
    if i == n
    then acc
    else
        let w =
            []
            |> churn(2)
            |> Jobs
            |> keep
        in loopKept(i + 1)(n)(w :: acc)

let recursive loopPicked i n acc =
    if i == n
    then acc
    else
        let w =
            []
            |> churn(3)
            |> Two("t")
            |> keep
            |> pick(i)([]
            |> churn(2)
            |> Jobs)
        in
            let size = weight(w)
            in
                if size % 2 == 0
                then
                    loopPicked(i + 1)(n)(w :: Name(show(w)) :: w :: acc)
                else
                    loopPicked(i + 1)(n)(Name(show(w)) :: keep(w) :: acc)

let recursive loopNested i n acc =
    if i == n
    then acc
    else
        let ws =
            [Name("x")
            |> pick(i)([]
            |> churn(1)
            |> Jobs)
            |> keep, []
            |> churn(1)
            |> Jobs]
        in
            acc
            |> Ashes.Collection.List.append(ws)
            |> loopNested(i + 1)(n)

let afterBurn xs =
    (let noise = burn(1000)([])
    in
        showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(xs))

Ashes.IO.print(usedThunk(Unit) + " " + showAll(loopKept(0)(0)([])) + "|" + showAll(loopKept(0)(1)([])) + "|" + afterBurn(loopKept(0)(2)([])) + "|" + afterBurn(loopPicked(0)(4)([])) + "|" + afterBurn(loopNested(0)(3)([])) + "|" + Ashes.Text.fromInt(total(loopKept(0)(50000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopPicked(0)(20000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopNested(0)(20000)([]))(0)))
