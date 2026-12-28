// expect: 1l;2l;e;1l;2l;e;1l;1l;2l;e;1l;2l;e;1l;1l1;2l2;e3;1l4;2l5;e6;1l7;1l1;2l2;e3;1l4;2l5;e6;1l7;1l1;2l2;e3;1l4;2l5;e6;1l7;1l1;2l2;e3;1l4;2l5;e6;1l7;1l;1l;|2l;1l;|e;1l;|1l;1l;|2l;1l;|e;1l;|1l;1l;|1l;1l;|2l;1l;|e;1l;|1l;1l;|2l;1l;|e;1l;|1l;1l;|2893used!
// A loop stores the closure a call returns straight into its accumulator, as a list head, in a tuple, in
// a record field and in a nested list; each is called twice after the loop.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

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
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let hold (xs: List(Str)) = xs

let first f =
    Unit
    |> f
    |> Ashes.Text.length

let headOr (x: Str) (rest: List(Str)) =
    match rest with
        | [] -> x
        | y :: _ -> y

let over (g: Str -> Str) (xs: List(Str)) =
    match hold(xs) with
        | x :: rest ->
            given (u: Unit) ->
                rest
                |> headOr(x)
                |> g
        | [] ->
            given (u: Unit) -> "e"

let further (n: Int) =
    (let m = n * 2
    in
        []
        |> build(n + 3)
        |> over(given (s: Str) -> s + Ashes.Text.fromInt(m)))

let overThunk (n: Int) =
    []
    |> build(n + 3)
    |> over(thunk(given (s: Str) -> s + "!")("held"))

let overEither (n: Int) =
    (let g =
        if n % 2 == 0
        then
            thunk(given (s: Str) -> s + "?")("h12")
        else
            given (s: Str) -> s + "#"
    in
        []
        |> build(n + 3)
        |> over(g))

type Holder =
    | run: Unit -> Str
    | tag: Int

let recursive heads (i: Int) (g: Str -> Str) fs =
    if i == 0
    then fs
    else
        heads(i - 1)(g)(over(g)(build(i % 3)([])) :: fs)

let recursive pairs (i: Int) (g: Str -> Str) fs =
    if i == 0
    then fs
    else
        pairs(i - 1)(g)(([]
        |> build(i % 3)
        |> over(g), i) :: fs)

let recursive holders (i: Int) (g: Str -> Str) fs =
    if i == 0
    then fs
    else
        holders(i - 1)(g)(Holder(run = []
        |> build(i % 3)
        |> over(g), tag = i) :: fs)

let recursive lists (i: Int) (g: Str -> Str) fs =
    if i == 0
    then fs
    else
        lists(i - 1)(g)([[]
        |> build(i % 3)
        |> over(g), []
        |> build(1)
        |> over(g)] :: fs)

let recursive callHeads fs (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> callHeads(rest)(acc + f(Unit) + ";")

let recursive callPairs fs (acc: Str) =
    match fs with
        | [] -> acc
        | (f, n) :: rest -> callPairs(rest)(acc + f(Unit) + Ashes.Text.fromInt(n) + ";")

let recursive callHolders fs (acc: Str) =
    match fs with
        | [] -> acc
        | Holder { run = f, tag = n } :: rest -> callHolders(rest)(acc + f(Unit) + Ashes.Text.fromInt(n) + ";")

let recursive callLists fs (acc: Str) =
    match fs with
        | [] -> acc
        | inner :: rest -> callLists(rest)(callHeads(inner)(acc) + "|")

let gl =
    given (s: Str) -> s + "l"

let hs = heads(7)(gl)([])

let ps = pairs(7)(gl)([])

let rs = holders(7)(gl)([])

let ls = lists(7)(gl)([])

let z = noise(1000)

callHeads(hs)("") + callHeads(hs)("") + callPairs(ps)("") + callPairs(ps)("") + callHolders(rs)("") + callHolders(rs)("") + callLists(ls)("") + callLists(ls)("") + Ashes.Text.fromInt(z) + usedThunk(0) |> Ashes.IO.print
