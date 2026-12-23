// expect: used! c1c1,2c1,f3,c1,2,c1,c1,c1,2,c1,2,c11000c1,f3,c1,2,c1,c1,c1,2,c1,2,c1;c1,2f3c1,2,c1,c1,c1,c1,2,c1,2,c1,2,c1,21000c1,2,c1,c1,c1,c1,2,c1,2,c1,2,c1,2;f3c1f3,c1,2,c1,mi.1,c1,2,3,c1,2,3,c1,2,c1,2,31000f3,c1,2,c1,mi.1,c1,2,3,c1,2,3,c1,2,c1,2,3;f3c1f3,c1,2,c1,c1,2,mp.1,mp.1,c1,2,mp.11000f3,c1,2,c1,c1,2,mp.1,mp.1,c1,2,mp.1;c1c1,2c1,f12,mi.1,c1,mp.1,mp.1,c1,2,mp.11000c1,f12,mi.1,c1,mp.1,mp.1,c1,2,mp.1;c1c1,2c1,f12,mi.1,c1,mp.1,mp.1,c1,2,mp.11000c1,f12,mi.1,c1,mp.1,mp.1,c1,2,mp.1;c1,2f100002c1,2,c1,f100002,c1,c1,2,3,c1,2,3,c1,2,c1,2,31000c1,2,c1,f100002,c1,c1,2,3,c1,2,3,c1,2,c1,2,3;f100002c1f100002,c1,2,c1,mi.1,c1,2,c1,2,c1,2,c1,21000f100002,c1,2,c1,mi.1,c1,2,c1,2,c1,2,c1,2;c1,2f100002c1,2,c1,f100002,c1,mp.1,mp.1,c1,2,mp.11000c1,2,c1,f100002,c1,mp.1,mp.1,c1,2,mp.1;15438
// A match answers a part of the value it matched in one arm (`Wrap(h, k) -> h`) and a new cell of a
// type with a function field in another. The part is retained for the join, since the matched value
// is released behind the match; beside the arena arm that reference was nobody's and leaked with all
// the part holds. In functions and at the exits of loops over the matched value, called directly,
// through a let, in a list and through a function that cannot name the loop, for 0, 1, 2 and
// 100,000 rounds, read before and after 1,000 allocations. Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type H =
    | Cell(List(Str))
    | Mix(Str, List(Str))
    | Fn(Int -> Int)

type One =
    | One(List(Str), Int -> Int)

type P =
    | Wrap(H, Int)
    | Bare(Int)
    | Both(H, H)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let join = Ashes.Text.join(",")

let showH h =
    match h with
        | Cell(js) -> "c" + join(js)
        | Mix(s, js) -> "m" + s + "." + join(js)
        | Fn(f) ->
            "f" + Ashes.Text.fromInt(f(1))

let showOne o =
    match o with
        | One(js, f) ->
            "o" + join(js) + "." + Ashes.Text.fromInt(f(1))

let size u =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let pick p =
    match p with
        | Wrap(h, k) -> h
        | Bare(k) ->
            []
            |> churn(1)
            |> Cell
        | Both(a, b) -> a

let pickIf p n =
    match p with
        | Wrap(h, k) ->
            if n % 2 == 0
            then h
            else
                []
                |> churn(1)
                |> Mix("i")
        | Bare(k) ->
            []
            |> churn(1)
            |> Cell
        | Both(a, b) ->
            if n % 2 == 0
            then a
            else b

let recursive part i n stop held =
    if i == n
    then
        match held with
            | Wrap(h, k) -> h
            | Bare(k) ->
                []
                |> churn(1)
                |> Cell
            | Both(a, b) -> b
    else
        if i == stop
        then
            []
            |> churn(1)
            |> Mix("p")
        else
            if i % 2 == 0
            then
                i
                |> Wrap([]
                |> churn(2)
                |> Cell)
                |> part(i + 1)(n)(stop)
            else
                Cell(churn(3)([]))
                |> Both(Fn(given (x) -> x + i))
                |> part(i + 1)(n)(stop)

let recursive partOnly i n held =
    if i == n
    then
        match held with
            | Wrap(h, k) -> h
            | Bare(k) ->
                []
                |> churn(1)
                |> Cell
            | Both(a, b) -> a
    else
        Fn(given (x) -> x + i)
        |> Both([]
        |> churn(2)
        |> Cell)
        |> partOnly(i + 1)(n)

let through f n stop =
    1
    |> Wrap([]
    |> churn(1)
    |> Cell)
    |> f(0)(n)(stop)

let mkP n =
    if n % 3 == 0
    then Bare(n)
    else
        if n % 3 == 1
        then
            Wrap([]
            |> churn(2)
            |> Cell)(n)
        else
            []
            |> churn(1)
            |> Cell
            |> Both(Fn(given (x) -> x + n))

let run n stop =
    (let a =
        n
        |> mkP
        |> pick
        |> showH
    in
        let kept =
            n + 1
            |> mkP
            |> pick
        in
            let l =
                [n
                |> mkP
                |> pick, n + 2
                |> mkP
                |> pick, pickIf(mkP(n + 1))(n), pickIf(mkP(n + 2))(stop), n
                |> mkP
                |> part(0)(n)(stop), n + 1
                |> mkP
                |> part(0)(n)(stop), n + 1
                |> mkP
                |> partOnly(0)(n), through(part)(n)(stop)]
            in
                let pad = size(0)
                in
                    a + showH(kept) + join(Ashes.Collection.List.map(showH)(l)) + Ashes.Text.fromInt(pad) + join(Ashes.Collection.List.map(showH)(l)))

let recursive runs k acc =
    if k == 0
    then acc
    else
        runs(k - 1)(acc + Ashes.Text.byteLength(run(k % 7)(k % 5 - 1)))

Ashes.IO.print(usedThunk(Unit) + " " + run(0)(-1) + ";" + run(1)(-1) + ";" + run(2)(-1) + ";" + run(2)(0) + ";" + run(9)(3) + ";" + run(9)(7) + ";" + run(100000)(-5) + ";" + run(100001)(-5) + ";" + run(100000)(50000) + ";" + Ashes.Text.fromInt(runs(200)(0)))
