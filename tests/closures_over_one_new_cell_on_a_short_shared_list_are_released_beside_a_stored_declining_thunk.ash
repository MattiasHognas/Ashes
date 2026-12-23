// expect: used! 2 13 24 11002 34
// Closures over a list of one new cell on a list their maker keeps, consed onto an accumulator, put
// into a list by a call, and paired in a tuple another closure captures. Beside a declining thunk
// each is copied into the arena with the short list it captures, and released. A long shared list
// is never copied for one new cell. Loops of 0, 1, 2 and 1,000 closures keep them all in a list,
// called again after 1,000 further allocations.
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
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let headLen xs =
    match xs with
        | x :: _ -> Ashes.Text.byteLength(x)
        | [] -> 0

let push x xs = x :: xs

let mk (xs: List(Str)) =
    (let ys = push("q")(xs)
    in
        given (k: Str) ->
            k + Ashes.Text.fromInt(headLen(ys)))

let recursive runAll (acc: Int) (fs: List(Str -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest ->
            runAll(acc + Ashes.Text.byteLength(f("/")))(rest)

let retl (g: Str -> Str) = [g]

let run2 p =
    match p with
        | (x, y) -> x("a") + y("b")

let cap (p: (Str -> Str, Str -> Str)) =
    given (k: Str) -> run2(p) + k

let two xs =
    (let a = mk(xs)
    in
        let b = mk(xs)
        in cap((a, b)))

let recursive keep xs i acc =
    if i <= 0
    then acc
    else keep(xs)(i - 1)(mk(xs) :: acc)

let recursive keepLists xs i acc =
    if i <= 0
    then acc
    else
        keepLists(xs)(i - 1)(retl(mk(xs)) :: acc)

let recursive keepPairs xs i acc =
    if i <= 0
    then acc
    else keepPairs(xs)(i - 1)(two(xs) :: acc)

let recursive total fss z =
    match fss with
        | [] -> z
        | fs :: rest ->
            fs
            |> runAll(z)
            |> total(rest)

let go size n =
    (let big = build(size)([])
    in
        let a = keep(big)(n)([])
        in
            let b = keepLists(big)(n)([])
            in
                let c = keepPairs(big)(n)([])
                in
                    let spare =
                        []
                        |> build(1000)
                        |> headLen
                    in runAll(0)(a) + total(b)(0) + runAll(0)(c) + runAll(0)(a) + headLen(big) + spare)

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.join(" ")(Ashes.Collection.List.map(given (n) ->
    n
    |> go(20)
    |> Ashes.Text.fromInt)([0, 1, 2, 1000])) + " " + Ashes.Text.fromInt(go(0)(3)))
