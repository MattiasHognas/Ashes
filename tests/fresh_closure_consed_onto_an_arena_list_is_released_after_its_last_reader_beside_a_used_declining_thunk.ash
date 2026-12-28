// expect: used! 1 2 | 11/!1/! 11/!1/! | 212/!3/! 212/!3/! | 1/!x1/! 1/!x1/! | 1234/!1/! 1234/!12/! 123/!1/!b/!12/! 1234/!1/! 1234/!12/! 123/!1/!b/!12/!1234. | 0 4 8 400000 | 0 2 4 200000 | 2893
// A closure a call produced is consed onto an arena list that is read in the same function, sits
// behind another one, or is handed to a callee that returns one of its closures: the cell releases
// nothing, so the function keeps the closure until its result holds references of its own. In a
// returned list such a closure's cell is reference-counted, and a closure literal or a parameter
// consed onto it (or before it in a list literal) takes a reference of its own, so its cell is
// reference-counted too. Loops of 0, 1, 2 and 100,000 iterations build and call such a list each
// time. The returned lists are read twice after 1,000 further allocations.
// Beside a used declining thunk: the thunk's closure is only called, never stored.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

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

let named (g: Str -> Str) (n: Int) = g :: mk(n) :: []

let namedLiteral (g: Str -> Str) (n: Int) = [g, mk(n)]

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

let shared = mk(4)

let mixed = [named(shared)(1), namedLiteral(shared)(2), capturing(3)]

let spare = noise(1000)

let showMixed (u: Unit) =
    mixed
    |> Ashes.Collection.List.map(runAll(""))
    |> Ashes.Text.join(" ")

let showReturned (u: Unit) = runAll("1")(first)

let showHeaded (u: Unit) = runAll("2")(second)

let showPicked (u: Unit) = third("/!") + "x" + third("/!")

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.fromInt(count(5)) + " " + Ashes.Text.fromInt(countTwo(3)) + " | " + showReturned(Unit) + " " + showReturned(Unit) + " | " + showHeaded(Unit) + " " + showHeaded(Unit) + " | " + showPicked(Unit) + " " + showPicked(Unit) + " | " + showMixed(Unit) + " " + showMixed(Unit) + shared(".") + " | " + Ashes.Text.join(" ")(Ashes.Collection.List.map(given (n) ->
    0
    |> total(n)
    |> Ashes.Text.fromInt)([0, 1, 2, 100000])) + " | " + Ashes.Text.join(" ")(Ashes.Collection.List.map(given (n) ->
    0
    |> lengths(n)
    |> Ashes.Text.fromInt)([0, 1, 2, 100000])) + " | " + Ashes.Text.fromInt(spare))
