// expect: used! a/b/1000;a/b/c/1000;a/b/1000;a/b/c/1000|0n/a/1000;0n/a/b/1000;0n/a/1000;0n/a/b/1000|1t:6,5,4,3,2,1/0n/1000;1t:6,5,4,3,2,1/0n/a/1000;1t:6,5,4,3,2,1/0n/1000;1t:6,5,4,3,2,1/0n/a/1000|7,6,5,4,3,2,1/1t:6,5,4,3,2,1/1000;7,6,5,4,3,2,1/1t:6,5,4,3,2,1/0n/1000;7,6,5,4,3,2,1/1t:6,5,4,3,2,1/1000;7,6,5,4,3,2,1/1t:6,5,4,3,2,1/0n/1000|12,11,10,9,8,7,6,5,4,3,2,1/6t:11,10,9,8,7,6,5,4,3,2,1/1000;12,11,10,9,8,7,6,5,4,3,2,1/6t:11,10,9,8,7,6,5,4,3,2,1/5n/1000;12,11,10,9,8,7,6,5,4,3,2,1/6t:11,10,9,8,7,6,5,4,3,2,1/1000;12,11,10,9,8,7,6,5,4,3,2,1/6t:11,10,9,8,7,6,5,4,3,2,1/5n/1000|3t:8,7,6,5,4,3,2,1/7,6,5,4,3,2,1/1000;3t:8,7,6,5,4,3,2,1/7,6,5,4,3,2,1/1t:6,5,4,3,2,1/1000;3t:8,7,6,5,4,3,2,1/7,6,5,4,3,2,1/1000;3t:8,7,6,5,4,3,2,1/7,6,5,4,3,2,1/1t:6,5,4,3,2,1/1000#1000
// A loop builds its next state from a call's handed-over cell and a name matched out of its own
// parameter: the tuple it passes on holds the earlier iteration's cell under that name. The back
// edge looked for the parameter's own name in the successors, found none, and released the cell
// the new tuple still held; the third iteration read a freed value. The program also defines a
// closure returning its capture, which is what leaves the call's result handed over instead of
// statically owned. A tuple matched in the body, a tuple bound by a let first, and the same value
// shifted through plain parameters once and twice, in loops of zero, one, two, three and many
// iterations; the rows are kept in a list and read after a thousand further allocations.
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

let same r =
    app(given (u) -> r)

let own n = viaCapture(n)

let recursive once a b (i: Int) (n: Int) =
    if i == n
    then
        show(a) + "/" + show(b) + "/" + Ashes.Text.fromInt([]
        |> burn(1000)
        |> Ashes.Collection.List.length)
    else
        once(own(i % 13))(a)(i + 1)(n)

let recursive twice a b c (i: Int) (n: Int) =
    if i == n
    then
        show(a) + "/" + show(b) + "/" + show(c) + "/" + Ashes.Text.fromInt([]
        |> burn(1000)
        |> Ashes.Collection.List.length)
    else
        twice(if i % 2 == 0
        then own(i % 13)
        else viaField(i % 13))(a)(b)(i + 1)(n)

let recursive paired p (i: Int) (n: Int) =
    match p with
        | (a, b) ->
            if i == n
            then
                show(a) + "/" + show(b) + "/" + Ashes.Text.fromInt([]
                |> burn(1000)
                |> Ashes.Collection.List.length)
            else paired((own(i % 13), a))(i + 1)(n)

let recursive named p (i: Int) (n: Int) =
    match p with
        | (a, b, c) ->
            if i == n
            then
                show(a) + "/" + show(b) + "/" + show(c) + "/" + Ashes.Text.fromInt([]
                |> burn(1000)
                |> Ashes.Collection.List.length)
            else
                let q = (own(i % 13), a, b)
                in named(q)(i + 1)(n)

let row n = once(Name("a"))(Name("b"))(0)(n) + ";" + twice(Name("a"))(Name("b"))(Name("c"))(0)(n) + ";" + paired((Name("a"), Name("b")))(0)(n) + ";" + named((Name("a"), Name("b"), Name("c")))(0)(n)

let rows = [row(0), row(1), row(2), row(3), row(8), row(100000)]

let junk = burn(1000)([])

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.join("|")(rows) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
