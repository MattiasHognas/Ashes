// expect: used! 0/0,2/6,16/49,108575/307718|#1000|0n#1000|12,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000
// keepClosure returns a closure over a value of a type with a function field, and the closure is
// passed straight on to app, whose result holds references of its own. The closure, its environment
// and the captured value were released by nobody, once per call. In loops of zero, one, two and many
// iterations, through callees that call the closure twice or on one arm only, and with the results
// consed onto a list read after a thousand further allocations. Beside a used declining thunk.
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

let keepClosure n =
    (let r = mk(n)
    in
        given (v) -> r)

let recursive loop i n acc =
    if i == n
    then acc
    else
        loop(i + 1)(n)(acc + Ashes.Text.byteLength(i % 7
        |> keepClosure
        |> app
        |> show))

let wrap f =
    Two(0
    |> f
    |> show)([1
    |> f
    |> show])

let pick f =
    if Ashes.Text.byteLength(0
    |> f
    |> show) > 12
    then f(1)
    else Name("p")

let recursive two i n acc =
    if i == n
    then acc
    else
        two(i + 1)(n)(acc + Ashes.Text.byteLength(show(i % 7
        |> keepClosure
        |> pick) + show(i % 5
        |> keepClosure
        |> wrap)))

let recursive hold i n acc =
    if i == n
    then acc
    else
        hold(i + 1)(n)(app(keepClosure(i)) :: acc)

let held k =
    (let xs = hold(0)(k)([])
    in
        let filler =
            []
            |> burn(1000)
            |> Ashes.Collection.List.length
        in
            Ashes.Text.join(";")(Ashes.Collection.List.map(show)(xs)) + "#" + Ashes.Text.fromInt(filler))

let counts i =
    Ashes.Text.fromInt(loop(0)(i)(0)) + "/" + Ashes.Text.fromInt(two(0)(i)(0))

Ashes.IO.print(usedThunk(0) + " " + counts(0) + "," + counts(1) + "," + counts(2) + "," + counts(10000) + "|" + held(0) + "|" + held(1) + "|" + held(8))
