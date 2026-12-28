// expect: used! 0/0 10/10 20/20 10000/10000 1023 300000
// A record holding a string and a closure over one new cell on a long shared list is built inside
// a list literal and inside a pair by the function that returns them, and by a function a list
// literal calls. The closure is not copied for the long list, so the arena record holds it counted:
// the function hands it to the caller with the list or the pair, a caller that only passes the
// value on hands it further, and the last one releases it. Loops of 0, 1, 2 and 1,000 calls; lists
// of the records are kept and read after 1,000 further allocations, one of them 50,000 long.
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

let inList xs = [inJ(xs)]

let inPair xs = (J(name = "p", run = mk(xs)), 1)

let direct xs = [J(name = "d", run = mk(xs))]

let useJ (j: J) =
    size(j.run("/")) + size(j.name)

let useList js =
    match js with
        | j :: _ -> useJ(j)
        | [] -> 0

let usePair p =
    match p with
        | (j, k) -> useJ(j) + k

let recursive keepJ xs (i: Int) acc =
    if i <= 0
    then acc
    else keepJ(xs)(i - 1)(inJ(xs) :: acc)

let recursive sumJ js (acc: Int) =
    match js with
        | [] -> acc
        | j :: rest -> sumJ(rest)(acc + useJ(j))

let recursive loop xs (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        loop(xs)(i - 1)(acc + useList(inList(xs)) + usePair(inPair(xs)) + useList(direct(xs)))

let recursive keepPairs xs (i: Int) acc =
    if i <= 0
    then acc
    else keepPairs(xs)(i - 1)(inPair(xs) :: acc)

let recursive keepLists xs (i: Int) acc =
    if i <= 0
    then acc
    else keepLists(xs)(i - 1)(direct(xs) :: acc)

let recursive sumPairs ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> sumPairs(rest)(acc + usePair(p))

let recursive sumLists ls (acc: Int) =
    match ls with
        | [] -> acc
        | l :: rest -> sumLists(rest)(acc + useList(l))

let long = build(300)([])

let row (n: Int) =
    Ashes.Text.fromInt(loop(long)(n)(0)) + "/" + Ashes.Text.fromInt(sumJ(keepJ(long)(n)([]))(0) + sumPairs(keepPairs(long)(n)([]))(0) + sumLists(keepLists(long)(n)([]))(0))

let heldJ = keepJ(long)(3)([])

let heldPairs = keepPairs(long)(2)([])

let heldLists = keepLists(long)(2)([])

let churn =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(0) + " " + row(0) + " " + row(1) + " " + row(2) + " " + row(1000) + " " + Ashes.Text.fromInt(sumJ(heldJ)(churn) + sumPairs(heldPairs)(0) + sumLists(heldLists)(0)) + " " + Ashes.Text.fromInt(sumJ(keepJ(long)(50000)([]))(0) + sumLists(keepLists(long)(50000)([]))(0)))
