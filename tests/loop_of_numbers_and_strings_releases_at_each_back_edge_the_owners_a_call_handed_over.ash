// expect: 0|2|||00|0|0|0 6|5|0123123|01|01236|1|11|3 14|9|0123123|01012|012310|6|24|7 20250|10502|0123123|01012|010500|8250|43893|10500 1012 012310 0123123
// A loop whose parameters are numbers, strings or a counted pair of a string and a list of strings
// calls functions that return a closure in a pair or in Some together with the owner of the list
// the closure borrows. The result is used up in the round that made it, so the owners are released
// at the back edge instead of being kept on a list until the loop returns. The call sits in the
// tail call's argument, in one arm of several, in a let read twice, and in the exit arm, whose pair
// leaves the loop with its owner; one loop's next pair takes the very list the owner holds, and
// one hands a borrowed list on unchanged. A loop consing the pairs onto its accumulator keeps the
// owners as before. Loops run
// zero, one, two and three thousand times, and results kept at the top level are called after a
// thousand further allocations. The closure over a Box keeps the closures' type out of counted
// data.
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

let recursive boxes (i: Int) (seen: List(Str)) (acc: Int) =
    if i <= 0
    then acc + Ashes.Collection.List.length(seen)
    else
        boxes(i - 1)(seen)(acc + size(i % 4
        |> boxed
        |> callPair))

let recursive go (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        go(i - 1)(acc + size(i % 4
        |> inPair
        |> callPair) + size(i % 4
        |> inSome
        |> callSome))

let recursive strLoop (i: Int) (acc: Str) =
    if i <= 0
    then acc
    else
        match inPair(i % 3) with
            | (f, n) ->
                strLoop(i - 1)(if i % 2 == 0
                then f(Unit)
                else f(Unit) + acc)

let recursive exitPair (i: Int) (acc: Int) =
    if i <= 0
    then
        match inPair(acc % 4) with
            | (f, n) -> (f, n + acc)
    else
        exitPair(i - 1)(acc + size(i % 4
        |> inPair
        |> callPair))

let recursive branchy (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        if i % 3 == 0
        then
            branchy(i - 1)(acc + size(i % 4
            |> inSome
            |> callSome))
        else
            if i % 3 == 1
            then branchy(i - 1)(acc + 1)
            else
                match inPair(i % 4) with
                    | (f, n) ->
                        branchy(i - 1)(acc + size(f(Unit)) + n)

let recursive twice (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let p = inPair(i % 4)
        in
            let q =
                onShared(build(3)([]))(i)
            in
                twice(i - 1)(acc + size(callPair(p)) + size(callPair(q)) + size(callPair(p)))

let recursive keepPairs (i: Int) acc =
    if i <= 0
    then acc
    else keepPairs(i - 1)(inPair(i % 4) :: acc)

let recursive sumPairs ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest ->
            sumPairs(rest)(acc + size(callPair(p)))

let withList (n: Int) =
    (let xs = build(n + 2)([])
    in
        let r = textOf("0" :: xs)
        in (r, xs))

let recursive pairAcc (i: Int) (acc: (Str, List(Str))) =
    if i <= 0
    then acc
    else
        match withList(i % 3) with
            | (f, xs) -> pairAcc(i - 1)((f(Unit), xs))

let ofPairAcc p =
    match p with
        | (s, xs) -> s + joinAll("")(xs)

let heldAcc = pairAcc(3)(("", []))

let show (n: Int) =
    Ashes.Text.fromInt(go(n)(0)) + "|" + Ashes.Text.fromInt(boxes(n)(["a", "b"])(0)) + "|" + ofPairAcc(pairAcc(n)(("", []))) + "|" + strLoop(n)("") + "|" + callPair(exitPair(n)(0)) + "|" + Ashes.Text.fromInt(branchy(n)(0)) + "|" + Ashes.Text.fromInt(twice(n)(0)) + "|" + Ashes.Text.fromInt(sumPairs(keepPairs(n)([]))(0))

let held = keepPairs(3)([])

let heldExit = exitPair(2)(0)

let churn =
    []
    |> build(1000)
    |> Ashes.Collection.List.length

Ashes.IO.print(show(0) + " " + show(1) + " " + show(2) + " " + show(3000) + " " + Ashes.Text.fromInt(sumPairs(held)(0) + churn) + " " + callPair(heldExit) + " " + ofPairAcc(heldAcc))
