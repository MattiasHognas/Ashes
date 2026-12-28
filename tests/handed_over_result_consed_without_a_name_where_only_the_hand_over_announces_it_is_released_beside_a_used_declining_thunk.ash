// expect: used! #1000/0n#1000/1t:6,5,4,3,2,1;0n#1000/5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000/361490|#1000/0n#1000/1t:6,5,4,3,2,1;0n#1000/5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000/361490
// same is never called: beside it the lowering does not know own's result to be owned, so only the
// hand-over says so, and the cell is kept in the loop's slot. Consed onto the arena accumulator
// with no name, it was released by the next back edge while the list held it. The list cell takes
// an arena copy and the cell is released at once, for the call alone and through a forwarder, in
// loops of zero, one, two and many iterations, read after a thousand further allocations.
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

let own n = viaCapture(n)

let same r =
    app(given (u) -> r)

let recursive alone (i: Int) (n: Int) acc =
    if i == n
    then acc
    else alone(i + 1)(n)(own(i % 13) :: acc)

let recursive forwarded (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        forwarded(i + 1)(n)(app(given (u) -> own(i % 13 + u)) :: acc)

let pickFn k =
    match k with
        | 0 -> alone
        | _ -> forwarded

let later k n =
    (let xs = pickFn(k)(0)(n)([])
    in
        let junk = burn(1000)([])
        in
            showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

let row k =
    later(k)(0) + "/" + later(k)(1) + "/" + later(k)(2) + "/" + later(k)(6) + "/" + Ashes.Text.fromInt(20000
    |> later(k)
    |> Ashes.Text.byteLength)

Ashes.IO.print(usedThunk(Unit) + " " + row(0) + "|" + row(1))
