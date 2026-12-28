// expect: used! 0,4,12,501478/10;lit7;6t:11,10,9,8,7,6,5,4,3,2,1;c;5n;3t:8,7,6,5,4,3,2,1;3t:8,7,6,5,4,3,2,1;lit1;0n#1000|0,6,12,409138/10;lit7;6t:11,10,9,8,7,6,5,4,3,2,1;c;5n;a,b;a,b;a,b;a,b#1000|0,4,32,682972/8t:13,12,11,10,9,8,7,6,5,4,3,2,1;12,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000|0,4,6,646034/8t:13,12,11,10,9,8,7,6,5,4,3,2,1;12,11,10,9,8,7,6,5,4,3,2,1c;6t:11,10,9,8,7,6,5,4,3,2,1;c;5;3t:8,7,6,5,4,3,2,1c;7,6,5,4,3,2,1;c;0n#1000|0,4,30,1101400/8t:13,12,11,10,9,8,7,6,5,4,3,2,110c;8t:13,12,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5n6t:11,10,9,8,7,6,5,4,3,2,1c;5n;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,13t:8,7,6,5,4,3,2,1c;7,6,5,4,3,2,1;0n#1000
// The result type has a function field, so a caller asks for the result whole. An arm calling a
// function that returns its cell owned on every path (twoCalls, viaCapture), or returning a let
// bound to such a result, joined with an arm that returns a parameter or a cell of its own is no
// owned result, so no caller adopted the cell and it was never released. The arm's reference is
// kept until the return and handed over with the result: nested joins, a function forwarding to
// such a join, a let returned on one arm and read on another, two lets, and the same functions
// picked by a match, in loops of zero, one, two and many iterations, and consed onto a loop's
// accumulator read after a thousand further allocations.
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

let twoCalls n =
    if n % 2 == 0
    then viaField(n)
    else viaCapture(n)

let threeArms r n =
    match n % 3 with
        | 0 -> viaField(n)
        | 1 -> Name("lit" + Ashes.Text.fromInt(n))
        | _ -> r

let nested r n =
    if n % 2 == 0
    then
        match n % 3 with
            | 0 -> viaCapture(n)
            | _ -> twoCalls(n + 1)
    else
        if n % 5 == 0
        then r
        else threeArms(r)(n)

let outer r n =
    if n > 3
    then nested(r)(n)
    else Jobs("a" :: "b" :: [])

let usedTwice r n =
    (let v = viaField(n)
    in
        if n % 2 == 0
        then v
        else
            v
            |> show
            |> Name)

let letArm r n =
    (let v = viaCapture(n)
    in
        match n % 4 with
            | 0 -> v
            | 1 -> r
            | 2 -> twoCalls(n)
            | _ -> Name(show(v) + show(r)))

let letBoth r n =
    (let v = viaField(n)
    in
        let w = viaCapture(n + 1)
        in
            if n % 3 == 0
            then v
            else
                if n % 3 == 1
                then w
                else Name(show(v) + show(w) + show(r)))

let pickFn k =
    match k with
        | 0 -> nested
        | 1 -> outer
        | 2 -> usedTwice
        | 3 -> letArm
        | _ -> letBoth

let direct k r n =
    match k with
        | 0 ->
            n
            |> nested(r)
            |> show
        | 1 ->
            n
            |> outer(r)
            |> show
        | 2 ->
            n
            |> usedTwice(r)
            |> show
        | 3 ->
            n
            |> letArm(r)
            |> show
        | _ ->
            n
            |> letBoth(r)
            |> show

let recursive count (k: Int) (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        count(k)(i + 1)(n)(acc + Ashes.Text.byteLength(direct(k)(Name("d"))(i % 13)) + Ashes.Text.byteLength(i % 13
        |> pickFn(k)(Name("p"))
        |> show))

let recursive collect (k: Int) (i: Int) (n: Int) acc =
    if i == n
    then acc
    else collect(k)(i + 1)(n)(pickFn(k)(Name("c"))(i % 13) :: acc)

let later k =
    (let xs = collect(k)(0)(9)([])
    in
        let junk = burn(1000)([])
        in
            showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

let row k =
    Ashes.Text.fromInt(count(k)(0)(0)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(1)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(2)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(20000)(0)) + "/" + later(k)

Ashes.IO.print(usedThunk(Unit) + " " + row(0) + "|" + row(1) + "|" + row(2) + "|" + row(3) + "|" + row(4))
