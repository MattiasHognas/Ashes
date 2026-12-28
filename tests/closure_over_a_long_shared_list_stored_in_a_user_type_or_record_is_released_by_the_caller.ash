// expect: used! 0/0 27/23 54/46 27000/23000 1052 a1b1k
// A closure over one new cell on a long shared list is stored in a constructor beside a number, in
// a constructor of two closures and in a record: types of closures and scalars only, whose values
// stay in the arena. The closure is not copied for the long list, so the value holds it counted,
// and the caller that asks releases it. A list cell, a nested pair, and a pair and Some whose
// closure borrows a list its maker built stand beside them. Loops of 0, 1, 2 and 1,000 calls;
// results kept in lists and read after 1,000 further allocations.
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

type Holder =
    | Holder(Str -> Str, Int)
    | Both(Str -> Str, Str -> Str)

type Rec =
    | run: Str -> Str
    | tag: Int

let size (s: Str) = Ashes.Text.byteLength(s)

let mkOwned (n: Int) =
    (let ys = build(n + 2)([])
    in
        given (k: Str) -> k + Ashes.Text.fromInt(headLen(ys) + Ashes.Collection.List.length(ys)))

let inRecord xs = Rec(run = mk(xs), tag = 1)

let inHolder xs =
    Holder(mk(xs))(2)

let inBoth xs =
    "z" :: xs
    |> mk
    |> Both(mk(xs))

let inCell xs = mk(xs) :: []

let inNested xs = ((mk(xs), 3), 4)

let ownedPair (n: Int) = (mkOwned(n), 1)

let ownedSome (n: Int) =
    n
    |> mkOwned
    |> Some

let useHolder h =
    match h with
        | Holder(f, n) ->
            size(f("/")) + n
        | Both(f, g) -> size(f("/") + g("-"))

let useCell fs =
    match fs with
        | f :: _ ->
            "/"
            |> f
            |> size
        | [] -> 0

let useNested p =
    match p with
        | ((f, a), b) ->
            size(f("/")) + a + b

let usePair p =
    match p with
        | (f, n) ->
            size(f("/")) + n

let useSome o =
    match o with
        | Some(f) ->
            "/"
            |> f
            |> size
        | None -> 0

let once xs (i: Int) =
    (let r = inRecord(xs)
    in
        size(r.run("/")) + r.tag + useHolder(inHolder(xs)) + useHolder(inBoth(xs)) + useCell(inCell(xs)) + useNested(inNested(xs)) + usePair(ownedPair(i % 3)) + useSome(ownedSome(i % 3)))

let recursive loop xs (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else loop(xs)(i - 1)(acc + once(xs)(i))

let recursive keepRecords xs (i: Int) acc =
    if i <= 0
    then acc
    else keepRecords(xs)(i - 1)(inRecord(xs) :: acc)

let recursive keepHolders xs (i: Int) acc =
    if i <= 0
    then acc
    else keepHolders(xs)(i - 1)(inHolder(xs) :: inBoth(xs) :: acc)

let recursive keepNested xs (i: Int) acc =
    if i <= 0
    then acc
    else keepNested(xs)(i - 1)(inNested(xs) :: acc)

let recursive keepOwned (i: Int) acc =
    if i <= 0
    then acc
    else keepOwned(i - 1)(ownedPair(i % 3) :: acc)

let recursive sumRecords rs (acc: Int) =
    match rs with
        | [] -> acc
        | r :: rest ->
            sumRecords(rest)(acc + size(r.run("/")) + r.tag)

let recursive sumHolders hs (acc: Int) =
    match hs with
        | [] -> acc
        | h :: rest -> sumHolders(rest)(acc + useHolder(h))

let recursive sumNested ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> sumNested(rest)(acc + useNested(p))

let recursive sumOwned ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> sumOwned(rest)(acc + usePair(p))

let long = build(300)([])

let row (n: Int) =
    Ashes.Text.fromInt(loop(long)(n)(0)) + "/" + Ashes.Text.fromInt(sumRecords(keepRecords(long)(n)([]))(0) + sumHolders(keepHolders(long)(n)([]))(0) + sumNested(keepNested(long)(n)([]))(0) + sumOwned(keepOwned(n)([]))(0))

let heldRecords = keepRecords(long)(3)([])

let heldHolders = keepHolders(long)(2)([])

let heldNested = keepNested(long)(2)([])

let heldOwned = keepOwned(3)([])

let heldTwo = two(long)

let churn =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(usedThunk(0) + " " + row(0) + " " + row(1) + " " + row(2) + " " + row(1000) + " " + Ashes.Text.fromInt(sumRecords(heldRecords)(churn) + sumHolders(heldHolders)(0) + sumNested(heldNested)(0) + sumOwned(heldOwned)(0)) + " " + heldTwo("k"))
