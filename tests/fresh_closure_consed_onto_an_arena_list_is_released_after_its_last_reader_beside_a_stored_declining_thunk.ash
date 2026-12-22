// expect: used! 1 2 | 11/!1/! 11/!1/! | 212/!3/! 212/!3/! | 1/!x1/! 1/!x1/! | 123/!1/!b/!12/! 123/!1/!b/!12/! | 0 4 8 400000 | 0 2 4 200000 | 2893
// A closure a call produced is consed onto an arena list that is read in the same function, sits
// behind another one, or is handed to a callee that returns one of its closures: the cell releases
// nothing, so beside a stored declining thunk, where the list stays in the arena, the cell holds
// an arena copy and the closure is released. Loops of 0, 1, 2 and 100,000 iterations build and
// call such a list each time. The returned lists are read twice after 1,000 further allocations. A
// closure parameter consed onto such a list is not covered here.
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

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (k: Str) -> joinAll("")(xs) + k)

let recursive runAll (acc: Str) (fs: List(Str -> Str)) =
    match fs with
        | [] -> acc
        | f :: rest -> runAll(acc + f("/!"))(rest)

let count (n: Int) =
    (let fs = mk(n) :: []
    in Ashes.Collection.List.length(fs))

let countTwo (n: Int) =
    (let fs = mk(n) :: mk(n + 1) :: []
    in Ashes.Collection.List.length(fs))

let returned (n: Int) =
    (given (k: Str) -> "1" + k) :: mk(n) :: []

let headed (n: Int) =
    mk(n) :: (given (k: Str) -> "3" + k) :: []

let capturing (n: Int) =
    (let ys = build(n)([])
    in
        (given (k: Str) -> joinAll("")(ys) + k) :: mk(1) :: (given (k: Str) -> "b" + k) :: mk(2) :: [])

let firstOf (fs: List(Str -> Str)) =
    match fs with
        | f :: _ -> f
        | [] ->
            given (k: Str) -> "none" + k

let picked (n: Int) = firstOf(mk(n) :: [])

let recursive total (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let fs = mk(i % 1 + 1) :: []
        in
            let read =
                fs
                |> runAll("")
                |> Ashes.Text.byteLength
            in total(i - 1)(acc + read + 1)

let recursive lengths (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else lengths(i - 1)(acc + countTwo(i % 3))

let first = returned(1)

let second = headed(2)

let third = picked(1)

let mixed = [capturing(3)]

let spare = noise(1000)

let showMixed (u: Unit) =
    mixed
    |> Ashes.Collection.List.map(runAll(""))
    |> Ashes.Text.join(" ")

let showReturned (u: Unit) = runAll("1")(first)

let showHeaded (u: Unit) = runAll("2")(second)

let showPicked (u: Unit) = third("/!") + "x" + third("/!")

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(count(5)) + " " + Ashes.Text.fromInt(countTwo(3)) + " | " + showReturned(Unit) + " " + showReturned(Unit) + " | " + showHeaded(Unit) + " " + showHeaded(Unit) + " | " + showPicked(Unit) + " " + showPicked(Unit) + " | " + showMixed(Unit) + " " + showMixed(Unit) + " | " + Ashes.Text.join(" ")(Ashes.Collection.List.map(given (n) ->
    0
    |> total(n)
    |> Ashes.Text.fromInt)([0, 1, 2, 100000])) + " | " + Ashes.Text.join(" ")(Ashes.Collection.List.map(given (n) ->
    0
    |> lengths(n)
    |> Ashes.Text.fromInt)([0, 1, 2, 100000])) + " | " + Ashes.Text.fromInt(spare))
