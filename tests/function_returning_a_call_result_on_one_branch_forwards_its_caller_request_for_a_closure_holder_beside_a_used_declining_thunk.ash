// expect: used! odd1|5|3t:8,7,6,5,4,3,2,1|lit4|r|7,6,5,4,3,2,1|a,b|6t:11,10,9,8,7,6,5,4,3,2,1|odd5|small|0,11,27,2743738|8t:13,12,11,10,9,8,7,6,5,4,3,2,1;odd7;odd5;5;7,6,5,4,3,2,1;odd1#1000
// oneBranch returns viaField's result as it is on one branch and a cell of its own on the other.
// The result type has a function field, so a caller asks for the result whole and keeps the cell
// the callee hands over; a function whose result was a call's only on some path forwarded
// nothing, the callee went unasked and left the cell it owned unreleased. Each call reaching the
// result only through the join now gets the caller's request, and the path that runs no call
// leaves the mask clear: one call arm beside a literal, a match with a call, a literal and a
// parameter, through a second such function, in loops of zero, one, two and many iterations, and
// consed onto a loop's accumulator read after a thousand further allocations. Beside a used
// declining thunk.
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

let oneBranch n =
    if n % 2 == 0
    then viaField(n)
    else Name("odd" + Ashes.Text.fromInt(n))

let threeArms r n =
    match n % 3 with
        | 0 -> viaField(n)
        | 1 -> Name("lit" + Ashes.Text.fromInt(n))
        | _ -> r

let captured n =
    if n % 2 == 0
    then viaCapture(n)
    else Jobs("a" :: "b" :: [])

let through n =
    if n > 3
    then oneBranch(n)
    else Name("small")

let recursive count (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        count(i + 1)(n)(acc + Ashes.Text.byteLength(i % 7
        |> oneBranch
        |> show) + Ashes.Text.byteLength(i % 9
        |> threeArms(Name("q"))
        |> show) + Ashes.Text.byteLength(i % 5
        |> captured
        |> show) + Ashes.Text.byteLength(i % 11
        |> through
        |> show))

let recursive collect i n acc =
    if i == n
    then acc
    else
        let x = oneBranch(i % 13)
        in
            if i % 3 == 0
            then collect(i + 1)(n)(acc)
            else collect(i + 1)(n)(x :: acc)

let kept = collect(0)(9)([])

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(Unit) + " " + show(oneBranch(1)) + "|" + show(oneBranch(4)) + "|" + show(threeArms(Name("r"))(3)) + "|" + show(threeArms(Name("r"))(4)) + "|" + show(threeArms(Name("r"))(5)) + "|" + show(captured(2)) + "|" + show(captured(3)) + "|" + show(through(6)) + "|" + show(through(5)) + "|" + show(through(1)) + "|" + Ashes.Text.fromInt(count(0)(0)(0)) + "," + Ashes.Text.fromInt(count(0)(1)(0)) + "," + Ashes.Text.fromInt(count(0)(2)(0)) + "," + Ashes.Text.fromInt(count(0)(100000)(0)) + "|" + showAll(kept) + "#" + Ashes.Text.fromInt(burned))
