// expect: used! |1t,6,5,4,3,2,1|6t,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;3t,8,7,6,5,4,3,2,1;1t,6,5,4,3,2,1#1000#6t,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;3t,8,7,6,5,4,3,2,1;1t,6,5,4,3,2,1|3t:8,7,6,5,4,3,2,1;3t,8,7,6,5,4,3,2,1;1t:6,5,4,3,2,1;1t,6,5,4,3,2,1#1000#3t:8,7,6,5,4,3,2,1;3t,8,7,6,5,4,3,2,1;1t:6,5,4,3,2,1;1t,6,5,4,3,2,1|6t,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;9;7#1000#6t,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;9;7|1,2,3;1,2,3;1,2,3;1,2,3#1000#1,2,3;1,2,3;1,2,3;1,2,3|1242856|994352|500000
// A let built from the parts of a handed-over result, or over a fresh list, is followed by an if or
// a match whose branches make the self calls. When every one of them puts the value onto the arena
// accumulator, the kept cell (or the fresh list) is copied into the arena before the branches and
// released: branches that keep different parts, one that ends the loop with the value, and one
// loop where a branch keeps only a text worked out from it.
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

let recursive loopIf i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            match x with
                | Two(s, js) ->
                    let z = Jobs(s :: js)
                    in
                        if i % 2 == 0
                        then loopIf(i + 1)(n)(z :: x :: acc)
                        else loopIf(i + 1)(n)(z :: acc)
                | _ -> loopIf(i + 1)(n)(acc)

let recursive loopMatch i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            match x with
                | Two(s, js) ->
                    let z = Jobs(s :: js)
                    in
                        match z with
                            | Jobs(first :: rest) ->
                                if i > 60000
                                then z :: x :: acc
                                else loopMatch(i + 1)(n)(Two(first)(rest) :: z :: acc)
                            | _ -> loopMatch(i + 1)(n)(x :: acc)
                | _ -> loopMatch(i + 1)(n)(acc)

let recursive loopSome i n acc =
    if i == n
    then acc
    else
        let x = viaCapture(i % 7)
        in
            match x with
                | Two(s, js) ->
                    let z = Jobs(s :: js)
                    in
                        if i % 2 == 0
                        then loopSome(i + 1)(n)(z :: x :: acc)
                        else
                            loopSome(i + 1)(n)(Name(z
                            |> weight
                            |> Ashes.Text.fromInt) :: acc)
                | _ -> loopSome(i + 1)(n)(acc)

let recursive loopFresh i n acc =
    if i == n
    then acc
    else
        let w =
            []
            |> churn(3)
            |> Jobs
        in
            if i % 2 == 0
            then loopFresh(i + 1)(n)(w :: acc)
            else
                loopFresh(i + 1)(n)(w :: Name(show(w)) :: w :: acc)

let afterBurn xs =
    (let noise = burn(1000)([])
    in
        showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + "#" + showAll(xs))

Ashes.IO.print(usedThunk(Unit) + " " + showAll(loopIf(0)(0)([])) + "|" + showAll(loopIf(0)(2)([])) + "|" + afterBurn(loopIf(0)(7)([])) + "|" + afterBurn(loopMatch(0)(4)([])) + "|" + afterBurn(loopSome(0)(7)([])) + "|" + afterBurn(loopFresh(0)(2)([])) + "|" + Ashes.Text.fromInt(total(loopIf(0)(100000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopMatch(0)(100000)([]))(0)) + "|" + Ashes.Text.fromInt(total(loopFresh(0)(50000)([]))(0)))
