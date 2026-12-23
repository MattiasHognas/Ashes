// expect: written 0=0 1=5 2=10 1000=8000 100000=1000000 matched 0=0 1=6 2=12 1000=10893 chosen 0=0 1=3 2=6 1000=7975 nested 0=0 1=6 2=12 1000=10878 100000=1488870 kept 3=0 4=6 5=12 1006=12000 chosen 3=0 4=6 5=12 1006=11985
// A loop consing a constructor that holds the loop's own text parameter: the counted cell stores a
// copy of the constructor with a reference of its own, and the reference the constructor took of the
// parameter stayed, a text per round. Written as the head, built by a one-arm match, by a branch, and
// by a branch inside a match; with the parameter replaced every round and handed on unchanged.
type Held =
    | Held(Int -> Int, Str)

let grow (s: Str) =
    given (x: Int) -> x + Ashes.Text.byteLength(s)

let make (n: Int) = (grow(Ashes.Text.fromInt(n) + "q"), Ashes.Text.fromInt(n) + "ab")

let use h =
    match h with
        | Held(f, s) -> f(1) + Ashes.Text.byteLength(s)

let recursive total (xs: List(Held)) (acc: Int) =
    match xs with
        | [] -> acc
        | h :: rest -> total(rest)(acc + use(h))

let recursive noise (n: Int) (acc: List(Str)) =
    if n <= 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "n" :: acc)

let recursive written (i: Int) (s: Str) (acc: List(Held)) =
    if i <= 0
    then acc
    else
        written(i - 1)(s + "")(Held(grow("q"))(s) :: acc)

let recursive matched (i: Int) (s: Str) (acc: List(Held)) =
    if i <= 0
    then acc
    else
        matched(i - 1)(s + "")((match make(i) with
            | (f, _t) -> Held(f)(s)) :: acc)

let recursive chosen (i: Int) (s: Str) (acc: List(Held)) =
    if i <= 0
    then acc
    else
        chosen(i - 1)(s + "")((if i > 5
        then
            Held(grow("q"))(s)
        else
            Held(grow("q"))("z")) :: acc)

let recursive nested (i: Int) (s: Str) (acc: List(Held)) =
    if i <= 0
    then acc
    else
        nested(i - 1)(s + "")((match make(i) with
            | (f, t) ->
                if i > 5
                then Held(f)(s)
                else Held(f)(t)) :: acc)

let recursive kept (i: Int) (f: Int -> Int) (s: Str) (acc: List(Held)) =
    if i <= 0
    then acc
    else kept(i - 1)(f)(s)(Held(f)(s) :: acc)

let recursive keptChosen (i: Int) (f: Int -> Int) (s: Str) (acc: List(Held)) =
    if i <= 0
    then acc
    else
        keptChosen(i - 1)(f)(s)((if i > 5
        then Held(f)(s)
        else Held(f)("abc")) :: acc)

let seed (n: Int) = Ashes.Text.fromInt(n) + "xy"

let shown (n: Int) (held: List(Held)) =
    (let k = noise(1000)([])
    in Ashes.Text.fromInt(n) + "=" + Ashes.Text.fromInt(total(held)(0) + k - 1000))

let w (n: Int) =
    []
    |> written(n)(seed(n))
    |> shown(n)

let m (n: Int) =
    []
    |> matched(n)(seed(n))
    |> shown(n)

let c (n: Int) =
    []
    |> chosen(n)(seed(n))
    |> shown(n)

let d (n: Int) =
    []
    |> nested(n)(seed(n))
    |> shown(n)

let k (n: Int) =
    match make(n + 3) with
        | (f, s) ->
            []
            |> kept(n)(f)(s)
            |> shown(n + f(1))

let j (n: Int) =
    match make(n + 3) with
        | (f, s) ->
            []
            |> keptChosen(n)(f)(s)
            |> shown(n + f(1))

Ashes.IO.print("written " + w(0) + " " + w(1) + " " + w(2) + " " + w(1000) + " " + w(100000) + " matched " + m(0) + " " + m(1) + " " + m(2) + " " + m(1000) + " chosen " + c(0) + " " + c(1) + " " + c(2) + " " + c(1000) + " nested " + d(0) + " " + d(1) + " " + d(2) + " " + d(1000) + " " + d(100000) + " kept " + k(0) + " " + k(1) + " " + k(2) + " " + k(1000) + " chosen " + j(0) + " " + j(1) + " " + j(2) + " " + j(1000))
