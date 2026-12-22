// expect: used! 5|r|7,6,5,4,3,2,1|0,2,3,238454|0,4,8,105769|0,1,15,265375|0,2,3,238454|c;6t:11,10,9,8,7,6,5,4,3,2,1;c;5;c;7,6,5,4,3,2,1;c;0n#1000|12,11,10,9,8,7,6,5,4,3,2,1;c;5n;5;c;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;c#1000|c;6t:11,10,9,8,7,6,5,4,3,2,1;c;5;c;7,6,5,4,3,2,1;c;0n#1000
// two returns viaField's result on one branch and its own parameter on the other, and is reached
// through a function picked by a match, so the caller cannot name the callee. show reads the
// result, whose caller owns it on every path: a result the closure does not announce as counted
// was copied, and the slot for a handed-over result then kept that copy, released twice, while
// the cell handed over was released by nobody. The handed-over cell is the owned result itself:
// read once, in loops of zero, one, two and many iterations, consed onto a loop's accumulator read
// after a thousand further allocations.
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

let two r n =
    if n % 2 == 0
    then viaField(n)
    else r

let lit r n = Name("lit" + Ashes.Text.fromInt(n))

let captured r n =
    if n % 3 == 0
    then r
    else viaCapture(n)

let pickFn k =
    match k with
        | 0 -> two
        | 1 -> lit
        | 2 -> captured
        | _ ->
            given (r) ->
                given (m) -> two(r)(m)

let recursive count (k: Int) (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        count(k)(i + 1)(n)(acc + Ashes.Text.byteLength(i % 13
        |> pickFn(k)(Name("k"))
        |> show))

let recursive collect k i n acc =
    if i == n
    then acc
    else collect(k)(i + 1)(n)(pickFn(k)(Name("c"))(i % 13) :: acc)

let counts k =
    Ashes.Text.fromInt(count(k)(0)(0)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(1)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(2)(0)) + "," + Ashes.Text.fromInt(count(k)(0)(25000)(0))

let later k =
    (let xs = collect(k)(0)(8)([])
    in
        let junk = burn(1000)([])
        in
            showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

Ashes.IO.print(usedThunk(Unit) + " " + show(pickFn(0)(Name("r"))(4)) + "|" + show(pickFn(0)(Name("r"))(5)) + "|" + show(pickFn(3)(Name("r"))(2)) + "|" + counts(0) + "|" + counts(1) + "|" + counts(2) + "|" + counts(3) + "|" + later(0) + "|" + later(2) + "|" + later(3))
