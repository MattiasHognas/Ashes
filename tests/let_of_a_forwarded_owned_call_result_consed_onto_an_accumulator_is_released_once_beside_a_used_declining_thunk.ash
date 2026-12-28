// expect: used! |0n|1t:6,5,4,3,2,1;0n#1000|8t:13,12,11,10,9,8,7,6,5,4,3,2,1;12,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000|1807670,3415342
// own returns viaCapture's result as it is, so its caller knows the result is owned and lets x
// release it, and own forwards the caller's request, so viaCapture also hands the same reference
// over in the caller's mask. The caller kept it in a slot as well and released it twice, freeing
// the list inside a cell the accumulator still held. Collected in loops of zero, one, two and many
// iterations, read at once and after a thousand further allocations, and read beside the let.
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

let recursive collect (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        let x = own(i % 13)
        in collect(i + 1)(n)(x :: acc)

let recursive readBeside (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        let x = own(i % 13)
        in readBeside(i + 1)(n)(acc + Ashes.Text.byteLength(show(x) + show(x)))

let later n =
    (let xs = collect(0)(n)([])
    in
        let junk = burn(1000)([])
        in
            showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

Ashes.IO.print(usedThunk(Unit) + " " + showAll(collect(0)(0)([])) + "|" + showAll(collect(0)(1)([])) + "|" + later(2) + "|" + later(9) + "|" + Ashes.Text.fromInt([]
|> collect(0)(100000)
|> showAll
|> Ashes.Text.byteLength) + "," + Ashes.Text.fromInt(readBeside(0)(100000)(0)))
