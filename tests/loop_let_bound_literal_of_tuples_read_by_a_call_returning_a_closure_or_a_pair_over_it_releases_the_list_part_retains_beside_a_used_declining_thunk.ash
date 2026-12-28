// expect: used! 0 14 28 1788895 | 0 12 24 1588895 | j1j2j39,j1j2j38,j1j2j37 | j1j2j34 | 3000
// A loop binds a list literal of tuples holding a matched list part, and its one reader is a call
// whose result only reads the literal: a closure over it, or a pair holding it. The parts' retains
// wait until the iteration's successors hold nothing of the literal (0, 1, 2 and 100,000 times).
// Closures the loop collects, and the one it returns, read their parts after 1,000 allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive groups (n: Int) acc =
    if n == 0
    then acc
    else groups(n - 1)(("name" + Ashes.Text.fromInt(n), build(3)([])) :: acc)

let recursive lengths (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> lengths(rest)(acc + Ashes.Text.byteLength(x))

let recursive sizes (entries: List((Int, List(Str)))) (acc: Int) =
    match entries with
        | [] -> acc
        | (n, parts) :: rest ->
            acc + n
            |> lengths(parts)
            |> sizes(rest)

let recursive texts (entries: List((Int, List(Str)))) (acc: Str) =
    match entries with
        | [] -> acc
        | (n, parts) :: rest -> acc + Ashes.Text.join("")(parts) + Ashes.Text.fromInt(n) |> texts(rest)

let reader (entries: List((Int, List(Str)))) (extra: Int) =
    given (k: Int) -> sizes(entries)(k + extra)

let shower (entries: List((Int, List(Str)))) (before: Str) =
    given (after: Str) -> texts(entries)(before) + after

let wrap (entries: List((Int, List(Str)))) (extra: Int) = (entries, extra)

let recursive byClosure xs (acc: Int) =
    match xs with
        | [] -> acc
        | (name, parts) :: rest ->
            let entries = [(Ashes.Text.byteLength(name), parts)]
            in
                let f = reader(entries)(1)
                in byClosure(rest)(acc + f(2))

let recursive byPair xs (acc: Int) =
    match xs with
        | [] -> acc
        | (name, parts) :: rest ->
            let entries = [(Ashes.Text.byteLength(name), parts)]
            in
                match wrap(entries)(1) with
                    | (held, extra) -> byPair(rest)(acc + sizes(held)(extra))

let recursive collected xs (n: Int) acc =
    match xs with
        | [] -> acc
        | (_name, parts) :: rest ->
            let entries = [(n, parts)]
            in collected(rest)(n + 1)(shower(entries)("") :: acc)

let recursive found xs (n: Int) =
    match xs with
        | [] ->
            given (s: Str) -> s
        | (_name, parts) :: rest ->
            let entries = [(n, parts)]
            in
                if n == 4
                then shower(entries)("")
                else found(rest)(n + 1)

let recursive showAll fs =
    match fs with
        | [] -> []
        | f :: rest -> f("") :: showAll(rest)

let counts loopOf =
    Ashes.Text.join(" ")([[]
    |> groups(0)
    |> loopOf
    |> Ashes.Text.fromInt, []
    |> groups(1)
    |> loopOf
    |> Ashes.Text.fromInt, []
    |> groups(2)
    |> loopOf
    |> Ashes.Text.fromInt, []
    |> groups(100000)
    |> loopOf
    |> Ashes.Text.fromInt])

let closures =
    collected(groups(3)([]))(7)([])

let last =
    found(groups(5)([]))(1)

let noise =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let first =
    counts(given (xs) -> byClosure(xs)(0))

let second =
    counts(given (xs) -> byPair(xs)(0))

Ashes.IO.print(usedThunk(0) + " " + first + " | " + second + " | " + Ashes.Text.join(",")(showAll(closures)) + " | " + last("") + " | " + Ashes.Text.fromInt(noise * 3))
