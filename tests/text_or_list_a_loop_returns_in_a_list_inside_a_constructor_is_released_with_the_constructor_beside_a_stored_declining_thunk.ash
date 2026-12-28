// expect: w,a,lendt,ee,q!q,m wy,bz,t1t1,rere,qd!qd,1m wyyy,bzz,t123t123,rrrerrre,q!q,123m wyy,azzzbzzzazzz,lendt,rrerre,q!q,1m 1962 used!
// A loop returns a constructor, a record or a nested constructor over a list literal naming its text
// parameter, its list parameter, a name it matched or a let of its last iteration, also twice in one
// literal or beside the text itself. Read after further allocations.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

// The thunk's closures are kept in a list that is read later: its label is held by data, so it
// declines every function type it may be.
let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(i :: acc)

let recursive texts (i: Int) acc =
    if i <= 0
    then acc
    else texts(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive total (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive joinAll (acc: Str) (xs: List(Str)) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let same x = x

let noise (k: Int) =
    []
    |> texts(k)
    |> joinAll("")
    |> Ashes.Text.length

let settle (k: Int) (s: Str) =
    if noise(k) < 0
    then "never"
    else s

let mk (n: Int) =
    (let xs = texts(n)([])
    in
        given (k: Int) -> joinAll("")(xs) + Ashes.Text.fromInt(k))

let addTo (xs: List(Str)) (k: Int) = joinAll("")(xs) + Ashes.Text.fromInt(k)

type Entry =
    | label: Str
    | words: List(Str)

type Tree =
    | Leaf(List(Str))
    | Both(Str, List(Str), List(List(Str)))

let recursive wrapped (a: Str) (i: Int) =
    if i <= 0
    then Some([a])
    else wrapped(a + "y")(i - 1)

let recursive result (a: Str) (b: Str) (i: Int) =
    if i <= 0
    then
        if Ashes.Text.length(a) > 3
        then Ok([a, b, a])
        else Error(a)
    else result(b + "z")(a)(i - 1)

let recursive leaf (a: Str) (xs: List(Str)) =
    match xs with
        | [] -> Leaf(["end", a])
        | x :: [] -> Both(a)([x, a])([xs])
        | x :: rest -> leaf(a + x)(rest)

let recursive record (a: Str) (i: Int) =
    if i <= 0
    then Entry(label = a, words = [a])
    else record("r" + a)(i - 1)

let recursive deep (a: Str) (i: Int) =
    if i <= 0
    then
        let last = a + "!"
        in Some(Some([last, a]))
    else deep(a + "d")(i - 1)

let recursive lists (xs: List(Str)) (i: Int) =
    if i <= 0
    then Some([xs, xs])
    else lists(Ashes.Text.fromInt(i) :: xs)(i - 1)

let shown (t: Tree) =
    match t with
        | Leaf(xs) -> joinAll("l")(xs)
        | Both(a, xs, ys) ->
            match ys with
                | [] -> a
                | y :: _ -> a + joinAll("")(xs) + joinAll("")(y)

let opened (m: Maybe(List(Str))) =
    match m with
        | None -> "none"
        | Some(xs) -> joinAll("")(xs)

let run (n: Int) =
    (let e = record("e")(n % 4)
    in
        let r =
            match result("a")("b")(n % 7) with
                | Ok(xs) -> joinAll("")(xs)
                | Error(s) -> s
        in
            let d =
                match deep("q")(n % 3) with
                    | None -> "none"
                    | Some(m) -> opened(m)
            in
                match lists(["m"])(n % 5) with
                    | None -> "none"
                    | Some(xss) ->
                        match xss with
                            | [] -> "none"
                            | xs :: _ ->
                                settle(200)(n % 4
                                |> wrapped("w")
                                |> opened) + "," + r + "," + shown([]
                                |> texts(n % 6)
                                |> leaf("t")) + "," + e.label + joinAll("")(e.words) + "," + d + "," + joinAll("")(xs))

let recursive repeat (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        repeat(i - 1)(acc + Ashes.Text.length(run(i)))

Ashes.IO.print(run(0) + " " + run(1) + " " + run(3) + " " + run(6) + " " + Ashes.Text.fromInt(repeat(60)(0)) + " " + usedThunk(0))
