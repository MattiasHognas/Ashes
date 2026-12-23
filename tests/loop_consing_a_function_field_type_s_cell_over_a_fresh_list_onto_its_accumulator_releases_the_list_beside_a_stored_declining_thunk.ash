// expect: used! |1,2,3|1,2,3;1,2,3|3t!:q,8,7,6,5,4,3,2,1;3t:8,7,6,5,4,3,2,1;1t!:q,6,5,4,3,2,1;1t:6,5,4,3,2,1|q,2;q,2;q,2;q,1;q,1;q,1;q,0;q,0;q,0#1000#q,2;q,2;q,2;q,1;q,1;q,1;q,0;q,0;q,0|500000|892820|386670
// `Jobs` over a list a call just built, consed onto an arena accumulator of a type with a function
// constructor. The cell takes an arena copy of the list and the counted one is released at once:
// built in the argument, from the parts of a handed-over result, bound by a let read again before
// the self call and consed twice.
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

let recursive loopFresh i n acc =
    if i == n
    then acc
    else
        loopFresh(i + 1)(n)(Jobs(churn(3)([])) :: acc)

let recursive loopPart i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            match x with
                | Two(s, js) ->
                    loopPart(i + 1)(n)(Two(s + "!")(Ashes.Collection.List.append(["q"])(js)) :: x :: acc)
                | _ -> loopPart(i + 1)(n)(acc)

let recursive loopLet i n acc =
    if i == n
    then acc
    else
        let w =
            [Ashes.Text.fromInt(i)]
            |> Ashes.Collection.List.append(["q"])
            |> Jobs
        in
            let k = weight(w)
            in
                loopLet(i + k - 1)(n)(w :: Name(show(w)) :: w :: acc)

let afterBurn n =
    (let kept = loopLet(0)(n)([])
    in
        let noise = burn(1000)([])
        in
            showAll(kept) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(kept))

Ashes.IO.print(usedThunk(Unit) + " " + showAll(loopFresh(0)(0)([])) + "|" + showAll(loopFresh(0)(1)([])) + "|" + showAll(loopFresh(0)(2)([])) + "|" + showAll(loopPart(0)(4)([])) + "|" + afterBurn(3) + "|" + Ashes.Text.fromInt(total(loopFresh(0)(100000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopPart(0)(50000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopLet(0)(20000)([]))(0)))
