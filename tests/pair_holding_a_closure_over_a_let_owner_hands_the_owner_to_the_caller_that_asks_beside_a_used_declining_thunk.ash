// expect: used! 0/0 34/5 75/9 4038895/400000
// A function builds a list in a let, makes a closure over a cell holding that list and returns the
// closure in a pair, in Some or in a list. The closure stays an arena value and borrows the list, so
// the list's owner goes to the caller with the result: a caller naming the function, one calling
// whichever of two functions it was given, one forwarding the result, one discarding it, one reading
// only the pair's number, and one storing the pair in a pair of its own. The list is built fresh, or
// built onto a long list every call shares. Loops run zero, one, two and a hundred thousand times,
// and results kept in a list are read after a thousand further allocations. The closure over a Box
// keeps the closures' type out of counted data.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Box =
    | Box(List(Str), Int)

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive firstFew (k: Int) acc xs =
    match xs with
        | [] -> acc
        | x :: rest ->
            if k <= 0
            then acc
            else firstFew(k - 1)(acc + x)(rest)

let textOf (xs: List(Str)) =
    given (u: Unit) -> firstFew(4)("")(xs)

let inPair (n: Int) =
    (let xs = build(n)([])
    in
        let r = textOf("0" :: xs)
        in (r, n))

let inSome (n: Int) =
    (let xs = build(n)([])
    in
        let r = textOf("0" :: "1" :: xs)
        in Some(r))

let ofLists (ls: List(List(Str))) =
    given (u: Unit) ->
        match ls with
            | xs :: _ -> firstFew(4)("")(xs)
            | [] -> "none"

let inList (n: Int) =
    (let xs = build(n)([])
    in
        let r = ofLists([xs])
        in [r])

let ofBox (b: Box) =
    given (u: Unit) ->
        match b with
            | Box(xs, n) -> firstFew(4)("")(xs) + Ashes.Text.fromInt(n)

let boxed (n: Int) =
    (let xs = build(n)([])
    in
        let r =
            n + 6
            |> Box(xs)
            |> ofBox
        in (r, n))

let callList fs =
    match fs with
        | f :: _ -> f(Unit)
        | [] -> "none"

let onShared (big: List(Str)) (n: Int) =
    (let xs = build(n % 3 + 1)(big)
    in
        let r = textOf("0" :: xs)
        in (r, n))

let callPair p =
    match p with
        | (f, n) -> f(Unit) + Ashes.Text.fromInt(n)

let callSome o =
    match o with
        | Some(f) -> f(Unit)
        | None -> "none"

let size (s: Str) = Ashes.Text.byteLength(s)

let pick (k: Int) big =
    if k % 2 == 0
    then inPair
    else onShared(big)

let forwarded (n: Int) = inPair(n)

let discarded (n: Int) =
    match inPair(n) with
        | _ -> n

let numberOnly big (n: Int) =
    match onShared(big)(n) with
        | (_, m) -> m + 1

let stored big (n: Int) = (onShared(big)(n), inSome(n))

let readStored s =
    match s with
        | (p, o) ->
            size(callPair(p)) + size(callSome(o))

let recursive loop (i: Int) big (acc: Int) =
    if i <= 0
    then acc
    else
        loop(i - 1)(big)(acc + size(i % 4
        |> inPair
        |> callPair) + size(i % 4
        |> inSome
        |> callSome) + size(i
        |> onShared(big)
        |> callPair) + size(i % 4
        |> pick(i)(big)
        |> callPair) + size(i % 4
        |> forwarded
        |> callPair) + size(i % 4
        |> inList
        |> callList) + size(i % 4
        |> boxed
        |> callPair) + discarded(i % 4) + numberOnly(big)(i % 4) + readStored(stored(big)(i % 4)))

let recursive keep (i: Int) big acc =
    if i <= 0
    then acc
    else keep(i - 1)(big)(pick(i)(big)(i % 4) :: acc)

let recursive callAll ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest ->
            callAll(rest)(acc + size(callPair(p)))

let churn =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

let run (n: Int) =
    (let big = build(2000)([])
    in
        let kept = keep(n)(big)([])
        in
            let total = loop(n)(big)(0)
            in
                Ashes.Text.fromInt(total + churn - 1000) + "/" + Ashes.Text.fromInt(callAll(kept)(0)))

Ashes.IO.print(usedThunk(Unit) + " " + run(0) + " " + run(1) + " " + run(2) + " " + run(100000))
