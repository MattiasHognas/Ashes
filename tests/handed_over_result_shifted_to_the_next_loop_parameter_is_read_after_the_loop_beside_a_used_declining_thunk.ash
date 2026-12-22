// expect: used! a/b/1000;a/b/c/1000|0n/a/1000;0n/a/b/1000|1t:6,5,4,3,2,1/0n/1000;1t:6,5,4,3,2,1/0n/a/1000|7,6,5,4,3,2,1/1t:6,5,4,3,2,1/1000;7,6,5,4,3,2,1/1t:6,5,4,3,2,1/0n/1000|12,11,10,9,8,7,6,5,4,3,2,1/6t:11,10,9,8,7,6,5,4,3,2,1/1000;12,11,10,9,8,7,6,5,4,3,2,1/6t:11,10,9,8,7,6,5,4,3,2,1/5n/1000|1t:6,5,4,3,2,1/0n/1000;1t:6,5,4,3,2,1/0n/17,16,15,14,13,12,11,10,9,8,7,6,5,4,3,2,1/1000
// A loop passes a call's handed-over cell to one parameter and that parameter's earlier value to
// the next. The slot keeping the cell is filled beside the value and never read, so the back edge
// found no parameter holding the earlier cell and released it while the shifted parameter still
// did. Shifted once and twice, and as an arm of a join, in loops of zero, one, two
// and many iterations, read at the exit after a thousand further allocations.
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

let row n = once(Name("a"))(Name("b"))(0)(n) + ";" + twice(Name("a"))(Name("b"))(Name("c"))(0)(n)

Ashes.IO.print(usedThunk(Unit) + " " + row(0) + "|" + row(1) + "|" + row(2) + "|" + row(3) + "|" + row(8) + "|" + row(50000))
