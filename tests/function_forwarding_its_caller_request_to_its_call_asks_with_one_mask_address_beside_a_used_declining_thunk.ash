// expect: used! 7,6,5,4,3,2,1/0n/7,6,5,4,3,2,1#1000|0n/1t:6,5,4,3,2,1/7,6,5,4,3,2,1#1000|1t:6,5,4,3,2,1/7,6,5,4,3,2,1/3t:8,7,6,5,4,3,2,1#1000|6t:11,10,9,8,7,6,5,4,3,2,1/12,11,10,9,8,7,6,5,4,3,2,1/k#1000|8t:13,12,11,10,9,8,7,6,5,4,3,2,1/12,11,10,9,8,7,6,5,4,3,2,1/3t:8,7,6,5,4,3,2,1#1000|2571352,3t:8,7,6,5,4,3,2,1
// own returns viaCapture's result as it is, so it passes its caller's request on to that call. Its
// own request for the same call stayed in the call's word, which then held two mask addresses
// joined into one no cell has, and the callee wrote its answer there, over whatever lay at that
// address: a string of the value the loop carried. The function's own request is withdrawn before
// the caller's is passed on, by a named function and by a closure returning a call the function
// knows to be owned. The value is carried through a loop, bound by a let, and returned at the
// exit, in loops of zero, one, two and many iterations, and read after a thousand further
// allocations.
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

let shifted n =
    app(given (u) -> own(n + u))

let recursive carried r (i: Int) (n: Int) =
    if i == n
    then r
    else
        carried(if i % 3 == 0
        then own(i % 13)
        else shifted(i % 11))(i + 1)(n)

let recursive measured (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        let x =
            if i % 2 == 0
            then own(i % 13)
            else shifted(i % 11)
        in
            measured(i + 1)(n)(acc + Ashes.Text.byteLength(show(x) + show(app(given (u) -> own(i % 7 + u)))))

let recursive atExit (i: Int) (n: Int) =
    if i >= n
    then
        if n % 2 == 0
        then own(n % 13)
        else shifted(n % 11)
    else atExit(i + 1)(n)

let round r n =
    (let last = carried(r)(0)(n)
    in
        let out = atExit(0)(n)
        in
            let junk = burn(1000)([])
            in
                show(last) + "/" + show(out) + "/" + show(r) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

Ashes.IO.print(usedThunk(Unit) + " " + round(viaField(2))(0) + "|" + round(viaField(2))(1) + "|" + round(viaField(3))(2) + "|" + round(Name("k"))(7) + "|" + round(viaCapture(3))(20) + "|" + Ashes.Text.fromInt(measured(0)(100000)(0)) + "," + show(carried(Name("k"))(0)(100000)))
