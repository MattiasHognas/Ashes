// expect: used! 0,4,19,280996/8t:13,12,11,10,9,8,7,6,5,4,3,2,1;12,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000|0,4,32,489183/8t:13,12,11,10,9,8,7,6,5,4,3,2,1;12,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000|0,4,19,378895/8t:13,12,11,10,9,8,7,6,5,4,3,2,18t:13,12,11,10,9,8,7,6,5,4,3,2,1;12,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5n5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,17,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000|0,4,32,454005/8t:13,12,11,10,9,8,7,6,5,4,3,2,1;12,11,10,9,8,7,6,5,4,3,2,1;6t:11,10,9,8,7,6,5,4,3,2,1;5n;5;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;1t:6,5,4,3,2,1;0n#1000
// The callee is picked by a match, so its caller cannot name it and makes its result an owned cell
// on every path, the callee's own or a copy. Returned on one arm beside an arm returning a
// parameter, that cell was no owned result to any caller and was never released. The arm's
// reference is kept until the return and handed over with the result: beside a parameter, beside
// a call returning its cell owned, bound by a let returned on one arm and read on another, nested,
// and picked again by a match, with callees returning their own argument on some path, in loops of
// zero, one, two and many iterations, and consed onto a loop's accumulator read after a thousand
// further allocations.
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

let keepArg r n = r

let pickInner k =
    match k with
        | 0 -> two
        | 1 -> lit
        | _ -> keepArg

let besideParam k r n =
    if n % 3 == 0
    then pickInner(k)(r)(n)
    else r

let besideOwned k r n =
    if n % 3 == 0
    then pickInner(k)(r)(n)
    else viaCapture(n)

let letArm k r n =
    (let v = pickInner(k)(r)(n)
    in
        match n % 3 with
            | 0 -> v
            | 1 -> r
            | _ -> Name(show(v) + show(r)))

let nested k r n =
    if n % 2 == 0
    then
        if n % 4 == 0
        then besideParam(k)(r)(n)
        else
            pickInner(k)(viaField(n))(n)
    else
        if n % 5 == 0
        then r
        else besideOwned(k)(r)(n)

let pickOuter j =
    match j with
        | 0 -> besideParam
        | 1 -> besideOwned
        | 2 -> letArm
        | _ -> nested

let direct j k r n =
    match j with
        | 0 ->
            n
            |> besideParam(k)(r)
            |> show
        | 1 ->
            n
            |> besideOwned(k)(r)
            |> show
        | 2 ->
            n
            |> letArm(k)(r)
            |> show
        | _ ->
            n
            |> nested(k)(r)
            |> show

let recursive count (j: Int) (i: Int) (n: Int) (acc: Int) =
    if i == n
    then acc
    else
        count(j)(i + 1)(n)(acc + Ashes.Text.byteLength(direct(j)(i % 3)(Name("d"))(i % 13)) + Ashes.Text.byteLength(i % 11
        |> pickOuter(j)(i % 3)(viaField(i % 4))
        |> show))

let recursive collect (j: Int) (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        collect(j)(i + 1)(n)(pickOuter(j)(i % 3)(viaCapture(i))(i % 13) :: acc)

let later j =
    (let xs = collect(j)(0)(9)([])
    in
        let junk = burn(1000)([])
        in
            showAll(xs) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

let row j =
    Ashes.Text.fromInt(count(j)(0)(0)(0)) + "," + Ashes.Text.fromInt(count(j)(0)(1)(0)) + "," + Ashes.Text.fromInt(count(j)(0)(2)(0)) + "," + Ashes.Text.fromInt(count(j)(0)(20000)(0)) + "/" + later(j)

Ashes.IO.print(usedThunk(Unit) + " " + row(0) + "|" + row(1) + "|" + row(2) + "|" + row(3))
