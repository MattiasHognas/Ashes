// expect: used! 3t:8,7,6,5,4,3,2,1|7,6,5,4,3,2,1|3t:8,7,6,5,4,3,2,1|1t:6,5,4,3,2,1|5|3t:8,7,6,5,4,3,2,1|0,2,16,1085708#1000
// A let-bound call result captured by a closure that a forwarder (`app f = f(0)`) calls is kept by
// that arena closure, so the let owner is not released at the let exit. It is released right after
// the function copied its result into a value holding references of its own, in one call, 100,000
// calls in a loop, and through a tuple of two such results. Beside a used declining thunk.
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

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

let recursive count (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        count(i + 1)(n)(acc + Ashes.Text.byteLength(i % 7
        |> viaField
        |> show))

let keep = mk(3)

let x = viaField(3)

let y = viaField(2)

let a = pick(keep)(2)

let b = viaField(1)

let c = viaField(4)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let counted = [count(0)(0)(0), count(0)(1)(0), count(0)(2)(0), count(0)(100000)(0)]

Ashes.IO.print(usedThunk(Unit) + " " + show(x) + "|" + show(y) + "|" + show(a) + "|" + show(b) + "|" + show(c) + "|" + show(keep) + "|" + Ashes.Text.join(",")(Ashes.Collection.List.map(given (k) -> Ashes.Text.fromInt(k))(counted)) + "#" + Ashes.Text.fromInt(burned))
