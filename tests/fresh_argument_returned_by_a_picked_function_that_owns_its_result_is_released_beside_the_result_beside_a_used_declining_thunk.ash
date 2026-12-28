// expect: used! 0,6,48,376605/6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000|0,6,48,377177/6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000|0,6,48,366026/6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000|0,6,48,366026/6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000|0,6,48,366026/6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;1,2,3,4,5,6,7;1t:6,5,4,3,2,1;0n#1000|0,10,32,190882/lit6;lit5;lit4;lit3;lit2;lit1;lit0#1000
// A fresh value is handed to a function picked by a match, which returns it on one path. Joined
// with an arm that owns its cell, the function's result holds a reference of its own even when it
// is the argument, and says so to its caller; the caller took the argument for the result's one
// reference and never released it. The callees return the argument beside an owned call result,
// beside a let, always, only at the end of a loop, inside another cell, or never, in loops of zero,
// one, two and many iterations, with an argument read again after the call, and consed onto a
// loop's accumulator read after a thousand further allocations.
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

let app f = f(0)

let viaField n =
    (let pair = (mk(n), mk(n + 1))
    in
        app(given (v) ->
            match pair with
                | (a, _) -> a))

let pick r n =
    (let s = mk(n)
    in
        app(given (v) ->
            if n > 100
            then s
            else r))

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

let two r n =
    if n % 2 == 0
    then viaField(n)
    else r

let letMoved r n =
    (let v = viaCapture(n)
    in
        if n % 3 == 0
        then v
        else r)

let keepArg r n = r

let recursive around r n =
    if n <= 0
    then r
    else around(r)(n - 1)

let reversed r n =
    match r with
        | Jobs(js) ->
            js
            |> Ashes.Collection.List.reverse
            |> Jobs
        | Two(s, js) -> Two(s)(js)
        | other -> other

let lit r n = Name("lit" + Ashes.Text.fromInt(n))

let pickFn k =
    match k with
        | 0 -> two
        | 1 -> letMoved
        | 2 -> keepArg
        | 3 -> around
        | 4 -> reversed
        | _ -> lit

let readAgain k n =
    (let r = viaField(n)
    in
        let x = pickFn(k)(r)(n)
        in show(x) + show(r))

let recursive count (k: Int) (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        count(k)(i + 1)(n)(acc + Ashes.Text.byteLength(i % 13
        |> pickFn(k)(viaField(i % 9))
        |> show) + Ashes.Text.byteLength(readAgain(k)(i % 7)))

let recursive collect (k: Int) (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        collect(k)(i + 1)(n)(pickFn(k)(viaCapture(i))(i % 13) :: acc)

let later k =
    (let xs = collect(k)(0)(7)([])
    in
        let junk = burn(1000)([])
        in
            showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

let row k =
    Ashes.Text.fromInt(count(k)(0)(0)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(1)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(2)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(10000)(0)) + "/" + later(k)

Ashes.IO.print(usedThunk(Unit) + " " + row(0) + "|" + row(1) + "|" + row(2) + "|" + row(3) + "|" + row(4) + "|" + row(5))
