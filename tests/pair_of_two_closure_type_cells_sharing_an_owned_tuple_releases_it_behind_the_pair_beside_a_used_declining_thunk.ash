// expect: used! 0 11 24 1133333 | a3/3s/1,2,3-/3s | -/1sa1/1s/1 -/2sa2/2s/1,2 -/3sa3/3s/1,2,3 | 1t:6,5,4,3,2,1;7,6,5,4,3,2,1 | 4 1000
// A function returns a pair of two cells of a type with a function field, both holding the same
// tuple. The pair is an arena value, so the references its cells borrow go to the caller, which
// releases them behind the pair: matched in a loop (0, 1, 2 and 100,000 times), returned through
// another function, and collected in a list, read after 1,000 further allocations.
// Beside a used declining thunk.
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

let sharedPair n =
    (let t = (Ashes.Text.fromInt(n) + "s", churn(n)([]))
    in (Wrap(Some("a" + Ashes.Text.fromInt(n)))(t), Wrap(None)(t)))

let pairText n =
    match sharedPair(n) with
        | (a, b) -> showW(a) + showW(b)

let passPair n = sharedPair(n)

let recursive loop i acc =
    if i == 0
    then acc
    else
        loop(i - 1)(acc + Ashes.Text.byteLength(pairText(i % 3)))

let recursive collected i acc =
    if i == 0
    then acc
    else collected(i - 1)(passPair(i) :: acc)

let recursive texts ps acc =
    match ps with
        | [] -> acc
        | (a, b) :: rest -> texts(rest)(acc + showW(b) + showW(a) + " ")

let shown n = [mk(n), viaCapture(n + 1)] |> showAll

let kept = passPair(3)

let many = collected(3)([])

let noise =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let late =
    match kept with
        | (a, b) -> showW(a) + showW(b)

let counts =
    Ashes.Text.join(" ")([0
    |> loop(0)
    |> Ashes.Text.fromInt, 0
    |> loop(1)
    |> Ashes.Text.fromInt, 0
    |> loop(2)
    |> Ashes.Text.fromInt, 0
    |> loop(100000)
    |> Ashes.Text.fromInt])

Ashes.IO.print(usedThunk(0) + " " + counts + " | " + late + " | " + texts(many)("") + "| " + shown(1) + " | " + showW(viaW(3)) + " " + Ashes.Text.fromInt(noise))
