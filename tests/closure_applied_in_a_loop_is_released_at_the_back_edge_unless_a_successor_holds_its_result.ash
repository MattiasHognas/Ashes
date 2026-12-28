// expect: 3072057 3072027 102401 102401 102431 204802 102431 102401
// A counted closure applied where it is made answers a pair pointing at a text its environment
// owns. In a loop the closure is released at the back edge when no successor can hold a part of
// that pair (a list of numbers computed from it, a state normalized onto the counted heap), and
// kept until the loop returns when one does (the text handed on as it is beside a state that names
// it). Released too early, the text a later iteration or the exit reads is freed: it is 100 KB so
// that a plain run fails. Covered: a number list, a text list, the text itself, the text on one
// branch and the old state on the other, a pair, a record, a text kept beside a list naming it, and
// a closure over the text.
type Seen =
    | count: Int
    | last: Str

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive grow (n: Int) (s: Str) =
    if n == 0
    then s
    else grow(n - 1)(s + s)

let base = grow(10)("0123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789")

let recursive deep (n: Int) =
    if n == 0
    then
        given (x: Int) -> (x, "")
    else
        let prev = deep(n - 1)
        in
            let text = base + num(n)
            in
                given (x: Int) ->
                    match prev(x) with
                        | (b, _) -> (b, text)

let recursive total (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | h :: rest -> total(rest)(acc + Ashes.Text.byteLength(h))

let recursive numbers (i: Int) (n: Int) (st: List(Int)) (acc: Int) =
    if i == n
    then
        match st with
            | h :: _ -> acc + h
            | [] -> acc
    else
        match deep(2)(i) with
            | (a, t) -> numbers(i + 1)(n)([a + Ashes.Text.byteLength(t)])(acc + a + Ashes.Text.byteLength(t))

let recursive texts (i: Int) (n: Int) (st: List(Str)) =
    if i == n
    then total(st)(0)
    else
        match deep(2)(i) with
            | (a, t) -> texts(i + 1)(n)(t :: st)

let recursive itself (i: Int) (n: Int) (st: Str) =
    if i == n
    then Ashes.Text.byteLength(st)
    else
        match deep(2)(i) with
            | (a, t) -> itself(i + 1)(n)(t)

let recursive oneBranch (i: Int) (n: Int) (st: Str) =
    if i == n
    then Ashes.Text.byteLength(st)
    else
        match deep(2)(i) with
            | (a, t) ->
                if a % 3 == 0
                then oneBranch(i + 1)(n)(t)
                else oneBranch(i + 1)(n)(st)

let recursive pair (i: Int) (n: Int) (st: (Int, Str)) =
    if i == n
    then
        match st with
            | (k, s) -> k + Ashes.Text.byteLength(s) + 1
    else
        i
        |> deep(2)
        |> pair(i + 1)(n)

let recursive record (i: Int) (n: Int) (st: Seen) =
    if i == n
    then st.count + Ashes.Text.byteLength(st.last) + 1
    else
        match deep(2)(i) with
            | (a, t) -> record(i + 1)(n)(Seen(count = a, last = t))

let recursive beside (i: Int) (n: Int) (st: List(Str)) (keep: Str) =
    if i == n
    then
        keep
        |> Ashes.Text.byteLength
        |> total(st)
    else
        match deep(2)(i) with
            | (a, t) ->
                if a % 7 == 0
                then beside(i + 1)(n)(st)(t)
                else beside(i + 1)(n)([keep])(keep)

let recursive closed (i: Int) (n: Int) (st: Int -> Int) =
    if i == n
    then st(1)
    else
        match deep(2)(i) with
            | (a, t) ->
                closed(i + 1)(n)(given (u: Int) -> u + a + Ashes.Text.byteLength(t))

Ashes.IO.print(num(numbers(0)(30)([])(0) - 102403 - 435) + " " + num(texts(0)(30)([]) - 3) + " " + num(itself(0)(30)("")) + " " + num(oneBranch(0)(30)("")) + " " + num(pair(0)(30)((0, ""))) + " " + num(beside(0)(30)([])("")) + " " + num(record(0)(30)(Seen(count = 0, last = ""))) + " " + num(closed(0)(30)(given (u: Int) -> u) - 30))
