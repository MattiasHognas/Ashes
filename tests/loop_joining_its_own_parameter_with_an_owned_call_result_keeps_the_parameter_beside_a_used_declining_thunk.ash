// expect: used! //7,6,5,4,3,2,1/0n/7,6,5,4,3,2,1#1000|0n/0n/0n/7,6,5,4,3,2,1/7,6,5,4,3,2,1#1000|5;0n/5;0n/0n/7,6,5,4,3,2,1/5#1000|6t:11,10,9,8,7,6,5,4,3,2,1;k;5;k;7,6,5,4,3,2,1;k;0n/6t:11,10,9,8,7,6,5,4,3,2,1;5n;k;3t:8,7,6,5,4,3,2,1;7,6,5,4,3,2,1;k;0n/6t:11,10,9,8,7,6,5,4,3,2,1/k/k#1000|7199986,4083297
// One arm of the join is a call returning its cell owned, the other the loop's own parameter.
// Both are counted, so the join was taken as owned and the let or the consed cell released the
// parameter's reference on every iteration returning it, freeing a value the loop still held. The
// borrowing arm now takes a reference of its own: joined by an if and by a match, bound by a let
// and written in place, read without being kept, with the parameter replaced by the join, and
// returned at the exit, in loops of zero, one, two and many iterations; the accumulators and the
// parameter's owner are read after a thousand further allocations.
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

let recursive letJoin r (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        let x =
            if i % 2 == 0
            then own(i % 13)
            else r
        in letJoin(r)(i + 1)(n)(x :: acc)

let recursive inPlace r (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        inPlace(r)(i + 1)(n)((match i % 3 with
            | 0 -> own(i % 13)
            | 1 -> r
            | _ -> viaField(i % 13)) :: acc)

let recursive readOnly r (i: Int) (n: Int) (acc: Int) =
    if i == n
    then
        acc + Ashes.Text.byteLength(show(r))
    else
        let x =
            if i % 2 == 0
            then own(i % 13)
            else r
        in readOnly(r)(i + 1)(n)(acc + Ashes.Text.byteLength(show(x) + show(x)))

let recursive replaced r (i: Int) (n: Int) =
    if i == n
    then r
    else
        replaced(if i % 3 == 0
        then own(i % 13)
        else r)(i + 1)(n)

let recursive atExit r (i: Int) (n: Int) =
    if i >= n
    then
        if n % 2 == 0
        then own(n % 13)
        else r
    else atExit(r)(i + 1)(n)

let round r n =
    (let xs = letJoin(r)(0)(n)([])
    in
        let ys = inPlace(r)(0)(n)([])
        in
            let last = replaced(r)(0)(n)
            in
                let out = atExit(r)(0)(n)
                in
                    let junk = burn(1000)([])
                    in
                        showAll(xs) + "/" + showAll(ys) + "/" + show(last) + "/" + show(out) + "/" + show(r) + "#" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

let size r n =
    Ashes.Text.fromInt(Ashes.Text.byteLength(round(r)(n)) + readOnly(r)(0)(n)(0))

Ashes.IO.print(usedThunk(Unit) + " " + round(viaField(2))(0) + "|" + round(viaField(2))(1) + "|" + round(viaField(4))(2) + "|" + round(Name("k"))(7) + "|" + size(viaCapture(3))(100000) + "," + size(Name("k"))(100001))
