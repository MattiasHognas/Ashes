// expect: used! 0/0 40/40 81/81 50913/50913 1106
// Records holding a string and a closure over one new cell on a long shared list, several in one
// returned list or pair: a counted name beside a constant one, one closure stored in two records,
// a record a call returned beside one built in place, a pair of both, an element chosen between a
// record with a counted name and an arena one, and a list of pairs holding the records. The closure
// is not copied for the long list; each is handed to the caller with the value and released once,
// also where a counted record that held it was dropped after its copy. Loops of 0, 1, 2 and 1,000
// calls; the values are kept in lists and read after 1,000 further allocations.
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

type J =
    | name: Str
    | run: Str -> Str

let size (s: Str) = Ashes.Text.byteLength(s)

let inJ xs = J(name = "j", run = mk(xs))

let twoNames xs (n: Int) = [J(name = Ashes.Text.fromInt(n), run = mk(xs)), J(name = "d", run = mk("y" :: xs))]

let shared xs (n: Int) =
    (let f = mk(xs)
    in [J(name = "a", run = f), J(name = Ashes.Text.fromInt(n), run = f)])

let callAndPlace xs (n: Int) = [inJ(xs), J(name = Ashes.Text.fromInt(n) + "p", run = mk(xs))]

let pairOfBoth xs (n: Int) = (inJ(xs), J(name = Ashes.Text.fromInt(n), run = mk(xs)))

let plain (n: Int) =
    J(name = Ashes.Text.fromInt(n) + "c", run = given (k: Str) -> k + "!")

let chosen xs (n: Int) =
    [if n % 2 == 0
    then plain(n)
    else inJ(xs), J(name = "e", run = mk(xs))]

let nested xs (n: Int) = [(J(name = Ashes.Text.fromInt(n), run = mk(xs)), 1), (inJ(xs), 2)]

let useJ (j: J) =
    size(j.run("/")) + size(j.name)

let recursive sumJ js (acc: Int) =
    match js with
        | [] -> acc
        | j :: rest -> sumJ(rest)(acc + useJ(j))

let recursive sumNested ps (acc: Int) =
    match ps with
        | [] -> acc
        | (j, k) :: rest -> sumNested(rest)(acc + useJ(j) + k)

let usePair p =
    match p with
        | (a, b) -> useJ(a) + useJ(b)

let once xs (n: Int) =
    sumJ(twoNames(xs)(n))(0) + sumJ(shared(xs)(n))(0) + sumJ(callAndPlace(xs)(n))(0) + usePair(pairOfBoth(xs)(n)) + sumJ(chosen(xs)(n))(0) + sumNested(nested(xs)(n))(0)

let recursive loop xs (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else loop(xs)(i - 1)(acc + once(xs)(i))

let recursive keepAll xs (i: Int) acc =
    if i <= 0
    then acc
    else keepAll(xs)(i - 1)(twoNames(xs)(i) :: shared(xs)(i) :: callAndPlace(xs)(i) :: chosen(xs)(i) :: acc)

let recursive keepNested xs (i: Int) acc =
    if i <= 0
    then acc
    else keepNested(xs)(i - 1)(nested(xs)(i) :: acc)

let recursive keepPairs xs (i: Int) acc =
    if i <= 0
    then acc
    else keepPairs(xs)(i - 1)(pairOfBoth(xs)(i) :: acc)

let recursive sumAll ls (acc: Int) =
    match ls with
        | [] -> acc
        | l :: rest ->
            acc
            |> sumJ(l)
            |> sumAll(rest)

let recursive sumAllNested ls (acc: Int) =
    match ls with
        | [] -> acc
        | l :: rest ->
            acc
            |> sumNested(l)
            |> sumAllNested(rest)

let recursive sumPairs ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> sumPairs(rest)(acc + usePair(p))

let long = build(300)([])

let row (n: Int) =
    Ashes.Text.fromInt(loop(long)(n)(0)) + "/" + Ashes.Text.fromInt(sumAll(keepAll(long)(n)([]))(0) + sumAllNested(keepNested(long)(n)([]))(0) + sumPairs(keepPairs(long)(n)([]))(0))

let heldAll = keepAll(long)(3)([])

let heldNested = keepNested(long)(2)([])

let heldPairs = keepPairs(long)(2)([])

let churn =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(0) + " " + row(0) + " " + row(1) + " " + row(2) + " " + row(1000) + " " + Ashes.Text.fromInt(sumAll(heldAll)(churn) + sumAllNested(heldNested)(0) + sumPairs(heldPairs)(0)))
