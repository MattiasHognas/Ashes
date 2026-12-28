// expect: used! 3t:8,7,6,5,4,3,2,1|5|3t:8,7,6,5,4,3,2,1/3t:8,7,6,5,4,3,2,1|7,6,5,4,3,2,1/7,6,5,4,3,2,1/7,6,5,4,3,2,1|1t:6,5,4,3,2,1,1t:6,5,4,3,2,1,1000|5,5,1000|0,2,16,1085708#1000
// A closure returning a value it captured (`given (v) -> r`) retains it for its caller. Called through
// a forwarder that returns the result as it is, that reference is handed to the asking caller instead
// of being lost; a caller that already took the result owned through the closure header keeps no
// second reference to it. Beside a used declining thunk.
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

let twice f = (app(f), app(f))

let viaCapture n =
    (let r = mk(n)
    in
        let f =
            given (v) -> r
        in app(f))

let direct n =
    (let r = mk(n)
    in
        let f =
            given (v) -> r
        in
            show(f(0)) + "/" + show(f(1)))

let viaTwice n =
    (let r = mk(n)
    in
        let f =
            given (v) -> r
        in
            match twice(f) with
                | (a, b) -> show(a) + "/" + show(b) + "/" + show(r))

let keepClosure n =
    (let r = mk(n)
    in
        given (v) -> r)

let laterCall n =
    (let g = keepClosure(n)
    in
        let filler =
            []
            |> burn(1000)
            |> Ashes.Collection.List.length
        in
            show(app(g)) + "," + show(app(g)) + "," + Ashes.Text.fromInt(filler))

let recursive count (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        count(i + 1)(n)(acc + Ashes.Text.byteLength(i % 7
        |> viaCapture
        |> show))

let x = viaCapture(3)

let y = viaCapture(4)

let burned =
    []
    |> burn(1000)
    |> Ashes.Collection.List.length

let counted = [count(0)(0)(0), count(0)(1)(0), count(0)(2)(0), count(0)(100000)(0)]

Ashes.IO.print(usedThunk(Unit) + " " + show(x) + "|" + show(y) + "|" + direct(3) + "|" + viaTwice(2) + "|" + laterCall(1) + "|" + laterCall(4) + "|" + Ashes.Text.join(",")(Ashes.Collection.List.map(given (k) -> Ashes.Text.fromInt(k))(counted)) + "#" + Ashes.Text.fromInt(burned))
