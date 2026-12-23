// expect: used! 2 14 26 1200002
// Each closure captures one new cell on a long list its maker keeps. A loop conses them onto its
// accumulator, bare or inside a list a call made. The closures' type is kept out of counted data (the
// thunks stored in a list decline it), so the accumulator is an arena list, and a closure over a
// long shared list has no arena copy: the counted closure is stored as it is. The loop hands its
// references to the caller with the list: a caller naming the loop, one calling whichever of two
// loops it was given, one forwarding the list, one discarding it and one reading only its length.
// Loops run zero, one, two and a hundred thousand times, and the closures are called after a
// thousand further allocations, twice.
let thunk f x =
    given (_u) -> f(x)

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

let recursive keep xs i acc =
    if i <= 0
    then acc
    else keep(xs)(i - 1)(mk(xs) :: acc)

let recursive keepOther xs i acc =
    if i <= 0
    then acc
    else keepOther(xs)(i - 1)(mk("r" :: xs) :: acc)

let recursive keepLists xs i acc =
    if i <= 0
    then acc
    else
        keepLists(xs)(i - 1)(retl(mk(xs)) :: acc)

let recursive total fss z =
    match fss with
        | [] -> z
        | fs :: rest ->
            fs
            |> runAll(z)
            |> total(rest)

let recursive count (fs: List(Str -> Str)) (acc: Int) =
    match fs with
        | [] -> acc
        | _ :: rest -> count(rest)(acc + 1)

let pick (k: Int) =
    if k % 2 == 0
    then keep
    else keepOther

let forwarded xs n = keep(xs)(n)([])

let discarded xs n =
    match keep(xs)(n)([]) with
        | _ -> n

let lengthOnly xs n =
    count(keepOther(xs)(n)([]))(0)

let go size n =
    (let big = build(size)([])
    in
        let a = keep(big)(n)([])
        in
            let b = keepLists(big)(n)([])
            in
                let c = pick(n)(big)(n)([])
                in
                    let d = forwarded(big)(n)
                    in
                        let spare =
                            []
                            |> build(1000)
                            |> headLen
                        in runAll(0)(a) + total(b)(0) + runAll(0)(c) + runAll(0)(d) + runAll(0)(a) + discarded(big)(n) + lengthOnly(big)(n) + headLen(big) + spare)

Ashes.IO.print(usedThunk(0) + " " + Ashes.Text.join(" ")(Ashes.Collection.List.map(given (n) ->
    n
    |> go(500)
    |> Ashes.Text.fromInt)([0, 1, 2, 100000])))
